using System;

namespace Deadlock;

/// <summary>
/// The body states the objectives' unit entries describe: the patron's per-phase scale, the walker's
/// empowered scale as its enemy's shrines fall, and the one-shot compilations the entries name for a
/// phase change and a death.
/// </summary>
public sealed partial class DeadlockPracticeTarget
{
	/// <summary>The scale the unit entry gives the body before any phase or empowerment (m_flModelScale).</summary>
	[Property] public float UnitScale { get; set; } = 1;

	// npc_boss_tier3: m_flPhase1BossScale and m_flPhase2BossScale, the scale each phase of the body draws at.
	[Property] public float PhaseOneScale { get; set; } = 1;
	[Property] public float PhaseTwoScale { get; set; } = 1;

	// npc_boss_tier2: m_EmpoweredModifierLevel1/2's m_flModelScale, an absolute scale per empowered level,
	// and their m_nMaxHealth, the pool that level owns outright.
	[Property] public float EmpoweredScaleOne { get; set; }
	[Property] public float EmpoweredScaleTwo { get; set; }
	[Property] public float EmpoweredHealthOne { get; set; }
	[Property] public float EmpoweredHealthTwo { get; set; }

	// The patron's phase change (m_*TransformUpExplosionParticle, m_PatronTransformStartSound) and the
	// explosion every objective's entry names for its death (m_*DeathLargeExplosionParticle, shrine
	// m_*DeathParticle, with m_*DeathSound).
	// npc_boss_tier3's exposed core: m_AmberCoreModel/m_SapphCoreModel lifted m_flCoreVerticalOffset
	// above the body's centre.
	[Property] public string CoreModel { get; set; }
	[Property] public float CoreOffset { get; set; }

	// npc_base_defense_sentry: the gargoyle grows from its spawn scale to m_flMaxScale between
	// m_flTimeToStartScale and m_flTimeToEndScale seconds.
	[Property] public float GrowScale { get; set; }
	[Property] public float GrowStart { get; set; }
	[Property] public float GrowEnd { get; set; }

	[Property] public string TransitionEffect { get; set; }
	[Property] public string TransitionSound { get; set; }
	[Property] public string DeathEffect { get; set; }
	[Property] public string DeathSound { get; set; }

	/// <summary>The walker's empowered level: one per enemy shrine down, capped at the entry's two.</summary>
	[Sync( SyncFlags.FromHost )] public int EmpowerLevel { get; private set; }

	private Vector3 bodyBaseScale;
	private bool bodyScaleTaken;
	private float baseCapacity;
	private float spawnedAt;
	private bool deathShown;
	private float rescaleAt;

	// Both the phase and the empowered level are derived from replicated state, so every machine draws
	// the same body without a message.
	private void TickBodyState()
	{
		if ( !Body.IsValid() ) return;
		if ( Networking.IsHost && Time.Now >= rescaleAt )
		{
			rescaleAt = Time.Now + .5f;
			TickEmpowerment();
		}
		if ( !bodyScaleTaken )
		{
			bodyBaseScale = Body.WorldScale;
			bodyScaleTaken = true;
			spawnedAt = Time.Now;
		}
		if ( bodyBaseScale.x > 0 && float.IsFinite( bodyBaseScale.x ) )
		{
			float factor = PhaseTwo && PhaseTwoHealth > 0 && !Transforming ? PhaseTwoScale : PhaseOneScale;
			if ( !(factor > 0) || !float.IsFinite( factor ) ) factor = 1;
			float empowered = EmpowerLevel >= 2 ? EmpoweredScaleTwo : EmpowerLevel == 1 ? EmpoweredScaleOne : 0;
			if ( empowered > 0 && UnitScale > 0 ) factor *= empowered / UnitScale;
			if ( GrowScale > 0 && GrowEnd > GrowStart )
				factor *= 1 + (GrowScale - 1) * Math.Clamp( (Time.Now - spawnedAt - GrowStart) / (GrowEnd - GrowStart), 0, 1 );
			var scale = bodyBaseScale * factor;
			if ( Body.WorldScale != scale ) Body.WorldScale = scale;
		}

		// The brush that blocks the pit's core stays in step with the pool state on every tick: it is
		// open once the first pool is spent, whether or not the display below has a change to paint.
		if ( BlockingBrush.IsValid() ) BlockingBrush.Enabled = !PhaseTwoReached && DamageTaken < Capacity;

		bool down = DamageTaken >= TotalHealth;
		if ( down && !deathShown ) { deathShown = true; ShowDeath(); }
		else if ( !down ) deathShown = false;
	}

	private void TickEmpowerment()
	{
		if ( GetComponent<DeadlockEntity>()?.Classname != "npc_boss_tier2" ) return;
		if ( !growthRoutes.IsValid() ) growthRoutes = Scene.GetAllComponents<DeadlockLaneRoutes>().FirstOrDefault();
		int level = growthRoutes.IsValid() && growthRoutes.RoundLive && DefendingTeam is 2 or 3
			? growthRoutes.EmpoweredLevel( DefendingTeam ) : 0;
		if ( level == EmpowerLevel ) return;
		EmpowerLevel = level;
		EmpowerCapacity();
	}

	// The level's modifier carries its own m_nMaxHealth and MODIFIER_STATE_DO_NOT_ADJUST_HEALTH_ON_MAXHEALTH_CHANGE,
	// so the pool arrives at the new stage while the walker keeps the health it already had.
	private void EmpowerCapacity()
	{
		if ( baseCapacity <= 0 ) baseCapacity = Capacity;
		float pool = EmpowerLevel >= 2 ? EmpoweredHealthTwo : EmpowerLevel == 1 ? EmpoweredHealthOne : baseCapacity;
		if ( !(pool > 0) || pool == Capacity ) return;
		DamageTaken = Math.Max( 0, DamageTaken + pool - Capacity );
		Capacity = pool;
	}

	// The one-shot the unit entry names for the phase change: the transform-up explosion and its sound.
	private void ShowTransition()
	{
		ShowOneShot( TransitionEffect );
		if ( !string.IsNullOrEmpty( TransitionSound ) ) DeadlockMapAudio.PlayEvent( TransitionSound, BodyCenter );
	}

	private void ShowDeath()
	{
		ShowOneShot( DeathEffect );
		if ( !string.IsNullOrEmpty( DeathSound ) ) DeadlockMapAudio.PlayEvent( DeathSound, BodyCenter );
	}

	private void ShowOneShot( string path )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		Deadlock.Animation.DeadlockAnimationEffect.Play( particle, new Transform( BodyCenter ), null );
	}

	// The patron's phase two is its exposed core: the entry's own core model, lifted by the core's
	// vertical offset, with the phase-two ambient particle (m_*Phase2AmbientParticle) attached to it.
	private GameObject BuildPhaseCore()
	{
		if ( !Body.IsValid() || Body.Model is not { } body ) return null;
		bool model = !string.IsNullOrEmpty( CoreModel );
		bool effect = !string.IsNullOrEmpty( PhaseTwoEffect ) &&
			DeadlockParticleSystem.Load( PhaseTwoEffect ) is { Definition: not null };
		if ( !model && !effect ) return null;
		var core = new GameObject( GameObject, true, "Exposed core" );
		core.NetworkMode = NetworkMode.Never;
		core.LocalPosition = body.Bounds.Center;
		if ( model && Model.Load( DeadlockMounts.Path( CoreModel ) ) is { IsValid: true, IsError: false } loaded )
		{
			var mesh = core.Components.Create<ModelRenderer>();
			mesh.Model = loaded;
			core.LocalPosition = body.Bounds.Center + Vector3.Up * CoreOffset;
			// m_flCoreRadius is the radius the core is drawn at; a model authored at another size is
			// scaled to it.
			LoadStage();
			float radius = stage?.CoreRadius ?? 0;
			float drawn = MathF.Max( loaded.Bounds.Size.x, loaded.Bounds.Size.y ) * .5f;
			if ( radius > 0 && drawn > 0 && float.IsFinite( drawn ) )
				mesh.WorldScale = Vector3.One * ( radius / drawn );
		}
		if ( effect )
		{
			var fx = core.Components.Create<DeadlockParticleEffect>( false );
			fx.Particle = DeadlockParticleSystem.Load( PhaseTwoEffect );
			fx.Enabled = true;
		}
		core.Enabled = true;
		return core;
	}

	private Vector3 BodyCenter => Body.IsValid() && Body.Model is { } model
		? Body.WorldTransform.PointToWorld( model.Bounds.Center ) : WorldPosition;
}

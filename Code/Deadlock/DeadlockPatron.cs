using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The patron's primary weapon, from citadel_weapon_bosstier3_set: 106 a shot on a 0.53 s cycle
/// out to 3000 units, falling to 10% of that past 1000. A shot on the head box pays the weapon's
/// crit curve (m_flCritBonusStart/End 1.65 and 1.65 over m_flCritBonusStartRange/EndRange 500/1500,
/// m_flCritBonusAgainstNPCs 0), and its muzzle flash is the weapon's own
/// m_szMuzzleFlashEffectName. The laser, arm slam and AoE wave belong to
/// the target's own objective spec. The phase-two sight range caps the reach the same way it caps
/// the laser.
/// </summary>
[Hide]
public sealed partial class DeadlockPatron : Component
{
	[Property] public DeadlockPracticeTarget Target { get; set; }

	// m_Phase2DamagePulseModifier: 75 a pulse to at most three pawns inside 750 units. The
	// modifier carries no interval of its own, so the cadence is the one number here the data
	// does not fix; it is exposed rather than buried.
	[Property] public float PulseInterval { get; set; } = 1f;

	private sealed record Weapon( float Damage, float Cycle, float Range, float FalloffStart, float FalloffEnd, float FalloffEndScale,
		string Tracer, float CritStart, float CritEnd, float CritStartRange, float CritEndRange, float CritNpcBonus, string Muzzle );

	private const string DefaultTracer = "particles/weapon_fx/default_tracer.vpcf";

	private static Weapon weapon;

	private static Weapon WeaponFor
	{
		get
		{
			if ( weapon is not null ) return weapon;
			var primary = DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "citadel_weapon_bosstier3_set" )
				?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
			float Read( string key, float fallback, float min, float max )
			{
				var value = primary?.GetFloatProperty( key, fallback ) ?? fallback;
				return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
			}
			float range = Read( "m_flRange", 3000, 100, 5000 );
			string tracer = primary?.GetStringProperty( "m_szBulletTravelTracerParticle", DefaultTracer );
			weapon = new Weapon( Read( "m_flBulletDamage", 106, 1, 1000 ), Read( "m_flCycleTime", .53f, .05f, 5 ), range,
				MathF.Min( Read( "m_flDamageFalloffStartRange", 1000, 0, 5000 ), range ),
				MathF.Min( Read( "m_flDamageFalloffEndRange", 3000, 0, 5000 ), range ),
				Math.Clamp( Read( "m_flDamageFalloffEndScale", .1f, 0, 1 ), .01f, 1 ),
				string.IsNullOrEmpty( tracer ) ? DefaultTracer : tracer,
				Read( "m_flCritBonusStart", 1, 1, 10 ), Read( "m_flCritBonusEnd", 1, 1, 10 ),
				Read( "m_flCritBonusStartRange", 0, 0, 50000 ), Read( "m_flCritBonusEndRange", 0, 0, 50000 ),
				Read( "m_flCritBonusAgainstNPCs", 0, 0, 10 ),
				primary?.GetStringProperty( "m_szMuzzleFlashEffectName" ) ?? "" );
			return weapon;
		}
	}

	private float nextShot, tracerUntil;
	private GameObject tracer, tracerEnd;
	private DeadlockParticleEffect tracerFx;

	// The unit entry's arm attack and shrine attack, and the phase-two pulse modifier. Read once:
	// the arm's own damage, hit time and health band are class fields the shipped entry does not
	// set, so the slam keeps its timing, radius and ground hit and deals what the data carries.
	private sealed record Abuse( float ArmRadius, float ArmCooldownMin, float ArmCooldownMax, string ArmGround,
		float PulseRadius, float PulseDamage, int PulseTargets, float ShrineLoss, float ShrineInterval );

	private static Abuse abuse;

	private static Abuse AbuseFor
	{
		get
		{
			if ( abuse is not null ) return abuse;
			var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_boss_tier3" );
			float Read( string key, float fallback, float min, float max )
			{
				float value = unit?.GetFloatProperty( key, fallback ) ?? fallback;
				return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
			}
			var pulse = unit?.GetSubCollection( "m_Phase2DamagePulseModifier" );
			float Pulse( string key, float fallback, float min, float max )
			{
				float value = pulse?.GetFloatProperty( key, fallback ) ?? fallback;
				return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
			}
			abuse = new Abuse( Read( "m_flArmAttackRadius", 150, 1, 2000 ), Read( "m_flArmAttackCooldownMin", 4, .1f, 120 ),
				Read( "m_flArmAttackCooldownMax", 10, .1f, 120 ), unit?.GetStringProperty( "m_ArmAttackGroundHit" ) ?? "",
				Pulse( "m_flRadius", 750, 1, 5000 ), Pulse( "m_flDamagePerPulse", 75, 1, 5000 ),
				Math.Clamp( (int)Pulse( "m_iMaxTargets", 3, 1, 24 ), 1, 24 ),
				Read( "m_flShrineAttackHealthLossPerAttack", .15f, 0, 1 ), Read( "m_flShrineAttackMinTimeBetweenAttacks", 10, 1, 120 ) );
			return abuse;
		}
	}

	private float nextArm, nextPulse, nextShrine;
	private GameObject armFx;

	protected override void OnUpdate()
	{
		if ( tracer.IsValid() && Time.Now >= tracerUntil ) tracer.Enabled = false;
		// The brain sits on the patron it fires for, so one whose attach ran before the map built the
		// body finds it here instead of staying silent for the round.
		if ( !Target.IsValid() ) Target = GetComponent<DeadlockPracticeTarget>( true );
		if ( Scene.IsEditor || !Networking.IsHost || !Target.IsValid() || !Target.Active ) return;
		if ( Target.DefendingTeam is not (2 or 3) || Target.DamageTaken >= Target.TotalHealth || Target.Transforming ) return;
		TickAbilities();
		if ( Time.Now < nextShot ) return;
		float range = Range();
		if ( NearestPawn( Muzzle(), range ) is not { } pawn )
		{
			nextShot = Time.Now + .25f;
			return;
		}
		Fire( pawn, range );
	}

	private void TickAbilities()
	{
		var spec = AbuseFor;
		float now = Time.Now;
		if ( Target.PhaseTwo && now >= nextPulse )
		{
			nextPulse = now + MathF.Max( .1f, PulseInterval );
			Pulse( spec );
		}
		if ( now >= nextArm )
		{
			nextArm = now + Random.Shared.NextSingle() * MathF.Max( 0, spec.ArmCooldownMax - spec.ArmCooldownMin ) + spec.ArmCooldownMin;
			if ( NearestPawn( Muzzle(), spec.ArmRadius ) is { } close ) Slam( spec, close );
		}
		if ( now >= nextShrine )
		{
			nextShrine = now + spec.ShrineInterval;
			ShrineAttack( spec );
		}
	}

	// m_flArmAttackRadius: the slam's footprint. Its damage and hit time are class fields the
	// entry leaves unset, so the swing draws the ground hit and lands nothing it cannot cite.
	private void Slam( Abuse spec, Component pawn )
	{
		if ( string.IsNullOrEmpty( spec.ArmGround ) ) return;
		ShowGround( spec.ArmGround, pawn.WorldPosition );
	}

	private void ShowGround( string path, Vector3 at )
	{
		if ( Application.IsDedicatedServer || DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
		if ( armFx.IsValid() ) armFx.Destroy();
		armFx = new GameObject( true, "Patron slam" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		armFx.Components.Create<DeadlockParticleEffect>().Particle = particle;
	}

	private void Pulse( Abuse spec )
	{
		int sent = 0;
		var counted = new List<(float Distance, Component Pawn)>();
		void Consider( Component pawn )
		{
			if ( !pawn.Active || !DeadlockSouls.Eligible( pawn ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( pawn.GameObject );
			if ( team is not (2 or 3) || team == Target.DefendingTeam ) return;
			float distance = pawn.WorldPosition.DistanceSquared( Target.WorldPosition );
			if ( distance > spec.PulseRadius * spec.PulseRadius ) return;
			counted.Add( (distance, pawn) );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
		counted.Sort( (a, b) => a.Distance.CompareTo( b.Distance ) );
		foreach ( var (_, pawn) in counted )
		{
			if ( sent++ >= spec.PulseTargets ) break;
			if ( pawn.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			receiver.OnDamage( new DamageInfo { Attacker = Target.GameObject, Position = pawn.WorldPosition, Damage = spec.PulseDamage } );
		}
	}

	// The shrine attack takes a fixed share of a shrine's health on its own clock. The unit entry
	// stores where the patron last attacked; the modifier itself names no side, so this aims at
	// the attacker's shrine: the only shrine left standing while the patron is under siege.
	private void ShrineAttack( Abuse spec )
	{
		if ( spec.ShrineLoss <= 0 ) return;
		DeadlockPracticeTarget nearest = null;
		float distance = float.MaxValue;
		foreach ( var target in Scene.GetAllComponents<DeadlockPracticeTarget>() )
		{
			if ( !target.IsValid() || !target.Active || target == Target || target.DamageTaken >= target.TotalHealth ) continue;
			if ( target.GetComponent<DeadlockEntity>()?.Classname != "destroyable_building" ) continue;
			if ( target.DefendingTeam is not (2 or 3) || target.DefendingTeam == Target.DefendingTeam ) continue;
			float d = target.WorldPosition.DistanceSquared( Target.WorldPosition );
			if ( d >= distance ) continue;
			nearest = target;
			distance = d;
		}
		nearest?.LoseFraction( spec.ShrineLoss );
	}

	protected override void OnDisabled()
	{
		if ( armFx.IsValid() ) armFx.Destroy();
		armFx = null;
		if ( muzzleFx.IsValid() ) muzzleFx.Destroy();
		muzzleFx = null;
		muzzleFlash = null;
		if ( tracerEnd.IsValid() ) tracerEnd.Destroy();
		tracer = tracerEnd = null;
		tracerFx = null;
	}


	private float Range()
	{
		var spec = WeaponFor;
		return Target.PhaseTwo && Target.PhaseTwoSight > 0 ? MathF.Min( Target.PhaseTwoSight, spec.Range ) : spec.Range;
	}

	private Component NearestPawn( Vector3 origin, float range )
	{
		Component best = null;
		float nearest = range * range;
		void Consider( Component candidate )
		{
			if ( candidate is not { Active: true } || !DeadlockSouls.Eligible( candidate ) ) return;
			// An invisible hero inside its spotted radius is not a target the patron's weapon can pick.
			if ( DeadlockHero.HiddenFrom( candidate.GameObject, GameObject ) ) return;
			int team = DeadlockLaneRoutes.TeamFor( candidate.GameObject );
			if ( team is not (2 or 3) || team == Target.DefendingTeam ) return;
			float distance = origin.DistanceSquared( DeadlockMidboss.Aim( candidate.GameObject ) );
			if ( distance >= nearest ) return;
			best = candidate;
			nearest = distance;
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( !hero.KnockedOut ) Consider( hero );
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.GetComponent<DeadlockHero>() is null ) Consider( pc );
		return best;
	}

	private Vector3 Muzzle()
	{
		if ( Target.Body.IsValid() && Target.Body.Model is { } model )
		{
			var center = Target.Body.WorldTransform.PointToWorld( model.Bounds.Center );
			return center + Vector3.Up * (model.Bounds.Size.z * Target.Body.WorldScale.z * .4f);
		}
		return Target.WorldPosition + Vector3.Up * 96;
	}

	private void Fire( Component pawn, float range )
	{
		var spec = WeaponFor;
		var muzzle = Muzzle();
		var aim = DeadlockMidboss.Aim( pawn.GameObject );
		if ( muzzle.Distance( aim ) > range ) return;
		var sight = Scene.Trace.Ray( muzzle, aim ).IgnoreGameObjectHierarchy( Target.GameObject )
			.IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
		if ( sight.Hit || sight.StartedSolid )
		{
			nextShot = Time.Now + .25f;
			return;
		}
		nextShot = Time.Now + Math.Max( .1f, spec.Cycle );
		float distance = muzzle.Distance( aim );
		float scale = distance <= spec.FalloffStart ? 1 : MathX.Lerp( 1, spec.FalloffEndScale,
			Math.Clamp( (distance - spec.FalloffStart) / MathF.Max( 1, spec.FalloffEnd - spec.FalloffStart ), 0, 1 ) );
		// A head box pays the weapon's crit curve; an NPC victim carries its own bonus on top of the multiplier.
		var head = Headshot( pawn.GameObject, aim );
		float crit = head ? CritAt( spec, distance, pawn.GameObject ) : 1f;
		if ( pawn.GameObject.GetComponentInParent<Component.IDamageable>() is { } receiver )
		{
			var hit = new DamageInfo { Attacker = Target.GameObject, Position = aim, Damage = spec.Damage * scale * crit };
			if ( head ) hit.Tags.Add( "crit" );
			receiver.OnDamage( hit );
		}
		ShowMuzzleFlash( muzzle, spec.Muzzle );
		ShowTracer( muzzle, aim, spec.Tracer );
	}

	// The weapon's crit curve at a distance, and the extra an NPC body carries (m_flCritBonusAgainstNPCs).
	private static float CritAt( Weapon spec, float distance, GameObject victim )
	{
		var span = spec.CritEndRange - spec.CritStartRange;
		var t = span > 0f ? Math.Clamp( (distance - spec.CritStartRange) / span, 0f, 1f ) : 0f;
		float multiplier = spec.CritStart + (spec.CritEnd - spec.CritStart) * t;
		if ( victim.GetComponentInParent<BaseCombatNpc>().IsValid() ) multiplier += spec.CritNpcBonus;
		return MathF.Max( 0f, multiplier );
	}

	// The round's own head box: a bone named for the head, the same read the heroes' weapons make.
	private bool Headshot( GameObject victim, Vector3 aim )
	{
		var trace = Scene.Trace.Ray( Muzzle(), aim ).IgnoreGameObjectHierarchy( Target.GameObject )
			.WithoutTags( "trigger", "playerclip", "npcclip", DeadlockHero.HurtboxTag )
			.UseHitboxes().Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() ||
			(trace.GameObject != victim && !victim.IsDescendant( trace.GameObject )) ) return false;
		return trace.Hitbox?.Bone?.Name is { } bone && bone.Contains( "head", StringComparison.OrdinalIgnoreCase );
	}

	private GameObject muzzleFx;
	private DeadlockParticleEffect muzzleFlash;

	private void ShowMuzzleFlash( Vector3 at, string path )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ) return;
		if ( !muzzleFx.IsValid() || !muzzleFlash.IsValid() )
		{
			if ( DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
			if ( muzzleFx.IsValid() ) muzzleFx.Destroy();
			muzzleFx = new GameObject( true, "Patron muzzle" ) { NetworkMode = NetworkMode.Never };
			muzzleFlash = muzzleFx.Components.Create<DeadlockParticleEffect>();
			muzzleFlash.Particle = particle;
		}
		muzzleFx.WorldPosition = at;
		muzzleFlash.Play();
	}

	private void ShowTracer( Vector3 from, Vector3 to, string path )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ) return;
		if ( !tracerEnd.IsValid() || !tracerFx.IsValid() )
		{
			if ( DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return;
			if ( tracerEnd.IsValid() ) tracerEnd.Destroy();
			if ( tracer.IsValid() ) tracer.Destroy();
			tracerEnd = new GameObject( true, "Patron aim" ) { NetworkMode = NetworkMode.Never, WorldPosition = to };
			tracer = new GameObject( false, "Patron tracer" ) { NetworkMode = NetworkMode.Never, WorldPosition = from };
			tracerFx = tracer.Components.Create<DeadlockParticleEffect>();
			tracerFx.Particle = particle;
			tracerFx.ControlPoints = [tracer, tracerEnd];
		}
		tracerEnd.WorldPosition = to;
		tracer.WorldPosition = from;
		if ( tracer.Enabled && tracerFx.IsValid() ) tracerFx.Play();
		else tracer.Enabled = true;
		tracerUntil = Time.Now + .2f;
	}
}

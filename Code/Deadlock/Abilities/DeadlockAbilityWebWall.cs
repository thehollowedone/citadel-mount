using System;

namespace Deadlock;

/// <summary>
/// Trapper's Web Wall (ability_trapper_webwall): a web strung across what the cast is aimed down, between the two
/// surfaces either side of the aimed point - the entry places a deployed object within AbilityCastRange (40m) and
/// bounds the span it may bridge by MinWallToWallDistance (3m) and MaxWallToWallDistance (100m), and the shipped
/// assets draw it as a cable. It arms WebArmTime (0.5) after it lands, stands WebDuration (120), and every
/// WebWallTickRate (0.15) checks what touches its Radius (0.6m) thickness: the touch takes DPS (40, spirit-scaled at
/// 0.279) for DebuffDuration (3) on the ability's own TickRate (0.5), slowed SlowPercent (80), and silenced for
/// SilenceDuration (0 until its last tier pays 2.5). The game's wall blocks the path as a body; nothing here blocks,
/// the slow and the damage are what it does.
/// </summary>
public sealed class DeadlockAbilityWebWall : DeadlockAbility
{
	private Vector3 start;
	private Vector3 end;
	private float arm;
	private float life;
	private float carry;
	private float hit;
	private bool standing;
	private DeadlockParticleEffect web;
	private DeadlockSoundVoice hum;

	public DeadlockAbilityWebWall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "WebDuration", 120f ) <= 0f || Property( "SlowPercent" ) <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 40f * DeadlockHeroData.UnitsPerMeter );
		var center = across.Length > range ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;

		// The web runs across the aim: one anchor each side of the aimed point, as far out as the entry lets it bridge.
		var reach = Property( "MaxWallToWallDistance", 100f * DeadlockHeroData.UnitsPerMeter );
		var heading = across.Length > 1f ? across.Normal : Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var side = Rotation.FromYaw( DeadlockHero.YawOf( heading ) + 90f ).Forward;
		if ( !Anchor( center, side, reach, out var right ) || !Anchor( center, -side, reach, out var left ) ) return false;
		if ( (right - left).Length < Property( "MinWallToWallDistance", 3f * DeadlockHeroData.UnitsPerMeter ) ) return false;

		start = left;
		end = right;
		arm = Property( "WebArmTime", 0.5f );
		life = Property( "WebDuration", 120f );
		carry = 0f;
		standing = true;

		var middle = (start + end) * .5f;
		var facing = Rotation.LookAt( end - start );
		Play( Slot.Data?.GetSubCollection( "m_deploymentInfo" )?.GetStringProperty( "m_previewParticle" ), center, facing, false );
		web = Play( Slot.Data?.GetStringProperty( "m_WebWallParticle" ), middle, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strWebWallCreated" ), middle );
		hum = Loop( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_LoopingSound" ), middle );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !standing )
		{
			Finish();
			return;
		}

		life -= dt;
		if ( life <= 0f )
		{
			Finish();
			return;
		}

		if ( arm > 0f )
		{
			arm -= dt;
			return;
		}

		hit -= dt;
		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "WebWallTickRate", 0.15f ), 0.05f );
		Catch();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref web );
		hum?.Stop();
		hum = null;
		if ( standing )
		{
			var middle = (start + end) * .5f;
			Play( Slot.Data?.GetStringProperty( "m_WebWallDestroyedParticle" ), middle, Rotation.LookAt( end - start ), false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strWebWallDestroyed" ), middle );
		}
		standing = false;
	}

	// Everything touching the web this tick takes the silk's slow and its bite.
	private void Catch()
	{
		foreach ( var target in LineTargets( start, end, Reach ) )
		{
			DeadlockStatus.Apply( target, Silk );
			if ( Silence > 0f )
				DeadlockStatus.Apply( target, new DeadlockStatusSpec
				{
					Attacker = Hero.GameObject,
					Name = Slot.Key + ".silence",
					Duration = Silence,
					Silenced = true,
				} );
			// The hit effect is the web taking hold, shown once a second rather than on every one of its checks.
			if ( hit > 0f ) continue;
			hit = 1f;
			Play( Slot.Data?.GetStringProperty( "m_WebWallHitParticle" ), target.WorldPosition + Vector3.Up * 32f, Rotation.Identity, false );
		}
	}

	// The span the web reaches off its own thread: its Radius is the silk's thickness, and a body's own width on top.
	private float Reach => MathF.Max( Property( "Radius", .6f * DeadlockHeroData.UnitsPerMeter ), 16f ) + Hero.Radius;

	private float Silence => Property( "SilenceDuration" );

	private DeadlockStatusSpec Silk => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 3f ),
		SlowPercent = Property( "SlowPercent", 80f ),
		DamagePerSecond = Scaled( "DPS", Property( "DPS", 40f ) ),
		TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
		Particle = DebuffModifier?.GetStringProperty( "m_strParticleStatusEffect" ),
	};

	// Where the web may tie off this side: the first surface the ray meets out to the entry's longest bridge. A body
	// standing in the way is not a wall, so that side finds no anchor.
	private bool Anchor( Vector3 from, Vector3 direction, float reach, out Vector3 at )
	{
		at = from;
		var trace = Hero.Scene.Trace.Ray( from, from + direction * reach )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( !trace.Hit || trace.StartedSolid ) return false;
		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is not null ) return false;
		at = trace.EndPosition;
		return true;
	}

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );
}

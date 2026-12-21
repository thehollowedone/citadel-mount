using System;

namespace Deadlock;

/// <summary>
/// Deadpack's Chimera Mk1 (ability_deadpack_rocketeer): the jetpack takes the hero up after its AbilityCastDelay
/// (0.7) and flies it along the look for AbilityChannelTime (5s), and where the flight ends - the channel's length,
/// the ground it touches or a heat bar that has topped out - it bursts for ExplosionDamage (70, spirit-scaled) in
/// Radius (6.5m) and takes MaxHealthSelfDamagePercent (10) of the hero's health for the ride. A wall is not one of
/// those ends: the pack bounces off it, m_flBounceBackZSpeed (700) up and its own speed returned off the face no
/// wider than m_flBounceBackXYSpeedLimit (1000), and flies on with what is left of the channel.
/// <para>
/// The flight builds the hero's heat as the game's does: HeatGainLaunch (18) on the takeoff, then HeatGainRate (33) a
/// second while it flies. A bar that tops out overheats the pack: it runs OverheatStunDelayDuration (2.5) more and
/// then dives where it is, and the pack stays shut until the heat has vented to nothing (HeatDrainRate, on the
/// ground or a zipline) - the game's cooling down. A cast while it is shut is refused.
/// The VTOL's faster build (HeatGainRateVTOL) has no hover mode here, since this flight always runs forward.
/// </para>
/// <para>
/// The takeoff is the pack's own: m_flFromGroundThrustAddZ (850) off the ground, and a cast started in the air has
/// nothing to push off (m_strLaunchGroundSound against m_strLaunchAirSound). m_flMinAimAngle (30) refuses a press
/// aimed at the hero's own body, the reading the leap takes of the same value. The flight loops
/// m_strRocketeerLoopingSound, the burst wears m_ExplosionFX, and the wall it bounces off is found
/// m_flPlayerCollisionLookaheadFrames (5) ahead. The heat bar beeps at m_flHeatWarningFraction (0.7) and holds
/// m_strMaxHeatLoopingSound once it tops out, both from <see cref="DeadlockHero"/>'s heat pool.
/// </para>
/// </summary>
public sealed class DeadlockAbilityRocketeer : DeadlockAbility
{
	public override bool ClaimsMovement => flying;

	private bool flying;
	private float pending;
	private float left;
	private bool lifted;
	private DeadlockParticleEffect jet;
	private DeadlockSoundVoice engine;

	public DeadlockAbilityRocketeer( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "ExplosionDamage" ) <= 0f || Property( "AbilityChannelTime" ) <= 0f ) return false;
		// An overheated pack stays shut until it has cooled, the game's own lockout.
		if ( !Hero.HeatUsable ) return false;

		// m_flMinAimAngle (30) is how far off the hero's feet the aim must stay - an angle read from straight
		// down, the reading the leap takes of the same value - so a press aimed at the hero's own body is refused.
		var ray = aim.EndPosition - Hero.EyePoint;
		if ( MathF.Atan2( -ray.z, MathF.Max( ray.WithZ( 0f ).Length, 1f ) ).RadianToDegree()
			> 90f - (Slot.Data?.GetFloatProperty( "m_flMinAimAngle", 30f ) ?? 30f) )
			return Hero.NoteCastRefusal( "rocket-aim" );

		pending = Property( "AbilityCastDelay", 0.7f );
		left = Property( "AbilityChannelTime", 5f );
		flying = true;
		lifted = false;
		jet = Play( Slot.Data?.GetStringProperty( "m_AmbientParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( !flying ) return;

		var controller = Hero.Controller;
		if ( pending > 0f ) return;

		left -= dt;
		lifted |= !controller.IsOnGround;
		var velocity = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward * (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed);
		// The takeoff thrust carries the rise and the pack brakes the fall to a glide for the rest of the flight.
		var vz = controller.Velocity.z;
		velocity = velocity.WithZ( vz > 0f ? vz : MathF.Max( vz, -250f ) );

		// A wall is met with the pack's own bounce; it is looked for m_flPlayerCollisionLookaheadFrames (5) ahead.
		if ( WallAhead( velocity * dt, out var wall ) )
			velocity = Bounce( velocity, wall.Normal );

		controller.Velocity = velocity;
		controller.Move();

		// Flying builds heat; a bar that tops out dives once its overheat hang has run.
		Hero.AddResource( Property( "HeatGainRate", 33f ) * dt );
		if ( Hero.OverheatDue( dt ) || left <= 0f || (lifted && controller.IsOnGround) )
			Burst();
	}

	public override void Tick( float dt )
	{
		if ( !flying || pending <= 0f ) return;
		pending -= dt;
		if ( pending > 0f ) return;

		// A cast started in the air has no ground to push off: the flight begins where the hero already is.
		var fromGround = Hero.Controller.IsValid() && Hero.Controller.IsOnGround;
		if ( fromGround )
			Hero.Launch( Vector3.Zero, Slot.Data?.GetFloatProperty( "m_flFromGroundThrustAddZ", 850f ) ?? 850f );

		Hero.AddResource( Property( "HeatGainLaunch", 18f ) );
		PlaySound( Slot.Data?.GetStringProperty( fromGround ? "m_strLaunchGroundSound" : "m_strLaunchAirSound" ) );
		engine = Loop( Slot.Data?.GetStringProperty( "m_strRocketeerLoopingSound" ) );
	}

	public override void End()
	{
		flying = false;
		engine = null;
		DeadlockHero.StopEffect( ref jet );
	}

	private void Burst()
	{
		flying = false;
		var at = Hero.WorldPosition;
		Play( Slot.Data?.GetStringProperty( "m_ExplosionFX", Slot.ImpactParticle ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );
		DamageArea( at, Property( "Radius", 6.5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "ExplosionDamage", Property( "ExplosionDamage" ) ) );

		var self = Hero.MaxHealth * Property( "MaxHealthSelfDamagePercent", 10f ) * 0.01f;
		if ( self > 0f )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = self } );
		Finish();
	}

	/// <summary>The wall the flight is about to run into, looked for m_flPlayerCollisionLookaheadFrames (5) ahead.</summary>
	private bool WallAhead( Vector3 step, out SceneTraceResult wall )
	{
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ), new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.8f ) );
		var frames = MathF.Max( 1f, Slot.Data?.GetFloatProperty( "m_flPlayerCollisionLookaheadFrames", 5f ) ?? 5f );
		wall = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + step * frames )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		return wall.Hit && !wall.StartedSolid && wall.GameObject.IsValid() && MathF.Abs( wall.Normal.z ) <= 0.7f;
	}

	/// <summary>
	/// The pack against a wall: the horizontal comes back off the face, no faster than
	/// m_flBounceBackXYSpeedLimit (1000), and a pack that is not already rising is pushed up at
	/// m_flBounceBackZSpeed (700) - 306 units, 7.8m, at the hero's 800 gravity. Holding the look into the wall
	/// bounces again each time the pack has fallen back to the contact.
	/// </summary>
	private Vector3 Bounce( Vector3 velocity, Vector3 normal )
	{
		var face = normal.WithZ( 0f );
		if ( face.Length < 0.01f ) return velocity;
		face = face.Normal;

		var flat = velocity.WithZ( 0f );
		flat -= face * (2f * Vector3.Dot( flat, face ));

		var limit = Slot.Data?.GetFloatProperty( "m_flBounceBackXYSpeedLimit", 1000f ) ?? 1000f;
		if ( flat.Length > limit ) flat = flat.Normal * limit;

		var z = velocity.z;
		if ( z <= 0f )
			z = Slot.Data?.GetFloatProperty( "m_flBounceBackZSpeed", 700f ) ?? 700f;

		return flat.WithZ( z );
	}
}

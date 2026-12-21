using System;

namespace Deadlock;

/// <summary>
/// Ivy's Air Drop (citadel_ability_tengu_airlift): the cast takes the hero off the ground and flies it, and where the
/// flight lets go the bomb leaves the hands toward the aim and bursts for ExplodeDamage (115, spirit-scaled) out to
/// OnLandDamageRadius (20m), wearing the game's spawn and burst particles and its explode sound (m_strExplodeSound).
/// <para>
/// The flight is the entry's own FLYING behaviour, in its numbers: AbilityCastDelay (0.1) with the bomb held, a climb
/// of m_flBoostSpeedUp (1000) ending at m_flBoostEndVerticalSpeed (50) - 623 units (15.8m) of rise in 1.19s under the
/// hero's own gravity - then the cruise for AbilityDuration (21s) at m_flTargetAirSpeedBase (393.701, 10 m/s),
/// reached from a standstill in 1.1s at m_flAcceleration (9, metres a second squared) and given up at
/// m_flDecceleration. The strafe axis is m_flAirSideSpeedPercent (-80) of that speed. The look pitches the flight
/// while m_bUsesFlightControls is set, no steeper down than m_flMaxPitchDown (89), and the descent settles at
/// m_flChannelingMaxFallSpeed (5 m/s) at m_flChannelingAirDrag (3 a second). The hero stays between
/// m_flMinFlyHeight (80) and m_flMaxFlyHeight (1720) over the floor beneath it: 2m to 43.7m.
/// </para>
/// <para>
/// Three more of the entry's numbers steer that cruise: the forward key holds m_flTargetAirSpeedFast (866.142, 22 m/s)
/// where it is released at the base speed, the heading turns toward the keys no faster than m_flTrackAmount (150 a
/// second), and a wall takes the flight down to m_flMoveCollideSpeed (393.701) rather than stopping it.
/// </para>
/// <para>
/// The held bomb hangs at the caster's own offsets (m_flHoldBombOffsetX 60, Y 30, Z -20) and holds
/// m_strHoldBombLoopSound until m_strBombLaunchSound takes it; the cast is its own m_strCastSound. It bursts at the
/// aim once the throw from the hands at m_flBombReleaseSpeed (1200) has arrived.
/// </para>
/// <para>
/// The allied hero the cone catches (m_nAbilityTargetTypes HERO_FRIENDLY, 40 degrees, AbilityCastRange 22m) is carried
/// through the whole flight on the grab modifier's spring: the hold point sits m_flVerticalOffset (-120) along the
/// caster's own travel, the gap closes at m_flDampingFactor (20 a second) and never slower than the caster flies
/// (m_bChaseAtLeastSourceSpeed), and an ally wedged further than m_flStuckDistance (320) from the hold is drawn up to
/// the caster's height instead. The hold owns the ally's travel and its gun (m_nEnabledStateMask) and wears the grab's
/// own effect, buff particle and two sounds.
/// </para>
/// <para>
/// Letting go hands the ally m_flAllyDelayedBoostTime (0.15s) later the takeoff's boost (m_flBoostSpeedUp) on top of
/// the travel it was carried at (m_bZeroVelocityOnEnd off), cut by m_flCrouchLaunchReduction (0.6) for a crouched
/// ally, with the exploding-ally modifier's launch sound and effect.
/// </para>
/// </summary>
public sealed class DeadlockAbilityAirlift : DeadlockAbility
{
	private enum Step { None, Hold, Boost, Fly, Throw }

	private Step step;
	private float stepTime;
	private float left;
	private float holdFor;
	private Vector3 drop;
	private float throwFor;
	private DeadlockParticleEffect hold;
	private DeadlockParticleEffect flight;
	private DeadlockParticleEffect grab;
	private DeadlockSoundVoice wings;
	private DeadlockSoundVoice allyLoop;

	// The carried ally: held while the caster flies, then handed the boost once its delay has run out.
	private readonly DeadlockBodyCarry carry = new();
	private GameObject ally;
	private GameObject payload;
	private float launchIn;
	private bool crouchedOnExit;
	private bool burst;

	// The entry's own numbers, read once at the cast rather than every frame.
	private float speed, fast, accel, decel, side, boost, boostEnd, minFly, maxFly, drag, fall, pitchDown,
		track, collide, bombSpeed, bombOffset;
	private bool flightControls;

	// The grab modifier's spring and the ally's launch, all from m_GrabModifier and the entry's own fields.
	private float verticalOffset, damping, stuck, crouchReduction, boostTime;
	private bool chase;
	private KVObject grabModifier;

	public DeadlockAbilityAirlift( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The flight owns the hero's movement from the press until the bomb leaves the hands.
	public override bool ClaimsMovement => step is Step.Hold or Step.Boost or Step.Fly;

	// A press while the flight runs is the release, not a second cast.
	internal override bool TakesRepeat => step is Step.Boost or Step.Fly;

	internal override bool Repeat( SceneTraceResult aim )
	{
		if ( !TakesRepeat ) return false;
		Throw( aim.EndPosition );
		return true;
	}

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "ExplodeDamage", Property( "ExplodeDamage" ) ) <= 0f || Property( "OnLandDamageRadius" ) <= 0f )
			return false;

		speed = Field( "m_flTargetAirSpeedBase", 393.701f );
		fast = Field( "m_flTargetAirSpeedFast", 866.142f );
		accel = Field( "m_flAcceleration", 9f ) * DeadlockHeroData.UnitsPerMeter;
		decel = Field( "m_flDecceleration", 9f ) * DeadlockHeroData.UnitsPerMeter;
		side = MathF.Abs( Field( "m_flAirSideSpeedPercent", -80f ) ) * .01f;
		boost = Field( "m_flBoostSpeedUp", 1000f );
		track = Field( "m_flTrackAmount", 150f );
		collide = Field( "m_flMoveCollideSpeed", 393.701f );
		boostEnd = Field( "m_flBoostEndVerticalSpeed", 50f );
		minFly = Field( "m_flMinFlyHeight", 80f );
		maxFly = Field( "m_flMaxFlyHeight", 1720f );
		drag = Field( "m_flChannelingAirDrag", 3f );
		fall = Field( "m_flChannelingMaxFallSpeed", 5f ) * DeadlockHeroData.UnitsPerMeter;
		pitchDown = Field( "m_flMaxPitchDown", 89f );
		bombSpeed = MathF.Max( 1f, Field( "m_flBombReleaseSpeed", 1200f ) );
		bombOffset = Field( "m_flBombDropReleaseOffset" );
		flightControls = Slot.Data?.GetBooleanProperty( "m_bUsesFlightControls" ) ?? true;

		grabModifier = Slot.Data?.GetSubCollection( "m_GrabModifier" );
		verticalOffset = grabModifier?.GetFloatProperty( "m_flVerticalOffset", -120f ) ?? -120f;
		damping = grabModifier?.GetFloatProperty( "m_flDampingFactor", 20f ) ?? 20f;
		stuck = grabModifier?.GetFloatProperty( "m_flStuckDistance", 320f ) ?? 320f;
		chase = grabModifier?.GetBooleanProperty( "m_bChaseAtLeastSourceSpeed" ) ?? true;
		crouchReduction = Field( "m_flCrouchLaunchReduction", 0.6f );
		boostTime = MathF.Max( 0f, Field( "m_flAllyDelayedBoostTime", 0.15f ) );

		step = Step.Hold;
		stepTime = 0f;
		holdFor = Property( "AbilityCastDelay", 0.1f );
		left = Property( "AbilityDuration", 21f );

		var held = HoldPoint();
		hold = Play( Slot.Data?.GetStringProperty( "m_HoldBombEffect" ), held, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		Loop( Slot.Data?.GetStringProperty( "m_strHoldBombLoopSound" ), Hero.GameObject, held );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		Grab( aim );
		return true;
	}

	// The ally the cone catches. A cast aimed at the caster itself is the flight alone: a body cannot carry itself.
	private void Grab( SceneTraceResult aim )
	{
		var picked = AllyTarget( aim, Property( "AbilityCastRange", 22f * DeadlockHeroData.UnitsPerMeter ),
			Field( "m_flTargetingConeAngle", 40f ) );
		if ( !picked.IsValid() || picked == Hero.GameObject ) return;

		ally = picked;
		PlaySound( grabModifier?.GetStringProperty( "m_sStartSound" ), picked, picked.WorldPosition );
		grab = Play( grabModifier?.GetStringProperty( "m_GrabEffect" ), picked.WorldPosition, picked.WorldRotation, true, null, picked );
		allyLoop = Loop( grabModifier?.GetStringProperty( "m_sAmbientLoopingSound" ), picked, picked.WorldPosition );
	}

	// The ally on the grab's spring: the hold point sits m_flVerticalOffset along the caster's own travel
	// (m_eOffsetBasis EDragOffset_SourceVelocity), and the spring closes on it at m_flDampingFactor.
	private void Hold( float dt )
	{
		var body = ally;
		if ( !body.IsValid() ) return;

		var ride = body.GetComponentInParent<DeadlockHero>();
		if ( ride is not { Active: true, KnockedOut: false } )
		{
			LetGo();
			return;
		}

		var travel = Hero.Controller.IsValid() ? Hero.Controller.Velocity : Vector3.Zero;
		var basis = travel.Length > 1f ? travel.Normal : Vector3.Up;
		carry.Spring( body, Hero.WorldPosition + basis * verticalOffset, new DeadlockBodyCarry.Drag( damping, stuck, chase ),
			Hero.WorldPosition, travel.Length );
		carry.Step( dt, 0f );

		// The hold owns the ally's travel, so its own gravity must not build up under it: the body is placed by the
		// spring and its controller rests, which is also the state the launch hands back.
		if ( ride.Controller.IsValid() )
			ride.Controller.Velocity = Vector3.Zero;

		// The grab's state mask: the hold owns the ally's travel (ABILITY_MOVEMENT) and its gun (SHOOTING_DISABLED).
		// A status cannot be lifted early, so it is refreshed a frame at a time and lapses the frame after the release.
		DeadlockStatus.Apply( body, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = grabModifier?.GetStringProperty( "_my_subclass_name", "modifier_airlift_grab" ),
			Duration = dt * 2f,
			Root = true,
			MovementSilenced = true,
			Disarmed = true,
			Particle = grabModifier?.GetStringProperty( "m_strParticleEffect" ),
		} );
	}

	// The hold ends: the body stays where it is, its own travel and gun come back, and the grab's effect and loop stop.
	private void LetGo()
	{
		DeadlockHero.StopEffect( ref grab );
		allyLoop?.Stop();
		allyLoop = null;
		if ( ally.IsValid() )
			carry.Release( ally );
		ally = null;
	}

	public override void Tick( float dt )
	{
		stepTime += dt;

		switch ( step )
		{
			// The cast delay is the takeoff's own window: the hero is held for it and the climb starts at its end.
			case Step.Hold when stepTime >= holdFor:
			{
				step = Step.Boost;
				stepTime = 0f;
				var controller = Hero.Controller;
				if ( controller.IsValid() )
					controller.Velocity = controller.Velocity.WithZ( boost );

				var flying = Slot.Data?.GetSubCollection( "m_FlyingModifier" );
				flight = Play( flying?.GetStringProperty( "m_strParticleEffect" ), Hero.WorldPosition, Hero.WorldRotation, true );
				wings = Loop( flying?.GetStringProperty( "m_sAmbientLoopingSound" ) );
				break;
			}

			case Step.Boost:
			case Step.Fly:
				left -= dt;
				if ( left <= 0f )
					Throw( Hero.Aim( Property( "AbilityCastRange", 22f * DeadlockHeroData.UnitsPerMeter ) ).EndPosition );
				break;

			case Step.Throw:
				if ( launchIn > 0f || payload.IsValid() )
				{
					launchIn -= dt;
					if ( launchIn <= 0f )
						LaunchAlly();
				}

				if ( stepTime >= throwFor )
					Burst();

				// The cast is done once the bomb has burst and the ally has left the hold.
				if ( burst && launchIn <= 0f )
					Finish();
				break;
		}
	}

	public override void Move( float dt )
	{
		var controller = Hero.Controller;
		if ( !controller.IsValid() ) return;

		switch ( step )
		{
			case Step.Boost:
				Climb( controller, dt );
				break;

			case Step.Fly:
				Cruise( controller, dt );
				break;
		}

		// The ally is held after the caster has moved, so the spring chases where the flight is now.
		Hold( dt );
	}

	public override void End()
	{
		step = Step.None;
		DeadlockHero.StopEffect( ref hold );
		DeadlockHero.StopEffect( ref flight );
		wings = null;
		LetGo();
		carry.Clear();
		payload = null;
		launchIn = 0f;
	}

	// The takeoff: the entry's climb against the hero's own gravity, handed to the cruise at m_flBoostEndVerticalSpeed
	// and stopped early at the ceiling.
	private void Climb( CharacterController controller, float dt )
	{
		var velocity = controller.Velocity;
		var rise = velocity.z - Hero.EffectiveGravity * dt;

		if ( rise <= boostEnd || (OverFloor( out var over ) && over >= maxFly) )
		{
			step = Step.Fly;
			stepTime = 0f;
			rise = MathF.Max( rise, boostEnd );
		}

		controller.Velocity = velocity.WithZ( rise );
		controller.Move();
	}

	// The flight proper: the keys drive the horizontal toward the entry's air speed, the look sets the climb, and the
	// altitude band keeps the hero over the floor.
	private void Cruise( CharacterController controller, float dt )
	{
		var velocity = controller.Velocity;
		var wish = WishDirection();
		var flat = velocity.WithZ( 0f );
		var rate = (wish.Length > 0.01f ? accel : decel) * dt;
		var target = Heading( flat, wish, dt ) * (AirSpeed() * wish.Length);
		var delta = target - flat;
		flat = delta.Length <= rate ? target : flat + delta.Normal * rate;

		// The wall the flight runs into takes it down to m_flMoveCollideSpeed, never to a stop.
		if ( flat.Length > 0.01f && Blocked( flat * dt ) && flat.Length > collide )
			flat = flat.Normal * collide;

		var climb = CruiseClimb();
		var rise = velocity.z + (climb - velocity.z) * (1f - MathF.Exp( -drag * dt ));
		if ( OverFloor( out var over ) )
		{
			if ( over <= minFly ) rise = MathF.Max( rise, 0f );
			if ( over >= maxFly ) rise = MathF.Min( rise, 0f );
		}

		controller.Velocity = flat.WithZ( rise );
		controller.Move();
	}

	// The climb the look asks for: the flight speed along the view's elevation, no steeper down than m_flMaxPitchDown
	// and settling at m_flChannelingMaxFallSpeed. A flight without flight controls holds its altitude.
	private float CruiseClimb()
	{
		if ( !flightControls ) return 0f;

		var look = Hero.EyeAngles.ToRotation().Forward;
		var up = MathF.Max( MathF.Asin( Math.Clamp( look.z, -1f, 1f ) ), -pitchDown * (MathF.PI / 180f) );
		return MathF.Max( AirSpeed() * MathF.Sin( up ), -fall );
	}

	// The forward key holds m_flTargetAirSpeedFast; with it released the flight falls back to the base speed. The
	// entry binds its flying-context button hint to IN_FORWARD, which is the only speed-up the flight states.
	private float AirSpeed() => Hero.LastMoveInput.x > 0.01f ? fast : speed;

	// The keys name a direction and the flight turns toward it no faster than m_flTrackAmount (150 a second): a
	// 150-unit radius at the base speed, 331 units at the fast one.
	private Vector3 Heading( Vector3 flat, Vector3 wish, float dt )
	{
		if ( wish.Length <= 0.01f ) return flat.Length > 0.01f ? flat.Normal : Vector3.Zero;
		if ( flat.Length <= 0.01f ) return wish;

		var from = flat.Normal;
		var turn = MathF.Min( track * dt, Vector3.GetAngle( from, wish ) );
		if ( turn <= 0f ) return from;

		var axis = Vector3.Cross( from, wish );
		axis = axis.Length > 0.001f ? axis.Normal : Vector3.Up;
		return (Rotation.FromAxis( axis, turn ) * from).Normal;
	}

	// Whether the flight's own step runs into a wall, the geometry m_flMoveCollideSpeed governs.
	private bool Blocked( Vector3 step )
	{
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ), new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.8f ) );
		var trace = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + step )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		return trace.Hit && !trace.StartedSolid && trace.GameObject.IsValid() && MathF.Abs( trace.Normal.z ) <= 0.7f;
	}

	// The move keys in the flight's frame: forward at the camera's yaw, the strafe axis at m_flAirSideSpeedPercent.
	private Vector3 WishDirection()
	{
		var move = Hero.LastMoveInput;
		var yaw = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var wish = yaw.Forward * move.x + yaw.Left * (move.y * side);
		return wish.Length > 0.01f ? wish.Normal * MathF.Min( 1f, wish.Length ) : Vector3.Zero;
	}

	// How far the hero is above the floor below it; false when the trace finds no floor, which leaves the band unclamped.
	private bool OverFloor( out float over )
	{
		over = 0f;
		var from = Hero.WorldPosition + Vector3.Up * 4f;
		var trace = Hero.Scene.Trace.Ray( from, from + Vector3.Down * (maxFly + 4f * DeadlockHeroData.UnitsPerMeter) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		if ( !trace.Hit ) return false;
		over = from.z - trace.EndPosition.z;
		return true;
	}

	// The release: the bomb leaves the hands toward the aim at m_flBombReleaseSpeed and bursts where it arrives.
	private void Throw( Vector3 at )
	{
		if ( step is Step.None or Step.Throw ) return;

		var range = Property( "AbilityCastRange", 22f * DeadlockHeroData.UnitsPerMeter );
		var across = (at - Hero.WorldPosition).WithZ( 0f );
		drop = across.Length > range && across.Length > 1f ? Hero.WorldPosition + across.Normal * range : at;

		step = Step.Throw;
		stepTime = 0f;
		DeadlockHero.StopEffect( ref hold );
		DeadlockHero.StopEffect( ref flight );
		StopLoops();

		var held = HoldPoint();
		var along = (drop - held).WithZ( 0f );
		// m_flBombDropReleaseOffset is 0 in the shipped entry, so the bomb leaves from the hands.
		var from = bombOffset != 0f && along.Length > 1f ? held + along.Normal * bombOffset : held;

		throwFor = MathF.Max( .05f, (drop - from).Length / bombSpeed );
		PlaySound( Slot.Data?.GetStringProperty( "m_strBombLaunchSound" ), Hero.GameObject, held );
		PlaySound( Slot.Data?.GetSubCollection( "m_FlyingModifier" )?.GetStringProperty( "m_sExpiredSound" ) );

		// The ally is let go here and launched m_flAllyDelayedBoostTime later, so the cast outlives its own throw until
		// the launch has gone off.
		if ( ally.IsValid() )
		{
			payload = ally;
			crouchedOnExit = ally.GetComponentInParent<DeadlockHero>() is { IsCrouching: true };
			launchIn = boostTime;
			LetGo();
		}
	}

	// The ally's launch: the takeoff's boost a crouched ally gives up m_flCrouchLaunchReduction of, on top of the travel
	// the grab was carrying it at (m_bZeroVelocityOnEnd off), with the exploding-ally modifier's own sound and effect.
	private void LaunchAlly()
	{
		launchIn = 0f;
		var body = payload;
		payload = null;
		if ( !body.IsValid() || !body.Active ) return;

		var along = Hero.Controller.IsValid() ? Hero.Controller.Velocity.WithZ( 0f ) : Vector3.Zero;
		var up = boost * (crouchedOnExit ? MathF.Max( 0f, 1f - crouchReduction ) : 1f);
		Toss( body, along.WithZ( up ) );

		var exploding = Slot.Data?.GetSubCollection( "m_ExplodingAllyModifier" );
		PlaySound( exploding?.GetStringProperty( "m_sStartSound" ), body, body.WorldPosition );
		Play( exploding?.GetStringProperty( "m_strParticleEffect" ), body.WorldPosition, body.WorldRotation, false );
	}

	private void Burst()
	{
		if ( burst ) return;
		burst = true;
		Play( Slot.Data?.GetStringProperty( "m_InitialExplodeParticle" ), drop, Rotation.Identity, false );
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), drop, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), drop );
		DamageArea( drop, Property( "OnLandDamageRadius", 20f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "ExplodeDamage", Property( "ExplodeDamage" ) ) );
	}

	// The bomb's place in the hands, in the caster's own yaw frame (m_flHoldBombOffsetX/Y/Z, 60/30/-20).
	private Vector3 HoldPoint()
	{
		var yaw = Rotation.FromYaw( Hero.EyeAngles.yaw );
		return Hero.WorldPosition
			+ yaw.Forward * Field( "m_flHoldBombOffsetX", 60f )
			+ yaw.Left * Field( "m_flHoldBombOffsetY", 30f )
			+ Vector3.Up * Field( "m_flHoldBombOffsetZ", -20f );
	}

	// One of the entry's own top-level fields; the flight's tuning sits there rather than in the ability property table
	// the rest of the cast reads through Property.
	private float Field( string name, float fallback = 0f )
		=> Slot.Data is null ? fallback : Slot.Data.GetFloatProperty( name, fallback );
}

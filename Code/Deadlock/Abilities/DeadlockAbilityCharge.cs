using System;

namespace Deadlock;

/// <summary>
/// Abrams' Charge (citadel_ability_bull_charge): a run at the game's charge speed, growing from its initial speed
/// over the charge and steered toward where the hero looks, that damages the first enemy in its path, stuns it for
/// the game's StunDuration (0.3) and slams into walls. The game also drags its victim along; nothing here can carry
/// an NPC yet, so they take the charge's damage and stun only.
/// </summary>
public sealed class DeadlockAbilityCharge : DeadlockAbility
{
	public override bool ClaimsMovement => true;

	private Vector3 direction;
	private float time;
	private bool damaged;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityCharge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Slot.Damage <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		time = 0f;
		damaged = false;
		trail = Play( ChargingParticle, Hero.WorldPosition, Rotation.LookAt( direction ), true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		var duration = Slot.Duration;
		var controller = Hero.Controller;
		time += dt;

		// The charge steers toward where the hero looks, no harder than the game's turn rate allows.
		var wish = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var from = DeadlockHero.YawOf( direction );
		var turn = Math.Clamp( MathX.DeltaDegrees( from, DeadlockHero.YawOf( wish ) ), -TurnRateMax, TurnRateMax );
		direction = Rotation.FromYaw( from + turn ).Forward;

		var speed = MathX.Lerp( InitialSpeed, MaxSpeed, duration > 0f ? Math.Min( time / duration, 1f ) : 1f );
		var velocity = direction * speed;

		// A ground charge follows the ground; through the air it falls.
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		// The run has a length of its own: a body it cannot carry must not keep the cast alive past it.
		if ( time >= duration )
		{
			Finish();
			return;
		}

		if ( Strike( speed, dt ) )
			return;

		if ( WallAhead( speed, dt ) )
			return;
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	/// <summary>
	/// Damages the first enemy the charge runs into: true says the step is spent on it and the charge carries on. The
	/// charge's hull is the game's 2.2m radius, wider than the body the controller moves, so whatever it runs into is
	/// already inside that hull by the time the controller stops - the contact is read as an overlap rather than a
	/// sweep that would have to start clear of it. The cast bills one enemy: spending the step on a body already struck
	/// would leave the charge with no wall to find and no clock to reach.
	/// </summary>
	private bool Strike( float speed, float dt )
	{
		if ( damaged ) return false;

		var reach = ChargeRadius + Hero.Radius + speed * dt;
		var chest = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.5f);

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( chest, reach ) ) )
		{
			// IsDescendant asks whether its argument sits below the receiver. The caster's hull is a child of the
			// hero, so with the hero as the argument the charge's first victim is the hero.
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			// Its own side is passed through. A body the map cannot place - the hideout's bare practice
			// target reads no team - stays a victim.
			var side = DeadlockLaneRoutes.TeamFor( target );
			if ( side is 2 or 3 && side == Hero.SpawnTeam ) continue;

			// The sphere is the contact test and it measures to the victim's surfaces, so a body the charge has run
			// into is in it whatever its size. Its origin is no such measure: an objective's sits at the middle of a
			// hull tens of metres wide, and reading the range off that turned away everything large enough to hit.
			var to = (target.WorldPosition - Hero.WorldPosition).WithZ( 0f );
			if ( to.Dot( direction ) < -Hero.Radius ) continue;

			// In the game the charge drags its victim the rest of the way. Nothing here can carry an NPC,
			// so the hero pushes through, the first enemy having taken the hit and the charge's stun.
			damaged = true;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = Scaled( "Damage", Slot.Damage ) };
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( target, StunAtRank() );
			return true;
		}

		return false;
	}

	/// <summary>
	/// Ends the charge at the first wall it reaches, well before its duration. The sweep is the body the controller
	/// moves, lifted clear of the floor: the charge's own damage hull would start solid against every surface it came
	/// within two metres of, which stopped it seeing anything at all.
	/// </summary>
	private bool WallAhead( float speed, float dt )
	{
		var hull = Hero.Controller.BoundingBox;
		var from = Hero.WorldPosition + Vector3.Up * 2f;
		var trace = Hero.Scene.Trace.Box( hull, from, from + direction * (speed * dt + Hero.Radius + 8f) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		if ( !trace.Hit || trace.StartedSolid || !trace.GameObject.IsValid() )
			return false;

		// The body taking the charge is not a wall, and a slope the controller will step up isn't one either.
		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is not null )
			return false;
		if ( MathF.Abs( trace.Normal.z ) > 0.7f )
			return false;

		var facing = Rotation.LookAt( -trace.Normal );
		Play( Slot.ImpactParticle, trace.HitPosition, facing, false, new Transform( trace.HitPosition, Rotation.LookAt( trace.Normal ) ) );
		Finish();
		return true;
	}

	private float ChargeRadius => MathF.Max( Property( "ChargeRadius", 2.2f * DeadlockHeroData.UnitsPerMeter ), 4f );

	private float InitialSpeed => Property( "SpeedInitial", 18.75f * DeadlockHeroData.UnitsPerMeter );
	private float MaxSpeed => Property( "ChargeSpeedMax", 30f * DeadlockHeroData.UnitsPerMeter );
	private float TurnRateMax => Property( "TurnRateMax", 140f );

	// The charging trail lives on the charge's own modifier in the game's VData.
	private string ChargingParticle => Slot.Data?.GetSubCollection( "m_ModifierBullCharging" )?.GetStringProperty( "m_ChargeParticle" );
}

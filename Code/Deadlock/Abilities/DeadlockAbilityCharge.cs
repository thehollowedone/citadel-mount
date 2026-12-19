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

		if ( ChargeAhead( speed, dt ) )
			return;

		if ( time >= duration )
			Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	/// <summary>
	/// Damages the first enemy the charge runs into, and slams into the first wall: false keeps charging.
	/// </summary>
	private bool ChargeAhead( float speed, float dt )
	{
		var hull = ChargeHull();
		var trace = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + direction * (speed * dt + 8f) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		if ( !trace.Hit || trace.StartedSolid || !trace.GameObject.IsValid() )
			return false;

		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			// In the game the charge drags its victim the rest of the way. Nothing here can carry an NPC,
			// so the hero pushes through, the first enemy having taken the hit and the charge's stun.
			if ( !damaged )
			{
				damaged = true;
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = trace.EndPosition, Damage = Scaled( "Damage", Slot.Damage ) };
				DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
				victim.OnDamage( hit );
				DeadlockStatus.Apply( trace.GameObject, DeadlockStatusSpec.Stun( Slot.Data, Hero.GameObject ) );
			}
			return true;
		}

		// A slope the controller will step up isn't a wall to slam into.
		if ( MathF.Abs( trace.Normal.z ) > 0.7f )
			return true;

		var facing = Rotation.LookAt( -trace.Normal );
		Play( Slot.ImpactParticle, trace.HitPosition, facing, false, new Transform( trace.HitPosition, Rotation.LookAt( trace.Normal ) ) );
		Finish();
		return true;
	}

	private BBox ChargeHull()
	{
		var radius = MathF.Max( Property( "ChargeRadius", 2.2f * DeadlockHeroData.UnitsPerMeter ), 4f );
		return new BBox( new Vector3( -radius, -radius, 0f ), new Vector3( radius, radius, Hero.StandingHeight * 0.8f ) );
	}

	private float InitialSpeed => Property( "SpeedInitial", 18.75f * DeadlockHeroData.UnitsPerMeter );
	private float MaxSpeed => Property( "ChargeSpeedMax", 30f * DeadlockHeroData.UnitsPerMeter );
	private float TurnRateMax => Property( "TurnRateMax", 140f );

	// The charging trail lives on the charge's own modifier in the game's VData.
	private string ChargingParticle => Slot.Data?.GetSubCollection( "m_ModifierBullCharging" )?.GetStringProperty( "m_ChargeParticle" );
}

using System;

namespace Deadlock;

/// <summary>
/// Dynamo's Void Sphere (citadel_ability_void_sphere): the hero rolls on inside the sphere for AbilityDuration (1.4)
/// over the AbilityCastRange (10m) it was cast at, trailing the game's own travel effect, and draws the nearest ally
/// within AllyDistance (13m) along behind it. The game makes the sphere invulnerable and unstoppable while it rolls
/// and puts a stamina back when it starts; the package's statuses have no invulnerability and the hero's stamina is
/// its own to change, so the roll and the ally it carries are the cast.
/// </summary>
public sealed class DeadlockAbilityVoidSphere : DeadlockAbility
{
	private readonly DeadlockBodyCarry carry = new();
	private Vector3 direction;
	private float left;
	private float time;
	private DeadlockParticleEffect roll;
	private GameObject ally;

	public DeadlockAbilityVoidSphere( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => left > 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter );
		if ( range <= 0f || Slot.Duration <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = range;
		time = 0f;
		ally = NearestAlly( Property( "AllyDistance", 13f * DeadlockHeroData.UnitsPerMeter ) );

		roll = Play( Slot.Data?.GetStringProperty( "m_strCastEffect" ) ?? Slot.CastParticle, Hero.WorldPosition,
			Rotation.LookAt( direction ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( left <= 0f ) return;

		var controller = Hero.Controller;
		var speed = Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter ) / Slot.Duration;
		var step = MathF.Min( speed * dt, left );
		left -= step;

		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		// The ally the sphere took along rides at its back.
		if ( ally.IsValid() )
			carry.Pull( ally, Hero.WorldPosition - direction * (Hero.Radius + 24f), speed * 1.6f );
		carry.Step( dt, 0f );

		if ( left <= 0f )
			Finish();
	}

	public override void Tick( float dt )
	{
		time += dt;
		if ( time >= Slot.Duration || Hero.KnockedOut )
			Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref roll );
		carry.Clear();
		ally = null;
	}

	private GameObject NearestAlly( float reach )
	{
		GameObject best = null;
		var nearest = reach;

		foreach ( var other in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !other.IsValid() || other == Hero || other.KnockedOut ) continue;
			if ( IsEnemy( other.GameObject ) ) continue;
			var distance = other.WorldPosition.Distance( Hero.WorldPosition );
			if ( distance > nearest ) continue;
			nearest = distance;
			best = other.GameObject;
		}

		return best;
	}
}

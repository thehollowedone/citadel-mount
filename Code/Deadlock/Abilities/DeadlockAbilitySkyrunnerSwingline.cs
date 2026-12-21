using System;

namespace Deadlock;

/// <summary>
/// Skyrunner's Lifethread (ability_skyrunner_swingline): the line takes the first surface the aim reaches inside
/// SwingLineBulletDistance (40m) and the hero swings from it at that length, carrying the run it had and falling under
/// its own gravity, until the key is pressed again. Each frame the part of the travel pulling away from the anchor is
/// taken off the rope and the swing is capped at MaxMoveSpeed (25m/s), which is what keeps the arc a swing rather than a
/// fall. The entry's two charges come from its own AbilityCharges. The line is drawn from the weapon infos' tracer; the
/// game's steering through the movement keys belongs to an air-control path this package does not carry into a cast.
/// </summary>
public sealed class DeadlockAbilitySkyrunnerSwingline : DeadlockAbility
{
	private Vector3 anchor;
	private float rope;
	private bool swinging;
	private bool lifted;
	private DeadlockParticleEffect line;

	public DeadlockAbilitySkyrunnerSwingline( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => swinging;

	internal override bool TakesRepeat => swinging;

	private float Reach => Property( "SwingLineBulletDistance", 40f * DeadlockHeroData.UnitsPerMeter );

	private float MaxSpeed => MathF.Max( Property( "MaxMoveSpeed", 25f * DeadlockHeroData.UnitsPerMeter ), 100f );

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Reach <= 0f ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var to = from + (aim.EndPosition - from).Normal * Reach;
		var trace = Hero.Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( !trace.Hit ) return Hero.NoteCastRefusal( "swingline-miss" );

		anchor = trace.EndPosition;
		rope = MathF.Max( (Hero.WorldPosition - anchor).Length, 64f );
		swinging = true;
		lifted = false;
		line = Play( WeaponInfo?.GetStringProperty( "m_szBulletTravelTracerParticle" ),
			anchor, Rotation.LookAt( (anchor - from).Normal ), false );
		PlaySound( Slot.CastSound, anchor );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( !swinging ) return;
		var controller = Hero.Controller;
		if ( DeadlockStatus.IsStunned( Hero.GameObject ) || DeadlockStatus.IsHeld( Hero.GameObject ) || !controller.IsValid() )
		{
			Finish();
			return;
		}

		var velocity = controller.Velocity;
		if ( !lifted && controller.IsOnGround )
		{
			// The first frame is a jump off the ground rather than a drag along it.
			lifted = true;
			velocity = velocity.WithZ( MathF.Max( velocity.z, 200f ) );
		}
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * dt );

		var toAnchor = anchor - Hero.WorldPosition;
		var distance = toAnchor.Length;
		if ( distance > rope && distance > 1f )
		{
			// The rope's length holds: what is left of the travel is the part across it.
			var aside = toAnchor / distance;
			var outward = Vector3.Dot( velocity, aside );
			if ( outward < 0f ) velocity -= aside * outward;
		}

		var speed = velocity.Length;
		if ( speed > MaxSpeed ) velocity *= MaxSpeed / speed;

		controller.Velocity = velocity;
		controller.Move();

		if ( controller.IsOnGround && lifted && velocity.WithZ( 0f ).Length < 200f ) Finish();
	}

	internal override bool Repeat( SceneTraceResult aim )
	{
		if ( !swinging ) return false;
		Finish();
		return true;
	}

	public override void End()
	{
		swinging = false;
		DeadlockHero.StopEffect( ref line );
	}
}

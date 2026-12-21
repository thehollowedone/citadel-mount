using System;

namespace Deadlock;

/// <summary>
/// Vindicta's Flight (citadel_ability_hornet_leap): the hero leaves the ground at the game's JumpVelocity (1000)
/// and flies for AbilityDuration (13) - no gravity pulling (GravityScale 0), never sinking faster than MinVelocityZ
/// (-20) and never climbing past MaxFlyHeight (1720) over the takeoff - drifting along the look at the hero's own
/// run speed and dropping out of the flight the moment it touches the ground. The game's flight steers on the
/// movement keys while it holds (AirSideMoveSpeedPercentage -35) and cancels on its own button; this one follows
/// the look only, and its own particles ride it.
/// </summary>
public sealed class DeadlockAbilityHornetLeap : DeadlockAbility
{
	public override bool ClaimsMovement => flying;

	private bool flying;
	private bool leftGround;
	private float left;
	private float takeoff;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityHornetLeap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "JumpVelocity" ) <= 0f || Slot.Duration <= 0f ) return false;

		flying = true;
		leftGround = false;
		left = Slot.Duration;
		takeoff = Hero.WorldPosition.z;
		Hero.Launch( Vector3.Zero, Property( "JumpVelocity", 1000f ) );
		Play( Slot.CastParticle, Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		trail = Play( TrailParticle, Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( !flying ) return;

		var controller = Hero.Controller;
		left -= dt;
		leftGround |= !controller.IsOnGround;

		var velocity = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward * (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed);

		// The ceiling stops the climb; from there the flight holds its height or sinks at the game's own rate.
		var vz = controller.Velocity.z;
		if ( Hero.WorldPosition.z - takeoff >= Property( "MaxFlyHeight", 1720f ) )
			vz = MathF.Min( vz, 0f );
		vz = MathF.Max( vz - Hero.EffectiveGravity * Property( "GravityScale", 0f ) * dt, Property( "MinVelocityZ", -20f ) );

		controller.Velocity = velocity.WithZ( vz );
		controller.Move();

		if ( left <= 0f || (leftGround && controller.IsOnGround) )
		{
			flying = false;
			Finish();
		}
	}

	public override void End()
	{
		flying = false;
		DeadlockHero.StopEffect( ref trail );
	}

	private string TrailParticle => Slot.Data?.GetStringProperty( "m_TrailParticle" );
}

using System;

namespace Deadlock;

/// <summary>
/// Orion's Power Jump (ability_power_jump): a leap along the hero's look at JumpSpeed (27.5 m/s), no steeper than
/// JumpPitch (-60, i.e. 60 degrees up), wearing the game's own jump particle and ending the game's flight sound
/// once AbilityDuration (4) is up. The flight's air-control bonus (AirMoveIncreasePercent 25), its weapon damage
/// (WeaponDamageBonus 3) and its bullet split (BulletSplitShot 5) ride a modifier the hero's stat bridge doesn't
/// carry, so the leap is the speed change alone.
/// </summary>
public sealed class DeadlockAbilityPowerJump : DeadlockAbility
{
	private float time;
	private DeadlockParticleEffect flight;

	public DeadlockAbilityPowerJump( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var speed = Property( "JumpSpeed", 27.5f * DeadlockHeroData.UnitsPerMeter );
		if ( speed <= 0f || !Hero.Controller.IsOnGround ) return false;

		// The leap carries the look's heading; its elevation is the look's, held to the game's own steepest.
		var look = Rotation.From( Hero.EyeAngles ).Forward;
		var flat = look.WithZ( 0f );
		var heading = flat.Length > 0.001f ? flat.Normal : Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var elevation = flat.Length > 0.001f ? MathF.Atan2( look.z, flat.Length ) * (180f / MathF.PI) : 0f;
		elevation = Math.Clamp( elevation, -89f, -Property( "JumpPitch", -60f ) );
		var arc = elevation * (MathF.PI / 180f);

		Hero.Launch( heading * (speed * MathF.Cos( arc )), speed * MathF.Sin( arc ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		flight = Play( Slot.Data?.GetStringProperty( "m_JumpParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		Hero.Trigger( Slot.CastAction );
		time = 0f;
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		if ( time < Property( "AbilityDuration", 4f ) && !Hero.Controller.IsOnGround )
			return;

		PlaySound( Slot.Data?.GetSubCollection( "m_InAirModifier" )?.GetStringProperty( "m_sExpiredSound" ) );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref flight );
}

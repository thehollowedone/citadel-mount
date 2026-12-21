using System;

namespace Deadlock;

/// <summary>
/// The Magician's Hex (ability_magician_animalhexarea): hexes a circle of Radius (6m) at the aimed ground - within
/// AbilityCastRange (24m) - after its DetonationDelay (0.9), leaving everything inside the hex area modifier for
/// HexDuration (2s): DamageAmpPercentage (15, spirit-scaled) more damage taken and its move held to
/// HexMoveSpeedLimit (6m). The damage-taken amp is the game's own; the move limit lands as the equivalent slow
/// measured off the game's limit against the target's own run speed. The game's animal forms are not modelled. The
/// cast shoves the caster back by SelfBumpImpulse (500): the data names the impulse and no direction, so the mount
/// reads it as the recoil of a cast thrown ahead, the way the Priest's SelfPushForce shoves its caster.
/// </summary>
public sealed class DeadlockAbilityAnimalHex : DeadlockAbility
{
	private Vector3 at;
	private float pending;
	private bool armed;

	public DeadlockAbilityAnimalHex( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "DamageAmpPercentage" ) <= 0f ) return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 24f * DeadlockHeroData.UnitsPerMeter );
		at = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;

		pending = Property( "DetonationDelay", 0.9f );
		armed = true;
		Play( Slot.Data?.GetStringProperty( "m_TargetWarningParticle" ), at, Rotation.Identity, false );
		Hero.Trigger( Slot.CastAction );

		var bump = Property( "SelfBumpImpulse" );
		if ( bump > 0f )
			Toss( Hero.GameObject, Rotation.FromYaw( Hero.EyeAngles.yaw ).Backward * bump );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !armed ) return;

		pending -= dt;
		if ( pending > 0f ) return;

		armed = false;
		Detonate();
		Finish();
	}

	public override void End() => armed = false;

	private void Detonate()
	{
		Play( Slot.Data?.GetStringProperty( "m_ProjectileExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );
		StatusArea( at, Property( "Radius" ), Hex );
	}

	private DeadlockStatusSpec Hex => new()
	{
		Attacker = Hero.GameObject,
		Name = HexModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "HexDuration", 2f ),
		DamageTakenPercent = Scaled( "DamageAmpPercentage", Property( "DamageAmpPercentage", 15f ) ),
		SlowPercent = SlowToMoveLimit,
		Particle = HexModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	// The game holds the hexed body to HexMoveSpeedLimit of its own run; the status host carries slows in percent.
	private float SlowToMoveLimit
	{
		get
		{
			var limit = Property( "HexMoveSpeedLimit" );
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			return limit <= 0f || run <= 0f ? 0f : Math.Clamp( 100f - limit / run * 100f, 0f, 100f );
		}
	}

	private KVObject HexModifier => Slot.Data?.GetSubCollection( "m_HexAreaModifier" );
}

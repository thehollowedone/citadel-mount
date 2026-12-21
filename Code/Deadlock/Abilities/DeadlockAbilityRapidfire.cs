using System;

namespace Deadlock;

/// <summary>
/// Wraith's Rapid Fire (citadel_ability_wraith_rapidfire): for AbilityDuration (5) the hero's weapon rates at
/// BonusFireRate (20, upgraded to 30) more, each bullet carries MagicDamagePerBullet (2, spirit-scaled at 0.045) of
/// spirit damage on top, and the AllyLifestealPercent/BulletLifestealPercent upgrades lifesteal off what the shots land.
/// The upgraded UnlimitedAmmo fills the clip for the duration. The buff rides the hero's own weapon numbers (its gear
/// surface) rather than a system of its own: AddWeaponBuff adds to the fire rate, the per-bullet damage and the
/// lifesteal the shooting path already applies.
/// </summary>
public sealed class DeadlockAbilityRapidfire : DeadlockAbility
{
	public DeadlockAbilityRapidfire( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var duration = Property( "AbilityDuration", 5f );
		if ( duration <= 0f ) return false;

		Hero.AddWeaponBuff( Slot.Data?.GetSubCollection( "m_RapidFireModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			duration,
			Property( "BonusFireRate", 20f ),
			0f,
			Property( "BulletLifestealPercent" ),
			Property( "UnlimitedAmmo" ) > 0f,
			Scaled( "MagicDamagePerBullet", Property( "MagicDamagePerBullet" ) ) );

		Hero.Trigger( Slot.CastAction );
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Hero.WorldRotation, true );
		Finish();
		return true;
	}
}

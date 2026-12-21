using System;

namespace Deadlock;

/// <summary>
/// The Boss's Protection Racket (yakuza_protection_racket): a shield put on the friendly hero under the reticle
/// inside AbilityCastRange (30m) and the game's 35 degree cone, or on the caster when nothing is there (the entry's
/// ALLOW_SELF_CAST). The ward takes BulletShieldHealth (180, upgraded to 540) before the hero's health and holds for
/// AbilityDuration (12). The shield's pool is the mount's barrier, which absorbs this package's every damage type,
/// so a bullet-only ward reads as a full one here; the
/// first tier's WeaponRecoilReduction and MoveWhileShootingSpeedPenaltyReductionPercent, and
/// BonusCritDamagePercent (20), ride aiming and crit numbers no status here carries.
/// </summary>
public sealed class DeadlockAbilityProtectionRacket : DeadlockAbility
{
	private const float TargetingConeAngle = 35f;

	public DeadlockAbilityProtectionRacket( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		var duration = Property( "AbilityDuration", 12f );
		var shield = Property( "BulletShieldHealth", 180f );
		if ( range <= 0f || duration <= 0f || shield <= 0f ) return false;

		var ally = AllyTarget( aim, range, TargetingConeAngle );
		if ( ally is null )
		{
			if ( Slot.Data?.GetStringProperty( "m_AbilityBehaviorsBits" )?.Contains( "ALLOW_SELF_CAST" ) != true ) return false;
			ally = Hero.GameObject;
		}

		DeadlockStatus.Apply( ally, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = duration,
			Barrier = Scaled( "BulletShieldHealth", shield ),
		} );

		Play( Slot.Data?.GetStringProperty( "m_CastOtherParticle" ), ally.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), ally.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}

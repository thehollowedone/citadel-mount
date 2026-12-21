using System;

namespace Deadlock;

/// <summary>
/// Drifter's Blood Blast (drifter_blood_blast): a claw across the game's cone (TargetingConeAngle 50) out to
/// AbilityCastRange (16m) adding BonusDamage (40, spirit-scaled) to the swing. The swing's own hit is the hero's
/// light melee (Damage, scaled off ELightMeleeDamage) and the second sweep behind the caster (ExtraSweepConeAngle 60
/// over ExtraSweepRange 3m) is left out; this carries the cone's own bonus damage.
/// </summary>
public sealed class DeadlockAbilityBloodBlast : DeadlockAbility
{
	public DeadlockAbilityBloodBlast( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "BonusDamage", Property( "BonusDamage" ) );
		var angle = Property( "TargetingConeAngle", 50f );
		if ( damage <= 0f || angle <= 0f ) return false;

		var facing = Hero.EyeAngles.yaw;
		Play( Slot.Data?.GetStringProperty( "m_AreaParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );

		// Each unit the claw opens wears the entry's own target art (m_TargetDamageParticle, drifter_claw_impact).
		DamageCone( facing, angle, Property( "AbilityCastRange", 16f * DeadlockHeroData.UnitsPerMeter ), damage,
			victimParticle: Slot.Data?.GetStringProperty( "m_TargetDamageParticle" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmSound" ) );
		Finish();
		return true;
	}
}

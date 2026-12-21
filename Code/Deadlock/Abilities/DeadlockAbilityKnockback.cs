using System;

namespace Deadlock;

/// <summary>
/// The Priest's Knockback (ability_priest_knockback): a cone (TargetingConeAngle 60) out to AbilityCastRange
/// (10m) that hits for Damage (60) plus BonusDamage (30) and stuns what it catches for StunDuration (0.6). The
/// game throws its victims KnockbackSpeed (1200) away and shoves the caster back SelfPushForce (500); nothing here
/// carries another body, so the hit is damage and the stun. Both damages scale off the attacker's weapon damage in
/// the game (scale_function_ability_weapon_damage), which this package doesn't total, so they land at the VData's
/// own numbers.
/// </summary>
public sealed class DeadlockAbilityKnockback : DeadlockAbility
{
	public DeadlockAbilityKnockback( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "TargetingConeAngle" ) <= 0f ) return false;

		var facing = Hero.EyeAngles.yaw;
		var damage = Property( "Damage" ) + Property( "BonusDamage" );
		var stun = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "StunDuration", 0.6f ),
			Stunned = true,
		};

		Play( Slot.CastParticle, Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		Play( Slot.ImpactParticle, Hero.WorldPosition, Rotation.FromYaw( facing ), false );
		DamageCone( facing, Property( "TargetingConeAngle", 60f ),
			Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter ), damage, stun );
		Finish();
		return true;
	}
}

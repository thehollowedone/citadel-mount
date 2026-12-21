using System;

namespace Deadlock;

/// <summary>
/// Wrecker's Bio Blast (ability_scrap_blast): a spray thrown inside the entry's m_flTargetingConeAngle (45) out to
/// AbilityCastRange (15m) that hits for ScrapDamage (75, spirit-scaled at 0.731) and leaves the blast's own debuff
/// (m_DebuffModifier) for EnemyMoveSlowDuration (5): an EnemyMoveSlow (8) percent slow. The debuff is the game's
/// MODIFIER_ATTRIBUTE_MULTIPLE, which stacks the slow on repeat hits; this mount's statuses refresh instead, so a
/// second hit at a victim re-applies the one slow. The entry's BlastRadius (10m) is not read: its own tooltip block
/// shows the damage, the slow and its duration and no radius, and the cone it does declare already reaches past a
/// 10m burst.
/// </summary>
public sealed class DeadlockAbilityScrapBlast : DeadlockAbility
{
	public DeadlockAbilityScrapBlast( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 15f * DeadlockHeroData.UnitsPerMeter );
		if ( Property( "ScrapDamage" ) <= 0f || range <= 0f ) return false;

		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		Play( Slot.Data?.GetStringProperty( "m_ChannelStartParticle" ), Hero.WorldPosition, facing, false );
		Play( Slot.Data?.GetStringProperty( "m_SprayParticle" ), Hero.WorldPosition, facing, false );
		Hero.Trigger( Slot.CastAction );

		DamageCone( Hero.EyeAngles.yaw, Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 45f ) ?? 45f, range,
			Scaled( "ScrapDamage", Property( "ScrapDamage" ) ), Debuff() );
		Finish();
		return true;
	}

	private DeadlockStatusSpec Debuff()
	{
		var modifier = Slot.Data?.GetSubCollection( "m_DebuffModifier" );
		return new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "EnemyMoveSlowDuration", 5f ),
			SlowPercent = Property( "EnemyMoveSlow" ),
			Particle = modifier?.GetStringProperty( "m_DebuffParticle" ),
		};
	}
}

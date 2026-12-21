using System;

namespace Deadlock;

/// <summary>
/// Frank's Jumpstart (ability_frank_selfzap): the hero pays CurrentHealthPercentDamage (15) of its health for a
/// jumpstart that heals back TotalHealthRegen (100, spirit-scaled) over the ability's AbilityDuration (4.5) and
/// adds BonusMoveSpeed (3m) to its run for as long as the buff lasts, wearing the buff's own particle and holding
/// its ambient loop. The game removes debuffs and resists slows with it (RemoveDebuffs, SlowResistance 0 in this
/// data), which this project's statuses don't reach.
/// </summary>
public sealed class DeadlockAbilitySelfZap : DeadlockAbility
{
	private float left;

	public DeadlockAbilitySelfZap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override float MoveSpeedBonus => left > 0f ? Property( "BonusMoveSpeed" ) : 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		var regen = Scaled( "TotalHealthRegen", Property( "TotalHealthRegen" ) );
		if ( regen <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		var cost = Hero.Health * Property( "CurrentHealthPercentDamage", 15f ) * 0.01f;
		if ( cost > 0f )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = Hero.WorldPosition, Damage = cost } );

		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = left,
			HealPerSecond = regen / left,
			TickInterval = 0.25f,
			Particle = BuffModifier?.GetStringProperty( "m_strParticleEffect" ),
		} );
		Loop( BuffModifier?.GetStringProperty( "m_sAmbientLoopingSound" ), Hero.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
			Finish();
	}

	public override void End() => left = 0f;

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BuffModifier" );
}

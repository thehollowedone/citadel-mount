using System;

namespace Deadlock;

/// <summary>
/// The Unicorn's Prismatic Guard (ability_unicorn_prismaticguard): the caster raises the guard for BuffDuration (4)
/// and it bursts where the caster stands for ExplodeRadius (14m). The guard is the buff modifier's CombatBarrier (100,
/// spirit-scaled at 0.8) ahead of the caster's health, and the burst takes BarrierDamagePercentage (50) of what the
/// guard still holds when it lapses.
/// </summary>
public sealed class DeadlockAbilityPrismaticGuard : DeadlockAbility
{
	private float left;
	private DeadlockParticleEffect guard;

	public DeadlockAbilityPrismaticGuard( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "CombatBarrier" ) <= 0f || Property( "ExplodeRadius" ) <= 0f ) return false;

		left = Property( "BuffDuration", 4f );
		guard = Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = left,
			Barrier = Scaled( "CombatBarrier", Property( "CombatBarrier" ) ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left > 0f ) return;

		// The burst is capped at the guard's own worth, so an item's barrier standing alongside it can't raise it.
		var at = Hero.WorldPosition;
		var standing = MathF.Min( Scaled( "CombatBarrier", Property( "CombatBarrier" ) ), Hero.Barrier );
		var burst = standing * Property( "BarrierDamagePercentage", 50f ) * 0.01f;
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "ExplodeRadius", 14f * DeadlockHeroData.UnitsPerMeter ), burst );
		Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref guard );
}

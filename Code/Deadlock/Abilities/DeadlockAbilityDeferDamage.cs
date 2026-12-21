using System;

namespace Deadlock;

/// <summary>
/// Shiv's Bloodletting (citadel_ability_shiv_defer_damage): the hero stops taking a share of what hurts it -
/// DamagePctDeferred (25) for DeferredDamageDuration (6) - wearing the cast's own particle and the game's cast delay
/// sound. At full rage the share is the smaller one the property map names for it (DamagePctDeferredMaxRage, 15).
/// The game banks that share and bills it when the duration runs out, then clears DeferClearPct (30) of it on
/// a kill; the status system carries one duration and one number, so the share is taken off the damage while the
/// window runs and nothing is billed afterwards.
/// </summary>
public sealed class DeadlockAbilityDeferDamage : DeadlockAbility
{
	private float left;
	private DeadlockParticleEffect active;

	public DeadlockAbilityDeferDamage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		// The full-rage share, where the hero's rage is full and the ability names one for that state.
		var deferred = Hero.ResourceFull && Property( "DamagePctDeferredMaxRage" ) > 0f
			? Property( "DamagePctDeferredMaxRage" )
			: Property( "DamagePctDeferred" );
		if ( deferred <= 0f ) return false;

		left = Property( "DeferredDamageDuration", 6f );
		active = Play( Slot.Data?.GetStringProperty( "m_ActiveCastParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = left,
			DamageTakenPercent = -deferred,
			Particle = Slot.Data?.GetSubCollection( "m_AutoCastDelayModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f ) Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref active );
}

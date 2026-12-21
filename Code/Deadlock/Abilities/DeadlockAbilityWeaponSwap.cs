using System;

namespace Deadlock;

/// <summary>
/// An ability that trades the hero's weapon for another one (the priest's Witching Hour crossbow, the nurse's
/// healing needles): the key in m_NewWeaponAbility goes in the hero's hands for AbilityDuration, with its own clip,
/// cycle and falloff from that weapon's VData, and the hero's own comes back when the duration runs out, on a
/// knockout, or on the press that toggles it back once m_flMinTimeBeforeSwappingBack has passed. The slot's cooldown
/// keeps running from the cast either way. The priest's blessed stake damage and its split shots are the ability's
/// own modifiers, not the weapon's, and are not built here; the nurse's charge is the hero's blood pool, a full bar
/// a cast (see <see cref="DeadlockHero.ResourceValue"/>).
/// </summary>
public sealed class DeadlockAbilityWeaponSwap : DeadlockAbility
{
	public DeadlockAbilityWeaponSwap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private string WeaponKey => Slot.Data?.GetStringProperty( "m_NewWeaponAbility" );

	// How long the swap has to have held before the key takes the weapon back (m_flMinTimeBeforeSwappingBack, at
	// the ability's root rather than in its property map).
	private float MinSwapTime => Slot.Data?.GetFloatProperty( "m_flMinTimeBeforeSwappingBack", 0f ) ?? 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		var key = WeaponKey;
		if ( string.IsNullOrWhiteSpace( key ) ) return false;

		// The same press takes the weapon back, no sooner than the game allows.
		if ( Hero.SwappedWeapon == key )
		{
			Hero.EndWeaponSwap( MinSwapTime );
			return false;
		}
		if ( Hero.SwappedWeapon is not null ) return false;

		// The needles heal the ally a pellet finds for HealRegen a hit (spirit-scaled); the crossbow's weapon heals
		// nothing, so a weapon whose VData doesn't aim at its own side carries no heal.
		var heal = Property( "HealRegen" );
		var particle = Slot.Data?.GetStringProperty( "m_HealingNeedleImpactParticle" );

		if ( !Hero.SwapWeapon( key, Property( "AbilityDuration" ), heal > 0f ? Scaled( "HealRegen", heal ) : 0f, particle, Slot.Key ) )
			return false;

		var delay = Slot.Data?.GetStringProperty( "m_strCastDelaySound" );
		PlaySound( string.IsNullOrWhiteSpace( delay ) ? Slot.Data?.GetStringProperty( "m_strSwapToHealingSound" ) : delay);
		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}

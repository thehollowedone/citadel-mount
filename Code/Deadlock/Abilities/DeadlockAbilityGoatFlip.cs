using System;

namespace Deadlock;

/// <summary>
/// The Punkgoat's Rising Ram (ability_punkgoat_goatflip): a charge along the look at ChargeSpeed (1200) for the
/// cast's AbilityDuration (0.3) that gores everything within ChargeRadius (2.54m) for Damage (40, spirit-scaled)
/// and leaves the ground with GoingUpSpeed (430). The game knocks what it hits into the air and holds the hero's
/// air control afterwards; nothing here lifts another body, so the ram's damage is what lands.
/// </summary>
public sealed class DeadlockAbilityGoatFlip : DeadlockAbilityRush
{
	public DeadlockAbilityGoatFlip( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float RushSpeed => Property( "ChargeSpeed", 1200f );

	protected override float RushTime => Property( "AbilityDuration", 0.3f );

	protected override float RushRadius => Property( "ChargeRadius", 2.54f * DeadlockHeroData.UnitsPerMeter );

	protected override float RushDamage => Scaled( "Damage", Slot.Damage );

	protected override float RushLift => Property( "GoingUpSpeed", 430f );

	protected override float RushTurnRate => Property( "CameraTurnRateMax", 188f );

	protected override bool ForwardOnly => true;
}

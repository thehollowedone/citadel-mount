using System;

namespace Deadlock;

/// <summary>
/// The Werewolf's Kickflip (ability_werewolf_kickflip): a kick carried AbilityCastRange (10.6m) along the look over
/// the cast's AbilityChannelTime (0.35) that takes everything within LeapRadius (1.7m) for BonusDamage (25,
/// spirit-scaled) and marks it. The game throws the kicked body EnemyPushForceAway (300) off and the hero
/// SelfPushForceUp (200) after it, and disarms what it lands on for DebuffDuration (0 at base, 5 once upgraded), in
/// the game's own disarm modifier's particle; nothing here carries another body, so the kick's damage, its mark and
/// the disarm are what it leaves.
/// </summary>
public sealed class DeadlockAbilityKickflip : DeadlockAbilityRush
{
	public DeadlockAbilityKickflip( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float RushSpeed => Property( "AbilityCastRange", 10.6f * DeadlockHeroData.UnitsPerMeter ) /
		MathF.Max( Property( "AbilityChannelTime", 0.35f ), 0.05f );

	protected override float RushTime => Property( "AbilityChannelTime", 0.35f );

	protected override float RushRadius => Property( "LeapRadius", 1.7f * DeadlockHeroData.UnitsPerMeter );

	protected override float RushDamage => Scaled( "BonusDamage", Property( "BonusDamage" ) );

	protected override bool ForwardOnly => true;

	protected override DeadlockStatusSpec RushStatus => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Data?.GetSubCollection( "m_MarkModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "MarkDuration", 3f ),
	};

	// The kick takes the victim's weapon away for its own DebuffDuration, a length of its own (the mark lasts
	// MarkDuration), so it rides a second status in the game's disarm modifier's particle.
	protected override DeadlockStatusSpec RushExtraStatus => Property( "DebuffDuration" ) is > 0f and var disarm
		? new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_DisarmModifier" )?.GetStringProperty( "_my_subclass_name", "disarm" ) ?? "disarm",
			Duration = disarm,
			Disarmed = true,
			Particle = Slot.Data?.GetSubCollection( "m_DisarmModifier" )?.GetStringProperty( "m_strParticleEffect" )
		}
		: null;
}

using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Kelvin's Ice Dome (ability_ice_dome): a dome of ice the game drops at the aim (its blocker model and particle,
/// 10 over the cast's 8 reach) that lasts the game's 5 seconds. Inside it, the game's two auras on their half
/// second: allies gain its BonusHealthRegen (90) as a heal over time, enemies its SlowPercent (28), both wearing
/// the game's own aura particles. The game's dome also physically blocks enemy movement through it and drags
/// enemies at its edge out (EnemyDragSpeed); nothing here blocks or drags, the auras are what the status system
/// can carry.
/// </summary>
public sealed class DeadlockAbilityIceDome : DeadlockAbilityZone
{
	public DeadlockAbilityIceDome( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a hero, but the dome is placed on the aimed ground: no body to require.
	internal override bool TargetsUnit => false;

	protected override string ZoneName => "Ice Dome";
	protected override string ZoneModel => Dome?.GetStringProperty( "m_BlockerModel" );
	protected override string ZoneParticle => Dome?.GetStringProperty( "m_DomeParticle" );

	protected override void Aura( List<GameObject> friendly, List<GameObject> enemy )
	{
		// The game's two auras, re-applied for the half second each stands inside: allies its regeneration,
		// enemies its slow, both wearing the aura modifiers' own particles.
		var regen = Scaled( "BonusHealthRegen", Property( "BonusHealthRegen" ) );
		if ( regen > 0f )
			foreach ( var unit in friendly )
				DeadlockStatus.Apply( unit, new DeadlockStatusSpec
				{
					Attacker = Hero.GameObject,
					Name = FriendlyName,
					Duration = ZoneInterval,
					HealPerSecond = regen,
					Particle = Dome?.GetSubCollection( "m_FriendlyAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_strParticleEffect" ),
				} );

		var slow = Property( "SlowPercent" );
		if ( slow > 0f )
			foreach ( var unit in enemy )
				DeadlockStatus.Apply( unit, new DeadlockStatusSpec
				{
					Attacker = Hero.GameObject,
					Name = EnemyName,
					Duration = ZoneInterval,
					SlowPercent = slow,
					Particle = Dome?.GetSubCollection( "m_EnemyAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_strParticleEffect" ),
				} );
	}

	private KVObject Dome => Slot.Data?.GetSubCollection( "m_IceDomeModifier" );

	// The game's own modifier names, so two domes' auras refresh instead of stacking.
	private string FriendlyName => Dome?.GetSubCollection( "m_FriendlyAuraModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;
	private string EnemyName => Dome?.GetSubCollection( "m_EnemyAuraModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;
}

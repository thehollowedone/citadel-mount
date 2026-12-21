using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// McGinnis' Mobile Resupply (citadel_ability_mobile_resupply): the game's own healing canister model dropped in
/// reach of the cast, healing the caster's team within its HealRadius (6m) for ExternalBonusHealthRegen (25,
/// spirit-scaled) a second, re-applied every HealInterval (0.1) for the canister's duration (6.5). The game's
/// canister can be shot down; nothing here gives it a body to hurt.
/// </summary>
public sealed class DeadlockAbilityResupply : DeadlockAbilityZone
{
	public DeadlockAbilityResupply( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ZoneName => "Resupply";

	protected override float ZoneRadius => Property( "HealRadius", 6f * DeadlockHeroData.UnitsPerMeter );

	// The canister's aura re-applies on the game's own heal interval, faster than the half-second auras.
	protected override float ZoneInterval => MathF.Max( Property( "HealInterval", 0.5f ), 0.05f );

	protected override string ZoneModel => Slot.Data?.GetStringProperty( "m_DispenserModel" );

	protected override string ZoneParticle => Slot.Data?.GetStringProperty( "m_SprayParticleFriendly" );

	// The canister's placement wears the friendly half of the game's deploy pair: the enemy one is what the other
	// side sees of a canister it can shoot down.
	protected override string ZoneDeployParticle
		=> Slot.Data?.GetStringProperty( "m_DeployParticleFriendly" ) ?? Slot.Data?.GetStringProperty( "m_DeployParticle" );

	protected override string ZoneDeploySound => Slot.Data?.GetStringProperty( "m_strDeploySound" );

	protected override void Aura( List<GameObject> friendly, List<GameObject> enemy )
	{
		// The canister's one aura: its regeneration, the game's own modifier, re-applied for an interval each time.
		var heal = Scaled( "ExternalBonusHealthRegen", Property( "ExternalBonusHealthRegen" ) );
		if ( heal <= 0f ) return;

		foreach ( var unit in friendly )
			DeadlockStatus.Apply( unit, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Provided?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = ZoneInterval,
				HealPerSecond = heal,
				Particle = Provided?.GetStringProperty( "m_AuraBuffParticle" ),
			} );
	}

	private KVObject AuraModifier => Slot.Data?.GetSubCollection( "m_AuraModifier" );

	private KVObject Provided => AuraModifier?.GetSubCollection( "m_modifierProvidedByAura" );
}

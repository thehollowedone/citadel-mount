using System;

namespace Deadlock;

/// <summary>
/// Cadence's first ability (cadence_ability_anthem): the hero holds a pulse for AbilityDuration (8) that reaches
/// everything friendly inside Radius (12m) - the entry's aura takes heroes, troopers and minions of the caster's own
/// side - and buys it PeakFireRateBonus (100) per cent faster fire, the buff lasting the aura's own half-second
/// refresh plus LingerDuration (0.5) so it outlives a body that steps out. The pulse wears the aura's own particle
/// (m_AnthemAOEModifier's m_AuraParticle) and the buff wears the one its modifier names.
/// <para>
/// The entry's ExtraLargeClip (25), the clip the buff enlarges, has no reader: this package fires a weapon without
/// an ammunition count.
/// </para>
/// </summary>
public sealed class DeadlockAbilityAnthem : DeadlockAbility
{
	private float left;
	private float carry;
	private DeadlockParticleEffect aura;

	public DeadlockAbilityAnthem( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "AbilityDuration" ) <= 0f ) return false;

		left = Property( "AbilityDuration", 8f );
		carry = 0f;
		aura = Play( AuraParticle, Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = 0.5f;

		var buff = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = carry + Property( "LingerDuration", 0.5f ),
			FireRatePercent = Property( "PeakFireRateBonus", 100f ),
			Particle = BuffModifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter ) ) ) )
			if ( OnOwnSide( unit ) )
				DeadlockStatus.Apply( unit, buff );
	}

	public override void End() => DeadlockHero.StopEffect( ref aura );

	// The aura takes the caster's own side: its heroes, and whatever the map places on that team.
	private bool OnOwnSide( GameObject unit )
	{
		if ( !unit.IsValid() || unit.GetComponentInParent<Component.IDamageable>() is null ) return false;
		if ( unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) return true;
		return unit.GetComponentInParent<DeadlockHero>().IsValid() ? IsAlly( unit ) : IsOwnSide( unit );
	}

	private KVObject AuraModifier => Slot.Data?.GetSubCollection( "m_AnthemAOEModifier" );

	private KVObject BuffModifier => AuraModifier?.GetSubCollection( "m_modifierProvidedByAura" );

	private string AuraParticle => AuraModifier?.GetStringProperty( "m_AuraParticle" );
}

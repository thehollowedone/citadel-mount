using System;

namespace Deadlock;

/// <summary>
/// Wraith's Card Toss (citadel_ability_card_toss): a card thrown at the game's own projectile speed that bursts on
/// the first thing it strikes for Damage (45, spirit-scaled) in its Radius (4m). The suit it draws comes from the
/// entry's own weights (m_flClubWeight, m_flSpadeWeight, m_flHeartWeight, m_flDiamondWeight: 2 each), wears that
/// suit's m_*CardTrail, and pays its rider: club slows ClubSlowPercent (24) for ClubSlowDuration (3) through
/// m_ClubModifier's club_debuff, spade adds SpadeDamageBonus (60), heart heals HeartHeal (45, spirit-scaled) by
/// HeartHealNonHeroRatio (0.5) on anything but a hero, diamond takes DiamondResistShred (-7) of tech resist for
/// DiamondResistShredDuration (5) through m_DiamondModifier's diamond_card_debuff. The game stacks that shred and
/// this mount's statuses refresh instead; the card resource and the joker's extra cards ride the hero resource host.
/// </summary>
public sealed class DeadlockAbilityCardToss : DeadlockAbilityProjectile
{
	private enum Suit
	{
		Club,
		Spade,
		Heart,
		Diamond
	}

	private Suit drawn;

	public DeadlockAbilityCardToss( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Card";

	protected override string ThrowParticle => Slot.Data?.GetStringProperty( TrailKey( drawn ) );

	public override bool Cast( SceneTraceResult aim )
	{
		drawn = DrawSuit();
		return base.Cast( aim );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_DetonateSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		var radius = Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Slot.Damage ) + (drawn == Suit.Spade ? Property( "SpadeDamageBonus" ) : 0f);
		DamageArea( at, radius, damage, 0f, Rider() );

		if ( drawn == Suit.Heart )
			Hero.Heal( HeartHeal( at, radius ) );

		Finish();
	}

	// The suit's own effect on what the card struck, in the modifier the entry names for it.
	private DeadlockStatusSpec Rider() => drawn switch
	{
		Suit.Club => new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = RiderModifierName( "m_ClubModifier", "club_debuff" ),
			Duration = Property( "ClubSlowDuration", 3f ),
			SlowPercent = Property( "ClubSlowPercent", 24f ),
			Particle = Slot.Data?.GetSubCollection( "m_ClubModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		},
		Suit.Diamond => new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = RiderModifierName( "m_DiamondModifier", "diamond_card_debuff" ),
			Duration = Property( "DiamondResistShredDuration", 5f ),
			TechResistPercent = Property( "DiamondResistShred", -7f ),
		},
		_ => null,
	};

	private string RiderModifierName( string key, string fallback )
		=> Slot.Data?.GetSubCollection( key )?.GetStringProperty( "_my_subclass_name", fallback ) ?? fallback;

	// A heart card heals the caster for the card's own number on a hero and its non-hero share on anything else;
	// a card that struck nothing heals nothing.
	private float HeartHeal( Vector3 at, float radius )
	{
		if ( AimedUnit( at, radius ) is not { } caught ) return 0f;
		var scale = caught.GetComponentInParent<DeadlockHero>() is null ? Property( "HeartHealNonHeroRatio", 0.5f ) : 1f;
		return Scaled( "HeartHeal", Property( "HeartHeal" ) ) * scale;
	}

	private Suit DrawSuit()
	{
		var club = Weight( "m_flClubWeight" );
		var spade = Weight( "m_flSpadeWeight" );
		var heart = Weight( "m_flHeartWeight" );
		var diamond = Weight( "m_flDiamondWeight" );
		var total = club + spade + heart + diamond;
		if ( total <= 0f || !float.IsFinite( total ) ) return Suit.Spade;

		var roll = Random.Shared.NextSingle() * total;
		if ( (roll -= club) < 0f ) return Suit.Club;
		if ( (roll -= spade) < 0f ) return Suit.Spade;
		if ( (roll -= heart) < 0f ) return Suit.Heart;
		return Suit.Diamond;
	}

	private float Weight( string key )
	{
		var weight = Slot.Data?.GetFloatProperty( key, 0f ) ?? 0f;
		return float.IsFinite( weight ) && weight > 0f ? weight : 0f;
	}

	private static string TrailKey( Suit suit ) => suit switch
	{
		Suit.Club => "m_ClubCardTrail",
		Suit.Heart => "m_HeartCardTrail",
		Suit.Diamond => "m_DiamondCardTrail",
		_ => "m_SpadeCardTrail",
	};
}

using System;

namespace Deadlock;

/// <summary>
/// The Punkgoat's Blasted (ability_punkgoat_blasted): the bottle's smash buys MaxHealthMelee (70, spirit-scaled) of
/// health for HealthBoostDuration (11) - the game raises the hero's max health by it, which this mount's hero can't
/// have raised from a cast, so the health is healed and the buff carries the same share as a cut to the damage taken
/// - and holds the smoked state for the ability's AbilityDuration (8) with its own particle and ambient loop.
/// <para>
/// What it does with a melee strike is the game's two halves of one rider: the strike lands BulletDamageAmp (10) on
/// its victim for BulletDamageAmpDuration (7) - the property's own type is BULLET_DAMAGE_TAKEN_INCREASE, the game's
/// "wrecked", which is what the active's amplified bullets read - and it extends the smoked state by
/// DurationPerLightMelee (2.8) or DurationPerHeavyMelee (4.5), up to MaxDuration (35). The amp is bullet-only by
/// that type, not the all-damage MODIFIER_VALUE_ALL_DAMAGE_TAKEN_INCREASE an ability like frank_painaura's
/// IncomingDamagePercent declares: the status carries it as a bullet amp and only bullet hits read it.
/// </para>
/// </summary>
public sealed class DeadlockAbilityBlasted : DeadlockAbility
{
	private float left;

	public DeadlockAbilityBlasted( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var bonus = Scaled( "MaxHealthMelee", Property( "MaxHealthMelee" ) );
		if ( bonus <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		Hero.Heal( bonus );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "HealthBoostDuration", 11f ),
			DamageTakenPercent = Hero.MaxHealth > 0f ? -Math.Clamp( bonus / Hero.MaxHealth * 100f, 0f, 90f ) : 0f,
			Particle = BuffModifier?.GetStringProperty( "m_strParticleStatusEffect" ),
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

	// A strike while blasted wrecks what it hit and buys the smoked state its per-strike seconds.
	internal override void OnMeleeHit( GameObject victim, bool heavy )
	{
		var amp = Property( "BulletDamageAmp" );
		var duration = Property( "BulletDamageAmpDuration", 7f );
		if ( amp > 0f && duration > 0f && victim.IsValid() && IsEnemy( victim ) )
			DeadlockStatus.Apply( victim, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = ShredModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".shred" ) ?? Slot.Key + ".shred",
				Duration = duration,
				BulletDamageTakenPercent = amp,
				Particle = ShredModifier?.GetStringProperty( "m_strParticleEffect" ),
			} );

		left = MathF.Min( Property( "MaxDuration", 35f ),
			left + Property( heavy ? "DurationPerHeavyMelee" : "DurationPerLightMelee" ) );
	}

	public override void End() => left = 0f;

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BlastedModifier" );

	private KVObject ShredModifier => Slot.Data?.GetSubCollection( "m_ShredModifier" );
}

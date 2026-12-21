using System;

namespace Deadlock;

/// <summary>
/// Viper's Venom (ability_viper_venom): a bite on one enemy in the targeting cone (70) within AbilityCastRange
/// (10m) that leaves the venom on it for VenomDuration (3). The bite grows as the target's health falls: a whole
/// target takes VenomMinDamage (20, spirit-scaled) and one at VenomMaxDamageHealthPercentage (30) or below takes
/// VenomMaxDamage (140, spirit-scaled), straight between the two. The game's heal-amp penalty and its buildup
/// stacks both carry zeros at level one, so the bite is the whole cast.
/// </summary>
public sealed class DeadlockAbilityVenom : DeadlockAbility
{
	public DeadlockAbilityVenom( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var duration = Property( "VenomDuration", 3f );
		if ( duration <= 0f ) return false;

		var victim = UnitTarget( aim, Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter ),
			Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 70f ) ?? 70f );
		if ( victim is null ) return false;

		var at = victim.WorldPosition;
		Play( Slot.Data?.GetStringProperty( "m_CastVenomParticle" ) ?? Slot.CastParticle, Hero.WorldPosition,
			Hero.WorldRotation, false );
		Play( Slot.Data?.GetStringProperty( "m_VenomExplodeParticle" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );

		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = duration,
			DamagePerSecond = Bite( victim ) / duration,
			TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
			Particle = Modifier?.GetStringProperty( "m_strParticleEffect" ),
		} );

		Finish();
		return true;
	}

	/// <summary>The game's health ramp: the smallest bite on a whole target, the largest on one at the low mark.</summary>
	private float Bite( GameObject victim )
	{
		var receiver = victim.GetComponentInParent<Component.IDamageable>();
		var whole = receiver is null || receiver.MaxHealth <= 0f ? 100f : receiver.Health / receiver.MaxHealth * 100f;
		var low = Property( "VenomMaxDamageHealthPercentage", 30f );
		var ramp = Math.Clamp( (100f - whole) / MathF.Max( 100f - low, 1f ), 0f, 1f );

		return MathX.Lerp( Scaled( "VenomMinDamage", Property( "VenomMinDamage" ) ),
			Scaled( "VenomMaxDamage", Property( "VenomMaxDamage" ) ), ramp );
	}

	private KVObject Modifier => Slot.Data?.GetSubCollection( "m_VenomModifier" );
}

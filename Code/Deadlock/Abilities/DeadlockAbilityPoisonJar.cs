using System;

namespace Deadlock;

/// <summary>
/// Trapper's Poison Jar (ability_trapper_poisonjar, class citadel_ability_trapper_poisonjar): a jar thrown at the game's
/// own bullet speed (1800) and gravity (1.5) that leaves a cloud where it lands, InitialRadius (6m) widening
/// RadiusPerSecond (0.25m) a second over Height (2m) for AbilityDuration (8). While an enemy stands in it, every
/// TickRate (0.25) the cloud reapplies the aura's own debuff: the game's silence (the aura hands out
/// modifier_citadel_silenced, and the tooltip's first stat is StatusEffectEMP) and its SlowPercent (20, spirit-scaled
/// at 0.223). DPS is 0 in the entry, so the cloud deals no damage; TechArmorDamageReduction is 0 until its last tier
/// takes 25 off the victim's tech resist.
/// </summary>
public sealed class DeadlockAbilityPoisonJar : DeadlockAbilityProjectile
{
	private bool burst;
	private Vector3 center;
	private float age;
	private float life;
	private float carry;
	private DeadlockParticleEffect cloud;

	public DeadlockAbilityPoisonJar( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Poison Jar";

	// The jar carries nothing itself: what the ability does, the cloud does once the jar is broken.
	protected override bool HasPayload => true;

	public override void Tick( float dt )
	{
		if ( !burst )
		{
			base.Tick( dt );
			return;
		}

		life -= dt;
		age += dt;
		if ( life <= 0f || Hero.KnockedOut )
		{
			PlaySound( AuraModifier?.GetStringProperty( "m_sExpiredSound" ), center );
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
		Fume();
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		center = at;
		age = 0f;
		life = Property( "AbilityDuration", 8f );
		carry = 0f;
		burst = true;

		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( AuraModifier?.GetStringProperty( "m_sStartSound" ), at );
		cloud = Play( AuraModifier?.GetStringProperty( "m_strParticleEffect" ), at, Rotation.Identity, false );
		Loop( AuraModifier?.GetStringProperty( "m_sAmbientLoopingSound" ), at );
		if ( projectile.IsValid() ) projectile.Destroy();
	}

	// The cloud's own reach this tick: the radius it started at plus what it has widened since, capped by its life.
	private void Fume()
		=> StatusArea( center, Radius, Broken, Property( "Height", 2f * DeadlockHeroData.UnitsPerMeter ) );

	private float Radius
		=> Property( "InitialRadius", 6f * DeadlockHeroData.UnitsPerMeter ) +
			Property( "RadiusPerSecond", .25f * DeadlockHeroData.UnitsPerMeter ) * age;

	// What the aura hands every enemy standing in it, re-applied on its cadence so it lapses when they step out.
	private DeadlockStatusSpec Broken => new()
	{
		Attacker = Hero.GameObject,
		Name = ProvidedModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = MathF.Max( Property( "TickRate", 0.25f ), 0.05f ),
		SlowPercent = Scaled( "SlowPercent", Property( "SlowPercent", 20f ) ),
		Silenced = true,
		TechResistPercent = Property( "TechArmorDamageReduction" ),
		Particle = ProvidedModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	public override void End()
	{
		DeadlockHero.StopEffect( ref cloud );
		burst = false;
	}

	// The aura's own modifier: the class the cloud puts on what it holds, and the particle that modifier wears.
	private KVObject ProvidedModifier => AuraModifier?.GetSubCollection( "m_modifierProvidedByAura" );

	private KVObject AuraModifier => Slot.Data?.GetSubCollection( "m_AuraModifier" );
}

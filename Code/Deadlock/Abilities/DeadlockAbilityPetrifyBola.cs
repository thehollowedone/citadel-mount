namespace Deadlock;

/// <summary>
/// Viper's Petrify Bola (ability_viper_petrifybola): a thrown bola at the game's own projectile speed (3500) that
/// bursts on the first thing it strikes for Damage (50, spirit-scaled) in its Radius (12m). Anything caught is
/// petrified - the game's stunned state for PetrifyDuration (2.2) - and slowed by SlowPercent (40) for
/// SlowDuration (1.5). The petrify's break-on-damage threshold (PetrifyDamageBreakThreshold 200, then
/// PetrifyDamage 180) rides a modifier rule the status host doesn't reach, so the petrify holds its whole duration.
/// </summary>
public sealed class DeadlockAbilityPetrifyBola : DeadlockAbilityProjectile
{
	public DeadlockAbilityPetrifyBola( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Petrify Bola";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strBolaExplodeSound" ), at );
		var radius = Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( at, radius, Scaled( "Damage", Slot.Damage ), status: Petrify );
		StatusArea( at, radius, Slow );
		Finish();
	}

	private DeadlockStatusSpec Petrify => new()
	{
		Attacker = Hero.GameObject,
		Name = PetrifyModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".petrify" ) ?? Slot.Key + ".petrify",
		Duration = Property( "PetrifyDuration", 2.2f ),
		Stunned = true,
		Particle = PetrifyModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key + ".slow" ) ?? Slot.Key + ".slow",
		Duration = Property( "SlowDuration", 1.5f ),
		SlowPercent = Property( "SlowPercent", 40f ),
		Particle = SlowModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject PetrifyModifier => Slot.Data?.GetSubCollection( "m_PetrifyModifier" );
	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_SlowModifier" );
}

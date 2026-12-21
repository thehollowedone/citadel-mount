namespace Deadlock;

/// <summary>
/// Familiar's Pillow (ability_familiar_ability02): a lob at the game's own projectile speed (1300) that bursts on
/// the first thing it touches for Damage (75, spirit-scaled) in its Radius (5m), slowing what it catches by
/// FadingSlowPercent (36) for EffectDuration (3). The game's pillow-hit cooldown refund rides an ability charge
/// this package doesn't shorten.
/// </summary>
public sealed class DeadlockAbilityPillow : DeadlockAbilityProjectile
{
	public DeadlockAbilityPillow( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Pillow";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strPillowHitSound" ), at );
		DamageArea( at, Property( "Radius", 5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Slot.Damage ), status: Slow );
		Finish();
	}

	// The pillow's slow is the game's diminishing slow, without a duration of its own in the data: the effect
	// modifier's EffectDuration is what it lasts.
	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "EffectDuration", 3f ),
		SlowPercent = Property( "FadingSlowPercent", 36f ),
		Particle = Effect?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject Effect => Slot.Data?.GetSubCollection( "m_EffectModifier" );
}

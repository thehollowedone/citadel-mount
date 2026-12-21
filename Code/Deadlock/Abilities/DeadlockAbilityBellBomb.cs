namespace Deadlock;

/// <summary>
/// Doorman's Call Bell (ability_doorman_bomb): a bell thrown at the game's own projectile speed (1500) that sticks
/// where it lands and rings down the game's ProjectileFuse (3), then bursts for ExplosionDamage (55, spirit-scaled)
/// in its Radius (5.5m), slowing what it catches by SlowPercent (28) for AbilityDuration (4). The game's aura
/// re-applies that slow for as long as the bell's ring lasts; a status carries the whole ring at once. The bell's
/// DebuffAccuracy (40) rides a weapon-accuracy modifier this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityBellBomb : DeadlockAbilityProjectile
{
	public DeadlockAbilityBellBomb( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Call Bell";

	// The game's projectile sticks to the world alone (PBF_StickToWorld); the base attaches to a unit just as well,
	// which the bell's three second fuse still gives the game's own burst time.
	protected override bool Sticks => true;

	protected override float FuseTime => Property( "ProjectileFuse", 3f );

	// The bell's payload is its ExplosionDamage, not a Damage property, so the base's own payload test can't see it.
	protected override bool HasPayload => Property( "ExplosionDamage" ) > 0f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		// The bell is the one entry that names both an impact and an explosion particle: the burst wears the
		// explosion (doorman_bell_explode), the impact art belongs to the strike.
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "Radius", 5.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "ExplosionDamage", Property( "ExplosionDamage" ) ), status: Slow );
		Finish();
	}

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Slot.Duration,
		SlowPercent = Property( "SlowPercent" ),
		Particle = Inaccuracy?.GetStringProperty( "m_strParticleStatusEffect" ),
	};

	private KVObject Inaccuracy => Slot.Data?.GetSubCollection( "m_InaccuracyModifier" );
}

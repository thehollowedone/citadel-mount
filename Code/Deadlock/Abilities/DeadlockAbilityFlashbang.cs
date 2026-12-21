namespace Deadlock;

/// <summary>
/// Priest's Flashbang (ability_priest_flashbang): a lob at the game's own projectile speed (2100) that bursts on
/// the first thing it touches for Damage (35) in its Radius (4.5m) and burns what it catches for DPS (10) over
/// BurnDuration (3.5) on its TickRate (0.2). The game scales this ability's burst off weapon damage and its burn off
/// boon levels rather than spirit, so both read as the data has them.
/// </summary>
public sealed class DeadlockAbilityFlashbang : DeadlockAbilityProjectile
{
	public DeadlockAbilityFlashbang( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Flashbang";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_ExplosionSound" ), at );
		DamageArea( at, Property( "Radius", 4.5f * DeadlockHeroData.UnitsPerMeter ), Property( "Damage", Slot.Damage ),
			status: Burn );
		Finish();
	}

	// The burn is the aura modifier's own debuff, so the victim wears the game's burn particle and sound.
	private DeadlockStatusSpec Burn => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "BurnDuration", 3.5f ),
		DamagePerSecond = Property( "DPS", 10f ),
		TickInterval = Property( "TickRate", 0.2f ),
		Particle = BurnAura?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject BurnAura => Slot.Data?.GetSubCollection( "m_EnemyDebuffModifier" );
}

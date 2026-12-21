namespace Deadlock;

/// <summary>
/// Kelvin's Ice Grenade (ability_ice_grenade): a lobbed projectile at the game's own bullet speed and gravity that
/// bursts on the first thing it touches, damaging everything in its blast radius and slowing it by the game's
/// SlowPercent (32) for its SlowDuration (4), wearing the game's own slow modifier particle. The burst plays the
/// entry's own explosion particle and sound (m_ExplodeParticle, m_ExplosionSound).
/// </summary>
public sealed class DeadlockAbilityGrenade : DeadlockAbilityProjectile
{
	public DeadlockAbilityGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Ice Grenade";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		var slow = SlowAtRank();
		slow.Particle = SlowParticle;
		DamageArea( at, Property( "Radius", 6.5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ), status: slow );
		Finish();
	}

	// The slow lives on the game's own debuff modifier, whose particle the victims wear.
	private string SlowParticle => Slot.Data?.GetSubCollection( "m_IceGrenadeSlowModifier" )?.GetStringProperty( "m_strParticleEffect" );
}

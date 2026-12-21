namespace Deadlock;

/// <summary>
/// Viscous' Goo Ball (viscous_goo_grenade): a lob at the game's own projectile speed and up speed that bounces off
/// the world its MaxBounces (2) times and bursts for Damage (55, spirit-scaled) in its Radius (5m). The puddle it
/// leaves behind - the change of its SlowPercent (28) for anything standing in it - is a zone this cast doesn't
/// drop.
/// </summary>
public sealed class DeadlockAbilityGooGrenade : DeadlockAbilityProjectile
{
	public DeadlockAbilityGooGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Goo Ball";

	protected override int MaxBounces => (int)Property( "MaxBounces", 2f );

	protected override void Bounced( Vector3 at )
		=> Play( Slot.Data?.GetStringProperty( "m_GooGrenadeSkipParticle" ), at, Rotation.Identity, false );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_GooGrenadeExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_GrenadeHitSound" )
			?? Slot.Data?.GetSubCollection( "m_GooGrenadePuddleAuraModifier" )?.GetStringProperty( "m_sStartSound" ), at );
		DamageArea( at, Property( "Radius", 5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ) );
		Finish();
	}
}

using System;

namespace Deadlock;

/// <summary>
/// Baba's Bubbling Brew (ability_baba_bubbling_brew): a thread of brew is thrown at ProjectileSpeed (2600) that turns
/// after its mark at ProjectileTurnRate (220 degrees a second) and bursts for Damage (50) out to ExplodeRadius (3.5m),
/// wearing the game's bolt, string and burst particles and its hit and burst cues. The spirit the game steals
/// (TechPowerGain, MaxStacks) rides a stacking buff this package doesn't carry, and the pull (PullDistance) is nothing
/// to a body that can't be moved.
/// </summary>
public sealed class DeadlockAbilityBubblingBrew : DeadlockAbilityProjectile
{
	public DeadlockAbilityBubblingBrew( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Bubbling Brew";

	protected override bool HasPayload => Property( "Damage" ) > 0f;

	protected override float HomingTurnRate => Property( "ProjectileTurnRate", 220f );

	protected override float ThrowSpeed => Property( "ProjectileSpeed", 2600f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), at, Rotation.Identity, false );
		Play( Slot.Data?.GetStringProperty( "m_BoltParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strFirstExplosionSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		DamageArea( at, Property( "ExplodeRadius", 3.5f * DeadlockHeroData.UnitsPerMeter ), Property( "Damage", 50f ) );

		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );
		Finish();
	}
}

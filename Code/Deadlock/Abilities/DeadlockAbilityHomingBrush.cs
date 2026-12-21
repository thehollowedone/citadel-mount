using System;

namespace Deadlock;

/// <summary>
/// The Artist's Living Ink (ability_artist_homingbrush): a brush thrown at the game's own speed (1380, no gravity)
/// that turns onto what the cast aimed at and bursts for Damage (35, spirit-scaled) in Radius (2.5m), inside the
/// MaxDrawDistance (25m) the ink can find its mark from. The game fires MaxShots (3) of them off its charges and
/// pays the caster a cooldown back per hit (CooldownReductionPerHit); here one brush flies and no cooldown comes
/// back. Its tracking is the game's own curve, modelled as a fixed turn rate.
/// </summary>
public sealed class DeadlockAbilityHomingBrush : DeadlockAbilityProjectile
{
	public DeadlockAbilityHomingBrush( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Living Ink";

	protected override bool HasPayload => true;

	protected override float ThrowGravityScale => 0f;

	protected override float HomingTurnRate => 180f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_HitSound" ), at );
		DamageArea( at, Property( "Radius", 2.5f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ) );
		Finish();
	}

	protected override float LifeTime => Property( "MaxDrawDistance", 25f * DeadlockHeroData.UnitsPerMeter ) / MathF.Max( ThrowSpeed, 1f ) + 0.5f;
}

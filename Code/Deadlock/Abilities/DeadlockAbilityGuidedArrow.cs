using System;

namespace Deadlock;

/// <summary>
/// Orion's Guided Arrow (ability_guided_arrow): the owl is sent down the crosshair at the game's top speed
/// (m_flMaxProjectileSpeed 1417) and turns toward what the cast aimed at no harder than m_flTrackAmount (110 degrees
/// a second). Where it lands it bursts for Damage (230, spirit-scaled) in ExplosionRadius (12m), stunning what it
/// catches for StunDuration (0.75), wearing the game's own trail and explosion. The game flies the arrow by hand for
/// its channel (AbilityChannelTime 20) and accelerates it from m_flBaseProjectileSpeed; nothing here reads a steering
/// input, so the arrow flies at its top speed toward the aim and gives up at the end of the channel.
/// </summary>
public sealed class DeadlockAbilityGuidedArrow : DeadlockAbilityProjectile
{
	public DeadlockAbilityGuidedArrow( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Guided Arrow";

	protected override float ThrowSpeed => Property( "m_flMaxProjectileSpeed", 1417f );

	protected override float HomingTurnRate => Slot.Data?.GetFloatProperty( "m_flTrackAmount", 110f ) ?? 110f;

	protected override float LifeTime => Property( "AbilityChannelTime", 20f );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ) ?? Slot.ImpactSound, at );
		DamageArea( at, Property( "ExplosionRadius", 12f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ),
			status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "StunDuration", 0.75f ),
				Stunned = true,
			} );
		Finish();
	}
}

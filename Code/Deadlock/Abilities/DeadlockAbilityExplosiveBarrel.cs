using System;

namespace Deadlock;

/// <summary>
/// Astro's Explosive Barrel (ability_explosive_barrel): a barrel thrown at the game's own projectile speed (600) and
/// up speed (40) that bursts where it lands for ImpactDamage (40, spirit-scaled) in Radius (6m) and sets what it
/// catches burning for DPS (13.33, spirit-scaled) over BurnDuration (3), ticked every TickRate (0.5), wearing the
/// barrel's explode and burn effects. The game rolls the barrel along at TossSpeed for BarrelLifetime (8) and lets it
/// be meleed into a faster roll; nothing here carries a rolling body, so the barrel bursts on landing.
/// </summary>
public sealed class DeadlockAbilityExplosiveBarrel : DeadlockAbilityProjectile
{
	public DeadlockAbilityExplosiveBarrel( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Explosive Barrel";

	// The barrel's payload is its burst (ImpactDamage); the ability's VData carries no Damage property.
	protected override bool HasPayload => true;

	protected override string ThrowParticle => Slot.Data?.GetStringProperty( "m_BarrelBurnParticle" ) ?? base.ThrowParticle;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_BarrelExplodeParticle" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ) ?? Slot.ImpactSound, at );

		DamageArea( at, Property( "Radius", 6f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "ImpactDamage", Property( "ImpactDamage" ) ), status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = BurnModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "BurnDuration", 3f ),
				DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
				TickInterval = Property( "TickRate", 0.5f ),
				Particle = BurnModifier?.GetStringProperty( "m_sDOTParticle" ),
			} );
		Finish();
	}

	private KVObject BurnModifier => Slot.Data?.GetSubCollection( "m_BurnModifier" );
}

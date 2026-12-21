using System;

namespace Deadlock;

/// <summary>
/// Ratking's Scrap Grenade (ability_ratking_scrap_grenade): a grenade thrown at the game's own speed (1300, up 300,
/// gravity 1.85) that bounces off the world at BounceGrenadeSpeed (1200) and bursts for DamagePerShrapnel (60,
/// spirit-scaled) in its ShrapnelSphereRadius (8m), slowing what it catches by SlowPercent (20, spirit-scaled) for
/// SlowDuration (4). The game bursts it Detonations (3) times, once a bounce; this one bursts at the end of its
/// third bounce.
/// </summary>
public sealed class DeadlockAbilityScrapGrenade : DeadlockAbilityProjectile
{
	public DeadlockAbilityScrapGrenade( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Scrap Grenade";

	protected override bool HasPayload => true;

	protected override int MaxBounces => Math.Max( 1, (int)Property( "Detonations", 3f ) );

	protected override float BounceSpeed => Property( "BounceGrenadeSpeed", 1200f );

	protected override void Bounced( Vector3 at )
		=> PlaySound( Slot.Data?.GetStringProperty( "m_BounceSound" ), at );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_BounceParticle" ), at, Rotation.Identity, false );
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		var radius = Property( "ShrapnelSphereRadius", 8f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( at, radius, Scaled( "DamagePerShrapnel", Property( "DamagePerShrapnel" ) ), status: new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "SlowDuration", 4f ),
			SlowPercent = Scaled( "SlowPercent", Property( "SlowPercent", 20f ) ),
		} );
		Finish();
	}

	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_SlowModifier" );
}

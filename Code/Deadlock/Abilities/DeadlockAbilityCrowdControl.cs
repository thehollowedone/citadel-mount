using System;

namespace Deadlock;

/// <summary>
/// Warden's Alchemical Fire (ability_warden_crowd_control): a thrown flask at the game's own lob (speed 980, up
/// speed 385, gravity 1.96) that splashes the game's burn over its Radius (5.5m): the game's damage (60,
/// spirit-scaled) dealt over DebuffDuration (7) as damage over time, and its MoveSpeedSlowPct (16) for
/// SlowDuration (3), each wearing the flask's own modifier particles. The game's weapon-power debuff rides a
/// modifier this package's statuses don't reach.
/// </summary>
public sealed class DeadlockAbilityCrowdControl : DeadlockAbilityProjectile
{
	public DeadlockAbilityCrowdControl( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Alchemical Fire";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		PlaySound( HitSound, at );

		// The game's two debuffs on the splash: the flask's damage spread over its burn, the movement slow on the
		// game's own slow modifier.
		var radius = Property( "Radius", 5.5f * DeadlockHeroData.UnitsPerMeter );
		var burn = Property( "DebuffDuration", 7f );
		StatusArea( at, radius, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = BurnName,
			Duration = burn,
			DamagePerSecond = burn > 0f ? Scaled( "Damage", Slot.Damage ) / burn : 0f,
			Particle = BurnParticle,
		} );
		StatusArea( at, radius, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 3f ),
			SlowPercent = Property( "MoveSpeedSlowPct", 16f ),
			Particle = SlowParticle,
		} );
		Finish();
	}

	private KVObject Projectile => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	private KVObject Debuff => Slot.Data?.GetSubCollection( "m_DebuffModifier" );

	private KVObject Slow => Slot.Data?.GetSubCollection( "m_SlowModifier" );

	private string HitSound => Projectile?.GetStringProperty( "m_HitSound" );

	private string BurnName => Debuff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key;

	private string BurnParticle => Debuff?.GetStringProperty( "m_strParticleEffect" );

	private string SlowParticle => Slow?.GetStringProperty( "m_strParticleEffect" );
}

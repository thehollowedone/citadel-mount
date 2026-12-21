using System;

namespace Deadlock;

/// <summary>
/// Operative's Blindside (operative_blindside), the ability's active half: a concussion grenade fired straight at the aim
/// at the weapon's bullet speed (1600, the entry names no projectile speed of its own) that bursts for Damage (30,
/// spirit-scaled) in Radius (6.5m) and leaves what it caught unable to turn its camera faster than CameraTurnRateMax
/// (100 degrees a second) for TurnRateSlowDuration (2). The entry's passive half - BackstabBonusDamagePct (40) on gun and
/// melee hits into an enemy's back, which MaxCameraAngleForSeeing (180) measures - is a passive rider on a slot the game
/// activates, so it carries no cast and this class never runs while the key is up.
/// </summary>
public sealed class DeadlockAbilityOperativeBlindside : DeadlockAbilityProjectile
{
	public DeadlockAbilityOperativeBlindside( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Blindside Grenade";

	// The entry fires its grenade as a bullet: it flies flat, and the aim's own pitch carries it.
	protected override float ThrowGravityScale => 0f;

	protected override float LifeTime => 2f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var radius = Property( "Radius", 6.5f * DeadlockHeroData.UnitsPerMeter );
		DamageArea( at, radius, Scaled( "Damage", Slot.Damage ), status: Dazed );
		Play( Slot.ImpactParticle ?? Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		Finish();
	}

	private DeadlockStatusSpec Dazed => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".daze",
		Duration = Property( "TurnRateSlowDuration", 2f ),
		CameraTurnRateMax = Property( "CameraTurnRateMax", 100f ),
	};
}

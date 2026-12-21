using System;

namespace Deadlock;

/// <summary>
/// The Nurse's Leech Therapy (ability_nurse_leech_therapy): the jar is thrown at the game's own bullet speed (1118)
/// and bursts for Radius (6.5m), leaving LeechCount (4) leeches on the ground (<see cref="DeadlockLeechPickup"/>).
/// They do the rest of the ability themselves: they hunt an enemy, latch onto it and eat it, then crawl back to
/// her, which is where the healing and the stacks come from.
/// </summary>
public sealed class DeadlockAbilityLeechTherapy : DeadlockAbilityProjectile
{
	public DeadlockAbilityLeechTherapy( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Leech Jar";

	protected override bool HasPayload => Property( "DPS" ) > 0f && Property( "Radius" ) > 0f;

	/// <summary>
	/// The burst leaves the leeches behind and the cast is over: their hunt, the eating and the pickup run for
	/// minutes after it, on the leech bodies' own clocks.
	/// </summary>
	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_ExplosionSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		if ( projectile.IsValid() ) projectile.Destroy();
		DeadlockHero.StopEffect( ref trail );

		SpawnLeeches( at );
		Finish();
	}

	// The jar leaves LeechCount (4) leeches in a band around where it burst: LeechSpawnSpreadPercent (58) of
	// LeechCrawlRadius out, no closer than LeechSpawnSpreadMinPercent (73) of that, with LeechSpawnAngleJitter (0.32)
	// of the gap between two of them swinging each one off its even slot.
	private void SpawnLeeches( Vector3 at )
	{
		if ( !Networking.IsHost ) return;

		var count = Math.Max( 0, (int)Property( "LeechCount", 4f ) );
		if ( count == 0 ) return;

		var radius = Property( "LeechCrawlRadius", 8f * DeadlockHeroData.UnitsPerMeter );
		var band = radius * Math.Clamp( Property( "LeechSpawnSpreadPercent", 58f ), 0f, 100f ) * .01f;
		var inner = band * Math.Clamp( Property( "LeechSpawnSpreadMinPercent", 73f ), 0f, 100f ) * .01f;
		var jitter = Math.Clamp( Property( "LeechSpawnAngleJitter", .32f ), 0f, 1f );
		var gap = 360f / count;

		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_nurse_leech" );
		var model = unit?.GetStringProperty( "m_sModelName" );
		var modelScale = unit?.GetFloatProperty( "m_flModelScale", 1f ) ?? 1f;
		var collectRadius = unit?.GetFloatProperty( "m_flCollectRadius", 2.2f * DeadlockHeroData.UnitsPerMeter ) ??
			2.2f * DeadlockHeroData.UnitsPerMeter;
		var collectSound = unit?.GetStringProperty( "m_strCollectSound" );

		var hunt = radius * Math.Clamp( Property( "LeechHuntSearchRadiusPercent", 150f ), 0f, 1000f ) * .01f;
		var regen = Property( "RegenPerLeechPickup", .6f );
		var fireRate = Property( "FireRatePerLeechPickup", 5f );
		var cap = Math.Max( 1, (int)Property( "MaxLeechBonusStacks", 10f ) );
		var lost = Property( "StacksLostOnDeathPercent", 25f );
		var dps = Scaled( "DPS", Property( "DPS", 23f ) );
		var eatParticle = Slot.Data?.GetSubCollection( "m_TargetModifier" )?.GetStringProperty( "m_strParticleEffect" );

		for ( var i = 0; i < count; i++ )
		{
			var yaw = i * gap + (Random.Shared.NextSingle() * 2f - 1f) * jitter * gap;
			var distance = MathX.Lerp( inner, band, Random.Shared.NextSingle() );
			var leech = DeadlockLeechPickup.Spawn( Hero, at + Rotation.FromYaw( yaw ).Forward * distance,
				Rotation.FromYaw( yaw ), model, modelScale );
			if ( !leech.IsValid() ) continue;

			leech.HuntRadius = hunt;
			leech.HuntInterval = Property( "LeechHuntSearchInterval", .2f );
			leech.HuntSpeed = Property( "LeechHuntCrawlSpeed", 3f * DeadlockHeroData.UnitsPerMeter );
			leech.MoveSpeed = Property( "LeechMoveSpeed", 2f * DeadlockHeroData.UnitsPerMeter );
			leech.HuntLifetime = Property( "LeechHuntLifetime", 9f );
			leech.MaxDrop = Property( "LeechHuntMaxDrop", 3f * DeadlockHeroData.UnitsPerMeter );
			leech.LungeSpeed = Property( "LeechLungeSpeed", 15f * DeadlockHeroData.UnitsPerMeter );
			leech.LeapDuration = Property( "LeechLeapDuration", .4f );
			leech.LeapArc = Property( "LeechLeapArcHeight", .5f * DeadlockHeroData.UnitsPerMeter );
			leech.Dps = dps;
			leech.EatTickRate = Property( "LeechEatTickRate", .38f );
			leech.EatDrainPerSecond = Property( "LeechEatDurationPerSecond", .65f );
			leech.EatDuration = Property( "AbilityDuration", 5f );
			leech.HealPercent = Property( "HealPercentOfLeechDamage", 100f );
			leech.EatParticle = eatParticle;
			leech.GroundLifetime = Property( "LeechGroundLifetime", 120f );
			leech.LifetimePerMinute = Property( "LeechGroundLifetimePerMinute", 3f );
			leech.CollectRadius = collectRadius;
			leech.CollectSound = collectSound;
			leech.Regen = regen;
			leech.FireRate = fireRate;
			leech.Cap = cap;
			leech.LostOnDeath = lost;
		}
	}
}

using System;

namespace Deadlock;

/// <summary>
/// Ghost's Blood Shards (ability_blood_shards): NumBloodShards (3) daggers thrown in a fan SpreadAngleDegrees (6)
/// either side of the aim at the weapon's 3500 speed, each cutting for HealthToDamage (23, spirit-scaled) and
/// leaving a shard in the victim for DebuffDuration (9): 7% more damage taken a shard and 12% off its run for
/// SlowDuration (4). Ghost pays SelfDamagePct (9) of her health for the throw. The status host refreshes a status
/// of one name rather than stacking it, so a victim carries one shard's penalty however many find it, where the
/// game stacks up to MaxStacks (5).
/// </summary>
public sealed class DeadlockAbilityBloodShards : DeadlockAbilityVolley
{
	public DeadlockAbilityBloodShards( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "HealthToDamage", Property( "HealthToDamage" ) ) <= 0f ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = aim.EndPosition - from;
		if ( across.Length < 16f ) return false;

		var direction = across.Normal;
		var speed = WeaponInfo?.GetFloatProperty( "m_flBulletSpeed", 3500f ) ?? 3500f;
		var gravity = Hero.EffectiveGravity * (WeaponInfo?.GetFloatProperty( "m_flBulletGravityScale", 0.2f ) ?? 0.2f);
		var radius = WeaponInfo?.GetFloatProperty( "m_flBulletRadius", 30f ) ?? 30f;
		var worldRadius = WeaponInfo?.GetFloatProperty( "m_flBulletRadiusVsWorld", 3f ) ?? 3f;
		var life = WeaponInfo?.GetFloatProperty( "m_flBulletLifetime", 3f ) ?? 3f;
		var trail = WeaponInfo?.GetStringProperty( "m_szBulletTravelTracerParticle" );
		var spread = Property( "SpreadAngleDegrees", 6f );
		var shards = Math.Max( 1, (int)Property( "NumBloodShards", 3f ) );

		// The fan is even about the aim: three daggers leave at the spread either side and through the middle.
		for ( var i = 0; i < shards; i++ )
		{
			var offset = shards == 1 ? 0f : MathX.Lerp( -spread, spread, i / (float)(shards - 1) );
			Launch( "Blood Shard", from, Rotation.FromAxis( Vector3.Up, offset ) * direction * speed,
				radius, worldRadius, life, gravity, trail );
		}

		var cost = Hero.Health * Property( "SelfDamagePct", 9f ) * 0.01f;
		if ( cost > 0f )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo
			{
				Attacker = Hero.GameObject,
				Position = Hero.WorldPosition,
				Damage = cost,
			} );

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		StepFlights( dt );
		if ( !InFlight ) Finish();
	}

	protected override void Land( Flight flight, SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_strWeaponImpactEffect" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		if ( !trace.Hit || !trace.GameObject.IsValid() || !IsEnemy( trace.GameObject ) ) return;
		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } victim ) return;

		var hit = new DamageInfo
		{
			Attacker = Hero.GameObject,
			Position = trace.GameObject.WorldPosition,
			Damage = Scaled( "HealthToDamage", Property( "HealthToDamage" ) ),
		};
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
		victim.OnDamage( hit );

		DeadlockStatus.Apply( trace.GameObject, Shard );
		DeadlockStatus.Apply( trace.GameObject, ShardSlow );
	}

	private DeadlockStatusSpec Shard => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 9f ),
		DamageTakenPercent = Property( "VulnerabilityPerStack", 7f ),
		Particle = DebuffModifier?.GetStringProperty( "m_BloodShardDebuffParticle" ),
	};

	private DeadlockStatusSpec ShardSlow => new()
	{
		Attacker = Hero.GameObject,
		Name = (DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key) + ".slow",
		Duration = Property( "SlowDuration", 4f ),
		SlowPercent = Property( "MoveSpeedPenaltyPerStack", 12f ),
	};

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
}

using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Mirage's Fire Beetles (mirage_fire_beetles): NumBeetles (1) beetles leave across SpreadAngleDegrees (60) at the
/// game's own projectile speed (2106); the one that lands burns its host for DPS (8, spirit-scaled) over StealDuration
/// (5), wearing the beetle hit effect and the beetle debuff's own health-loss particle. The game steals the host's
/// stats into Mirage as the beetles bite (MaxStacks 100, OutgoingDamagePenaltyPercent); this package's statuses carry
/// the damage and not the stolen stats.
/// </summary>
public sealed class DeadlockAbilityFireBeetles : DeadlockAbility
{
	private readonly List<DeadlockAbilityBolt> bolts = [];

	public DeadlockAbilityFireBeetles( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f ) return false;

		var count = Math.Clamp( (int)Property( "NumBeetles", 1f ), 1, 8 );
		var spread = Property( "SpreadAngleDegrees", 60f );
		var speed = Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flSpeed", 2106f ) ?? 2106f;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var look = Rotation.From( Hero.EyeAngles );

		for ( var i = 0; i < count; i++ )
		{
			var yaw = count > 1 ? MathX.Lerp( -spread * 0.5f, spread * 0.5f, i / (float)(count - 1) ) : 0f;
			var velocity = Rotation.FromYaw( Hero.EyeAngles.yaw + yaw ).Forward * speed;
			var bolt = new DeadlockAbilityBolt( "Fire Beetle", from, velocity, 6f, 3f );
			Play( Slot.CastParticle, from, look, false, null, bolt.Body );
			bolts.Add( bolt );
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		for ( var i = bolts.Count - 1; i >= 0; i-- )
		{
			if ( !bolts[i].Fly( dt, Hero.GameObject, Hero.EffectiveGravity * 0.2f, out var hit, out var at ) ) continue;

			bolts.RemoveAt( i );
			Land( hit, at );
		}

		if ( bolts.Count == 0 ) Finish();
	}

	public override void End()
	{
		foreach ( var bolt in bolts )
			bolt.Destroy();
		bolts.Clear();
	}

	private void Land( SceneTraceResult hit, Vector3 at )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<Component.IDamageable>() is null )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_strWorldImpactSound" ), at );
			return;
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmSound" ), at );
		DeadlockStatus.Apply( hit.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = StolenModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "StealDuration", 5f ),
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = 0.5f,
			Particle = StolenModifier?.GetStringProperty( "m_HealthLossParticle" ),
		} );
	}

	private KVObject StolenModifier => Slot.Data?.GetSubCollection( "m_StatStolenDebuffModifier" );
}

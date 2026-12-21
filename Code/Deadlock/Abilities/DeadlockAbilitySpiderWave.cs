using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Trapper's Spider Wave (ability_trapper_spiderwave, class ability_trapper_spiderjar): SpiderCount (5) spiders leave
/// the jar fanned SpreadAngle (30) degrees and scattered within SpiderRandomPositionRadius (4m) of the aimed point,
/// each thrown at the entry's own projectile speed (350) and up speed (600) under its gravity scale (0.5). The spider
/// that lands crawls at SpiderChaseVelocity (400) once it arms after SpiderArmingTime (0.5), stands SpiderLifetime
/// (25), and bursts on the first enemy within SpiderExplodeRadius (3m) for SpiderDamage (140, spirit-scaled at 0.744),
/// taking SpiritReducedPerStack (5) of the victim's spirit and SpiritResReducedPerStack (5) of its tech resist for
/// SpiritStealDuration (10). The jar's own Radius (3.5m) burst and SpreadDistance (900m as the entry writes it) are
/// not modelled, and neither are the crawl's float, climb and above-ground distances.
/// </summary>
public sealed class DeadlockAbilitySpiderWave : DeadlockAbility
{
	// The game's only spider body: scripts/npc_units.vdata's citadel_spider_animating carries m_flModelScale 0.001,
	// so the spider is drawn at the size the ability's own projectile infos give it (m_flProjectileModelScale, 0.6).
	private const string SpiderModel = "models/abilities/strangling_gloom_spiderling/strangling_gloom_spiderling_fixed.vmdl";

	private readonly List<DeadlockAbilityBolt> thrown = [];
	private readonly List<DeadlockSummon> spiders = [];
	private float carry;

	public DeadlockAbilitySpiderWave( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var count = Math.Clamp( (int)Property( "SpiderCount", 5f ), 1, 10 );
		if ( count <= 0 || Property( "SpiderDamage" ) <= 0f || ExplodeRadius <= 0f ) return false;

		var info = Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );
		var speed = info?.GetFloatProperty( "m_flSpeed", 350f ) ?? 350f;
		var up = info?.GetFloatProperty( "m_flUpSpeed", 600f ) ?? 600f;
		var spread = Property( "SpreadAngle", 30f );
		var scatter = Property( "SpiderRandomPositionRadius", 4f * DeadlockHeroData.UnitsPerMeter );
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * .7f);
		var at = aim.EndPosition;

		for ( var i = 0; i < count; i++ )
		{
			var spot = at + new Vector3( Game.Random.Float( -scatter, scatter ), Game.Random.Float( -scatter, scatter ), 0f );
			var fan = count > 1 ? MathX.Lerp( -spread * .5f, spread * .5f, i / (float)(count - 1) ) : 0f;
			var yaw = DeadlockHero.YawOf( spot - from ) + fan;
			var velocity = Rotation.FromYaw( yaw ).Forward * speed + Vector3.Up * up;
			thrown.Add( new DeadlockAbilityBolt( "Spider", from, velocity, 4f, 4f ) );
		}

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		for ( var i = thrown.Count - 1; i >= 0; i-- )
		{
			if ( !thrown[i].Fly( dt, Hero.GameObject, Hero.EffectiveGravity * GravityScale, out _, out var at ) ) continue;

			thrown.RemoveAt( i );
			Land( at );
		}

		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "SpiderTickRate", 0.3f ), 0.05f );
			for ( var i = spiders.Count - 1; i >= 0; i-- )
			{
				if ( !spiders[i].IsValid() || !spiders[i].GameObject.IsValid() )
				{
					spiders.RemoveAt( i );
					continue;
				}
				if ( spiders[i].Armed && Prey( spiders[i].WorldPosition, ExplodeRadius ) is not null )
					Burst( spiders[i] );
			}
		}

		if ( thrown.Count == 0 && spiders.Count == 0 ) Finish();
	}

	public override void End()
	{
		foreach ( var bolt in thrown ) bolt.Destroy();
		thrown.Clear();
		foreach ( var spider in spiders ) spider.Finish( DeadlockSummonEnd.Dismissed );
		spiders.Clear();
	}

	// A spider that lands stands where it stopped: it holds that point until something comes into its reach.
	private void Land( Vector3 at )
	{
		var spider = DeadlockSummon.Spawn( Hero, at, "Spider", SpiderModel, 0f, ModelScale );
		spider.Chase = true;
		spider.SightRange = Property( "SpiderSearchRadius", 2f * DeadlockHeroData.UnitsPerMeter );
		spider.Reach = ExplodeRadius;
		spider.Speed = Property( "SpiderChaseVelocity", 400f );
		spider.ArmDelay = Property( "SpiderArmingTime", .5f );
		spider.Lifetime = Property( "SpiderLifetime", 25f );
		spider.HoverHeight = Property( "SpiderDistAboveGround", .1f * DeadlockHeroData.UnitsPerMeter );
		spiders.Add( spider );
	}

	private void Burst( DeadlockSummon spider )
	{
		var at = spider.WorldPosition;
		spiders.Remove( spider );
		Play( Slot.Data?.GetStringProperty( "m_SpiderExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_DetonateSound" ), at );
		DamageArea( at, ExplodeRadius, Scaled( "SpiderDamage", Property( "SpiderDamage", 140f ) ), status: Steal );
		spider.Finish( DeadlockSummonEnd.Dismissed );
	}

	private GameObject Prey( Vector3 at, float radius )
	{
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			if ( (unit.WorldPosition - at).Length > radius ) continue;
			return unit;
		}
		return null;
	}

	private float ExplodeRadius => Property( "SpiderExplodeRadius", 3f * DeadlockHeroData.UnitsPerMeter );

	private float ModelScale
		=> Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flProjectileModelScale", 1f ) ?? 1f;

	private float GravityScale
		=> Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flGravityScale", 1f ) ?? 1f;

	// What a spider's bite takes: the victim's spirit and tech resist, cut for as long as the steal holds.
	private DeadlockStatusSpec Steal => new()
	{
		Attacker = Hero.GameObject,
		Name = StealModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "SpiritStealDuration", 10f ),
		TechPowerPercent = -Property( "SpiritReducedPerStack", 5f ),
		TechResistPercent = -Property( "SpiritResReducedPerStack", 5f ),
		Particle = StealModifier?.GetStringProperty( "m_strParticleStatusEffect" ),
	};

	private KVObject StealModifier => Slot.Data?.GetSubCollection( "m_SpiritStealDebuffModifier" );
}

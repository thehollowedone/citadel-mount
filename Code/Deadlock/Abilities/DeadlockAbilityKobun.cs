using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Boss's Kobun (yakuza_kobun): a henchman in the caster's own body, put on the friendly hero the aim picked
/// inside AbilityCastRange (30m) and the game's 35 degree cone, or on the caster when nothing is under the reticle
/// (the entry's ALLOW_SELF_CAST). It wears SummonHealth (450) plus SummonCasterHealthPct (0, upgraded to 20) of the
/// caster's own health, follows the hero it was put on at SummonMoveSpeed (200) for SummonLifetime (45), and hits
/// for SummonDPS (60) a second; the third tier's SummonCount (1) puts a second one out. It stays by the hero it was
/// put on and strikes what comes within 96 units, the reach the roster's other summons use; the blows are the cast's
/// own so they answer to the same team rule every other ability here does, rather than the summon's store-only one.
/// The entry names no sight range. Its CloneDamageTakenIncreasePercent (0 at every rank) and the game's hero-clone
/// modifier ride nothing here.
/// </summary>
public sealed class DeadlockAbilityKobun : DeadlockAbility
{
	private const float Reach = 96f;

	private readonly List<DeadlockSummon> kobuns = [];
	private float remaining;
	private float swing;

	public DeadlockAbilityKobun( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		var cone = Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 35f ) ?? 35f;
		var health = Property( "SummonHealth", 450f ) + Hero.MaxHealth * Property( "SummonCasterHealthPct" ) * 0.01f;
		var lifetime = Property( "SummonLifetime", 45f );
		if ( range <= 0f || health <= 0f || lifetime <= 0f ) return false;

		var host = AllyTarget( aim, range, cone );
		if ( host is null )
		{
			if ( Slot.Data?.GetStringProperty( "m_AbilityBehaviorsBits" )?.Contains( "ALLOW_SELF_CAST" ) != true ) return false;
			host = Hero.GameObject;
		}

		var count = Math.Max( 1, (int)Property( "SummonCount", 1f ) );
		var follow = Slot.Data?.GetArray( "m_vSummonFollowOffset" );
		var distance = follow is { Count: 3 } offset
			? new Vector3( offset[0].ToSingle(), offset[1].ToSingle(), 0f ).Length
			: 120f;

		for ( var i = 0; i < count; i++ )
		{
			var at = host.WorldPosition + Rotation.FromYaw( i * 360f / count ).Forward * 48f;
			var kobun = DeadlockSummon.Spawn( Hero, at, "Kobun", Hero.Data.ModelName, health );
			kobun.Host = host;
			kobun.Index = i;
			kobun.FollowDistance = MathF.Max( distance, 32f );
			kobun.Speed = Property( "SummonMoveSpeed", 200f );
			kobun.Lifetime = lifetime;
			kobuns.Add( kobun );
		}

		remaining = lifetime;
		swing = 0f;
		Play( Slot.Data?.GetStringProperty( "m_CastOtherParticle" ), host.WorldPosition, Rotation.Identity, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	// The cast owns the bodies it put out: they go when their lifetime is up (their own clock) or when the cast ends.
	public override void Tick( float dt )
	{
		remaining -= dt;
		if ( remaining <= 0f )
		{
			Finish();
			return;
		}

		foreach ( var kobun in kobuns )
			if ( !kobun.IsValid() || !kobun.GameObject.IsValid() )
			{
				Finish();
				return;
			}

		swing -= dt;
		if ( swing > 0f ) return;
		swing = 1f;
		foreach ( var kobun in kobuns )
			if ( WithinReach( kobun ) is { } foe )
				kobun.Strike( foe, Property( "SummonDPS", 60f ) );
	}

	// The nearest enemy inside the kobun's reach, which is where a bodyguard's blow lands.
	private GameObject WithinReach( DeadlockSummon kobun )
	{
		GameObject best = null;
		var closest = Reach;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( kobun.WorldPosition, Reach ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - kobun.WorldPosition).WithZ( 0f ).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	public override void End()
	{
		foreach ( var kobun in kobuns )
			if ( kobun.IsValid() )
				kobun.Finish( DeadlockSummonEnd.Dismissed );
		kobuns.Clear();
	}
}

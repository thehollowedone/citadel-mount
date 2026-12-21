using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// Deadpack's Deal Closer (ability_deadpack_ultimate): the deal is called on an enemy hero within AbilityCastRange
/// (10m) and lands after its AbilityCastDelay (0.5) - Damage (70, spirit-scaled) plus DamagePerMeter (3,
/// spirit-scaled) for every meter of the fall it makes (MaxHeight 1700), a fifth again against a victim under
/// LowHealthEnemyThresholdPct (50) of its health (BonusDamagePercent 55), and StunDuration (0.5) on what it catches,
/// with the hero paying SelfDamagePercent (25) of the blow. The game lifts the hero MaxHeight up and drops it on
/// the deal's mark; nothing here drives that rise and fall, so the blow lands where the cast aimed.
/// </summary>
public sealed class DeadlockAbilityDeadpackUltimate : DeadlockAbility
{
	private Vector3 at;
	private float pending;
	private bool armed;

	public DeadlockAbilityDeadpackUltimate( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "Damage", Slot.Damage ) <= 0f ) return false;

		at = aim.EndPosition;
		pending = Property( "AbilityCastDelay", 0.5f );
		armed = true;
		Play( Slot.CastParticle, at, Rotation.Identity, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !armed ) return;

		pending -= dt;
		if ( pending > 0f ) return;

		armed = false;
		Land();
		Finish();
	}

	public override void End() => armed = false;

	private void Land()
	{
		Play( Slot.Data?.GetStringProperty( "m_GroundImpactParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );

		var fall = Property( "MaxHeight", 1700f ) / DeadlockHeroData.UnitsPerMeter;
		var damage = Scaled( "Damage", Slot.Damage ) + Scaled( "DamagePerMeter", Property( "DamagePerMeter" ) ) * fall;
		if ( NearLowHealth() )
			damage *= 1f + Property( "BonusDamagePercent", 55f ) * 0.01f;

		DamageArea( at, Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter ), damage, status: new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "StunDuration", 0.5f ),
			Stunned = true,
		} );

		var self = damage * Property( "SelfDamagePercent", 25f ) * 0.01f;
		if ( self > 0f )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = self } );
	}

	/// <summary>Whether anything under the blow is already below the game's low-health line.</summary>
	private bool NearLowHealth()
	{
		var threshold = Property( "LowHealthEnemyThresholdPct", 50f );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, Property( "AbilityCastRange", 10f * DeadlockHeroData.UnitsPerMeter ) ) ) )
		{
			if ( !unit.IsValid() || unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			var max = unit.GetComponentInParent<DeadlockHero>() is { Active: true } hero ? hero.MaxHealth
				: unit.GetComponentInParent<BaseNpc>() is { } npc ? npc.MaxHealth : 0f;
			var health = unit.GetComponentInParent<DeadlockHero>() is { Active: true } h ? h.Health
				: unit.GetComponentInParent<BaseNpc>() is { } n ? n.Health : 0f;
			if ( max > 0f && health < max * threshold * 0.01f ) return true;
		}
		return false;
	}
}

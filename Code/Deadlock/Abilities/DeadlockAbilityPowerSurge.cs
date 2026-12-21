using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Gigawatt's Power Surge (ability_power_surge): a self-buff for AbilityDuration (10) that arcs lightning from the
/// hero every ChainTickRate (0.2) to up to ChainCount (4) enemies within ChainRadius (10m), for DamagePerChain (10,
/// spirit-scaled) each, and grows by BonusPerChain (10, spirit-scaled) for every arc the tick before it landed. The
/// game's chain rides Gigawatt's own gunfire; this fires on the game's chain tick instead, which is the same
/// escalation at a fixed cadence. The buff's bullet tracer and weapon sounds ride a weapon hook this package
/// doesn't carry, so the arc's own effects are what play.
/// </summary>
public sealed class DeadlockAbilityPowerSurge : DeadlockAbility
{
	private float time;
	private float carry;
	private float bonus;

	public DeadlockAbilityPowerSurge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "DamagePerChain" ) <= 0f ) return false;

		time = 0f;
		carry = 0f;
		bonus = 0f;
		Play( Slot.Data?.GetStringProperty( "m_CastHitParticle" ), Hero.WorldPosition, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Loop( BuffModifier?.GetStringProperty( "m_sAmbientLoopingSound" ), Hero.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		if ( time >= Slot.Duration || Hero.KnockedOut )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "ChainTickRate", 0.2f ), 0.05f );
		Arc();
	}

	/// <summary>One tick's arc: the nearest enemies in reach, at the damage the chains before it have built.</summary>
	private void Arc()
	{
		var caught = new List<GameObject>();
		var radius = Property( "ChainRadius", 10f * DeadlockHeroData.UnitsPerMeter );

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( target ) ) continue;
			caught.Add( target );
		}

		if ( caught.Count == 0 )
		{
			bonus = 0f;
			return;
		}

		caught.Sort( ( a, b ) => (a.WorldPosition - Hero.WorldPosition).Length.CompareTo( (b.WorldPosition - Hero.WorldPosition).Length ) );
		var limit = Math.Max( 1, (int)Property( "ChainCount", 4f ) );
		if ( caught.Count > limit )
			caught.RemoveRange( limit, caught.Count - limit );

		var damage = Scaled( "DamagePerChain", Property( "DamagePerChain" ) ) + bonus;
		foreach ( var target in caught )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			Play( Slot.Data?.GetStringProperty( "m_ChainParticle" ), target.WorldPosition, Rotation.Identity, false );
		}

		PlaySound( ChainModifier?.GetStringProperty( "m_ChainSound" ) );
		bonus = caught.Count * Scaled( "BonusPerChain", Property( "BonusPerChain" ) );
	}

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_BuffModifier" );

	private KVObject ChainModifier => Slot.Data?.GetSubCollection( "m_ChainModifier" );
}

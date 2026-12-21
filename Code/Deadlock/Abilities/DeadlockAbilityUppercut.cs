using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Bebop's Uppercut (citadel_ability_uppercut): a melee sweep MeleeHalfAngle (60) either side out to
/// MeleeAttackLength (6m) that throws what it catches off its feet - TossVelocity (25m) up, or
/// EnemyHeroTossVelocity (20m) for a hero - holding each for TossDuration (0.5) while it flies. Whatever it threw
/// comes down with LandingDamage (75, spirit-scaled) in OnLandDamageRadius (14m), laid flat rather than falling off
/// from the middle. A hero flies on its own controller; a trooper, which takes no punch, is carried up and down
/// outright, its brain held until it lands. The game's gun buff on a hit rides weapon stats this package doesn't
/// carry.
/// </summary>
public sealed class DeadlockAbilityUppercut : DeadlockAbility
{
	private readonly List<GameObject> thrown = [];

	public DeadlockAbilityUppercut( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var reach = Property( "MeleeAttackLength", 6f * DeadlockHeroData.UnitsPerMeter );
		var half = Property( "MeleeHalfAngle", 60f );
		if ( reach <= 0f ) return false;

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );

		var heroToss = Property( "EnemyHeroTossVelocity", 20f * DeadlockHeroData.UnitsPerMeter );
		var otherToss = Property( "TossVelocity", 25f * DeadlockHeroData.UnitsPerMeter );
		var hold = Property( "TossDuration", 0.5f );
		var light = Hero.Data?.LightMeleeDamage ?? 0f;

		foreach ( var target in ConeTargets( Hero.EyeAngles.yaw, half * 2f, reach + Hero.Radius ) )
		{
			if ( !IsEnemy( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;

			if ( light > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = light * LightMeleeScale };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				victim.OnDamage( hit );
			}

			// The toss lifts them straight up under the entry's own air physics, the controller carrying a hero and
			// the carry a body that has none.
			var lift = Vector3.Up * (target.GetComponentInParent<DeadlockHero>().IsValid() ? heroToss : otherToss);
			if ( Toss( target, lift ) )
				thrown.Add( target );

			DeadlockStatus.Apply( target, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = UppercutModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = hold,
				Stunned = true,
				Particle = UppercutModifier?.GetStringProperty( "m_strParticleEffect" ),
			} );
			PlaySound( UppercutModifier?.GetStringProperty( "m_strStunSound" ), target.WorldPosition );
		}

		return true;
	}

	public override void Tick( float dt )
	{
		for ( var i = thrown.Count - 1; i >= 0; i-- )
		{
			var body = thrown[i];
			if ( body.IsValid() && !Hero.Launches.Landed( body ) ) continue;

			if ( body.IsValid() )
				Land( body.WorldPosition );
			Hero.Launches.Release( body );
			thrown.RemoveAt( i );
		}

		if ( thrown.Count == 0 )
			Finish();
	}

	public override void End()
	{
		foreach ( var body in thrown )
			Hero.Launches.Release( body );
		thrown.Clear();
	}

	/// <summary>The crash where a thrown body comes down.</summary>
	private void Land( Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( UppercutModifier?.GetStringProperty( "m_strExplodeHitSound" ), at );
		DamageArea( at, Property( "OnLandDamageRadius", 14f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "LandingDamage", Property( "LandingDamage", 75f ) ) );
	}

	/// <summary>The game's own share of a light melee hit that the uppercut's own punch deals.</summary>
	private float LightMeleeScale => Scale( "UppercutDamage", 1f );

	private KVObject UppercutModifier => Slot.Data?.GetSubCollection( "m_UppercutModifier" );
}

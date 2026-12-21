using System;

namespace Deadlock;

/// <summary>
/// The Bookworm's Knight Barrier (ability_bookworm_knightbarrier): a barrier thrown at the friendly hero the aim
/// picked within AbilityCastRange (35m), inside the game's 45 degree targeting cone. The barrier takes
/// CombatBarrier (125, spirit-scaled at 1.5) of damage before the ally's health for AbilityDuration (5), and while
/// it holds the ally hits for BaseAttackDamagePercent (25, spirit-scaled at 0.3) more and rates at BonusFireRate
/// (0, upgraded to 14). Its landing shoves every enemy within ShoveRadius (6m) of the ally PushForce (900) away.
/// The game's tracked projectile, its BonusTargets jump to further allies and BonusSpiritDamagePercent are not built.
/// </summary>
public sealed class DeadlockAbilityKnightBarrier : DeadlockAbility
{
	private const float TargetingConeAngle = 45f;

	public DeadlockAbilityKnightBarrier( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 35f * DeadlockHeroData.UnitsPerMeter );
		var duration = Property( "AbilityDuration", 5f );
		var barrier = Property( "CombatBarrier", 125f );
		if ( range <= 0f || duration <= 0f || barrier <= 0f ) return false;

		if ( AllyTarget( aim, range, TargetingConeAngle ) is not { } ally )
		{
			// The game's ALLOW_SELF_CAST: with no ally under the reticle the barrier goes on the caster.
			if ( Slot.Data?.GetStringProperty( "m_AbilityBehaviorsBits" )?.Contains( "ALLOW_SELF_CAST" ) != true ) return false;
			ally = Hero.GameObject;
		}

		var data = Slot.Data;
		DeadlockStatus.Apply( ally, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = data?.GetSubCollection( "m_BarrierModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = duration,
			Barrier = Scaled( "CombatBarrier", barrier ),
			WeaponDamagePercent = Scaled( "BaseAttackDamagePercent", Property( "BaseAttackDamagePercent" ) ),
			FireRatePercent = Scaled( "BonusFireRate", Property( "BonusFireRate" ) ),
			Particle = data?.GetSubCollection( "m_BarrierModifier" )?.GetStringProperty( "m_strParticleEffect" )
		} );

		Hero.Trigger( Slot.CastAction );
		PlaySound( data?.GetStringProperty( "m_strHitConfirmationSound" ), ally.WorldPosition );
		Shove( ally, Property( "ShoveRadius", 6f * DeadlockHeroData.UnitsPerMeter ), Property( "PushForce", 900f ), data );
		Finish();
		return true;
	}

	// The shove goes out from where the barrier landed: every enemy inside the radius is thrown away from the ally.
	private void Shove( GameObject ally, float radius, float force, KVObject data )
	{
		if ( radius <= 0f || force <= 0f ) return;
		var from = ally.WorldPosition;
		var shoveParticle = data?.GetStringProperty( "m_ShoveParticle" );

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( from, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( target ) ) continue;

			var away = (target.WorldPosition - from).WithZ( 0f );
			if ( away.Length > radius || away.Length < 1f ) continue;
			Toss( target, away.Normal * force + Vector3.Up * (force * .25f) );
			Play( shoveParticle, target.WorldPosition + Vector3.Up * 32f, Rotation.LookAt( away ), false );
		}
	}
}

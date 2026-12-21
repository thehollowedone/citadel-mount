using System;

namespace Deadlock;

/// <summary>
/// Frank's Shock Target (ability_frank_shocktarget2): a shock cast out in a cone of SpreadAngle (40) degrees
/// out to AbilityCastRange (28m) that finds BoltCount (7) enemies and hits each for Damage (100, spirit-scaled),
/// leaving the shock impact's own particle on the ones it takes. The game's charged battery (its stored-damage gate
/// and the extra shocks a full charge buys) is a resource this mount doesn't run, so the cast is the one shock.
/// </summary>
public sealed class DeadlockAbilityShockTarget : DeadlockAbility
{
	public DeadlockAbilityShockTarget( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a unit, but the bolts take every enemy in the spread cone: the sweep is the selection, so there
	// is no single body to require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "Damage", Slot.Damage );
		if ( damage <= 0f || Property( "SpreadAngle" ) <= 0f ) return false;

		var facing = Hero.EyeAngles.yaw;
		var packet = Rotation.FromYaw( facing );
		Play( Slot.CastParticle, Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f), packet, false );
		Hero.Trigger( Slot.CastAction );

		var bolts = Math.Max( 1, (int)Property( "BoltCount", 7f ) );
		foreach ( var target in ConeTargets( facing, Property( "SpreadAngle", 40f ), Slot.Range, bolts ) )
		{
			Play( Slot.Data?.GetStringProperty( "m_ShockImpactParticle" ), target.WorldPosition + Vector3.Up * 32f, packet, false );

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
		}

		Finish();
		return true;
	}
}

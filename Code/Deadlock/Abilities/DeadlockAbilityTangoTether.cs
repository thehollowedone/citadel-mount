using System;

namespace Deadlock;

/// <summary>
/// Ivy's Tether (citadel_ability_tangotether): the nearest friendly hero within AbilityCastRange (16m) is tied to
/// the caster for AbilityDuration (12). Both ends carry the game's own tether rope, and the tie heals both ends
/// HealingPerGlub (20) worth of TetherSharedHealPct (35, spirit-scaled) a second. The fire rate and bullet lifesteal
/// the game gives a tethered pair ride weapon modifiers this package doesn't carry, and there is no dash-to-tether
/// verb, so the rope and the shared healing are what the cast is here.
/// </summary>
public sealed class DeadlockAbilityTangoTether : DeadlockAbility
{
	private GameObject ally;
	private float left;
	private float carry;
	private DeadlockParticleEffect rope;
	private DeadlockParticleEffect allyRope;

	public DeadlockAbilityTangoTether( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f ) return false;

		ally = NearestAlly( Property( "AbilityCastRange", 16f * DeadlockHeroData.UnitsPerMeter ) );
		left = Slot.Duration;
		carry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		var particle = RopeParticle;
		rope = Play( particle, Hero.WorldPosition, Rotation.Identity, true );
		allyRope = ally.IsValid() ? Play( particle, ally.WorldPosition, Rotation.Identity, false, parent: ally ) : null;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( ally.IsValid() && !ally.Active )
		{
			Finish();
			return;
		}

		left -= dt;
		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );
			var heal = Property( "HealingPerGlub", 20f ) *
				Scaled( "TetherSharedHealPct", Property( "TetherSharedHealPct", 35f ) ) * 0.01f * carry;
			Hero.Heal( heal );
			if ( ally.IsValid() && ally.GetComponentInParent<DeadlockHero>() is { } host )
				host.Heal( heal );
		}

		if ( left <= 0f ) Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref rope );
		DeadlockHero.StopEffect( ref allyRope );
		ally = null;
		left = 0f;
	}

	private GameObject NearestAlly( float range )
	{
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, range ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<DeadlockHero>() is not { Active: true } ) continue;
			if ( IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - Hero.WorldPosition).Length;
			if ( distance >= closest || distance > range ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	private string RopeParticle => Slot.Data?.GetSubCollection( "m_GrappleTargetModifier" )?.GetStringProperty( "m_GrappleRopeParticle" );
}

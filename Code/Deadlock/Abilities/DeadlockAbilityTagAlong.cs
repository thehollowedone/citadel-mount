using System;

namespace Deadlock;

/// <summary>
/// The Familiar's Tag Along (ability_familiar_attach): the caster rides the nearest friendly hero within AbilityCastRange
/// (23m) for AbilityDuration (5.5). The mount pays the pair MissingHealthBurstPct (15) of their own missing health as
/// the heal lands, then HealingPerSecond (42) each for HealthRegenDuration (2) - the window the game pays the
/// regeneration over, not the whole ride - and runs both BonusMoveSpeed (4m) faster. The host is ridden rather than
/// entered: the game hides the Familiar inside it, which this package doesn't do.
/// </summary>
public sealed class DeadlockAbilityTagAlong : DeadlockAbility
{
	private GameObject host;
	private float left;
	private float regen;
	private float carry;
	private DeadlockParticleEffect hop;

	public DeadlockAbilityTagAlong( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f ) return false;

		host = NearestAlly( Property( "AbilityCastRange", 23f * DeadlockHeroData.UnitsPerMeter ) );
		left = Slot.Duration;
		regen = Property( "HealthRegenDuration", 2f );
		carry = 0f;

		// The burst the ability's own tooltip promises both nappers, paid on the jump rather than on the landing.
		var burst = Property( "MissingHealthBurstPct", 15f ) * .01f;
		Hero.Heal( MathF.Max( 0f, Hero.MaxHealth - Hero.Health ) * burst );
		if ( host.IsValid() && host.GetComponentInParent<DeadlockHero>() is { KnockedOut: false } ridden )
			ridden.Heal( MathF.Max( 0f, ridden.MaxHealth - ridden.Health ) * burst );

		hop = Play( Slot.Data?.GetStringProperty( "m_FakeFamiliarParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelayLoopSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		carry -= dt;
		if ( carry <= 0f )
		{
			carry = 0.25f;
			var perSecond = Scaled( "HealingPerSecond", Property( "HealingPerSecond", 42f ) );
			if ( regen > 0f )
			{
				Hero.Heal( perSecond * carry );
				regen -= carry;
			}

			// The host wears the tie the game's tag-along modifier carries: the run bonus and the regeneration.
			if ( host.IsValid() && host.Active )
				DeadlockStatus.Apply( host, new DeadlockStatusSpec
				{
					Attacker = Hero.GameObject,
					Name = Slot.Key,
					Duration = MathF.Min( left, .5f ),
					MoveSpeed = Property( "BonusMoveSpeed", 4f * DeadlockHeroData.UnitsPerMeter ),
					HealPerSecond = regen > 0f ? perSecond : 0f,
					TickInterval = carry,
					Particle = Slot.Data?.GetStringProperty( "m_InfestedHeroParticle" ),
				} );
		}

		if ( left <= 0f ) Finish();
	}

	public override float MoveSpeedBonus
		=> left > 0f ? Property( "BonusMoveSpeed", 4f * DeadlockHeroData.UnitsPerMeter ) : 0f;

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

	public override void End()
	{
		DeadlockHero.StopEffect( ref hop );
		host = null;
		left = 0f;
	}
}

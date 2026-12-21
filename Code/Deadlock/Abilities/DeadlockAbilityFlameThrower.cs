using System;

namespace Deadlock;

/// <summary>
/// Deadpack's Thermal Mass (ability_deadpack_flamethrower): the flame runs for the ability's AbilityDuration (2) -
/// the game's toggle, held here for its own length - cutting everything in a BeamWidth (2.75m) wide line out to
/// AbilityCastRange (22m) for DPS (30, spirit-scaled) on the game's TickRate (0.1), and leaving the scorch's burn
/// (ScorchDamage 35, spirit-scaled, over DebuffDuration 7) with the beam's hit and backblast particles. Burning vents
/// the hero's heat at HeatGainRate (-1) a second, and at HeatGainRateHittingEnemy (-20) while the flame is finding
/// someone - the ability's own heat numbers, both cooling the jetpack. The game cuts the victims' bullet resist by it
/// (BulletResistReduction -15), which this project's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityFlameThrower : DeadlockAbility
{
	private float left;
	private float carry;
	private DeadlockParticleEffect beam;

	public DeadlockAbilityFlameThrower( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		carry = 0f;
		beam = Play( Slot.Data?.GetStringProperty( "m_BeamParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_BeamStartSound" ) );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var end = from + facing.Forward * Property( "AbilityCastRange", 22f * DeadlockHeroData.UnitsPerMeter );
		var hitParticle = Slot.Data?.GetStringProperty( "m_HitParticle" );

		var burning = LineTargets( from, end, Property( "BeamWidth", 2.75f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius );
		foreach ( var target in burning )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = Scaled( "DPS", Property( "DPS" ) ) * carry };
			hit.Tags.Add( "ability" );
			// A flame's damage is the engine's fire family, which a listener chars rather than bleeds.
			DeadlockDamage.Tag( hit, "fire" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			Hero.NotifyAbilityHit( target, hit.Damage );
			if ( !string.IsNullOrWhiteSpace( hitParticle ) )
				Play( hitParticle, target.WorldPosition + Vector3.Up * 32f, facing, false );
			DeadlockStatus.Apply( target, Scorch );
		}

		// The flame's own heat: it vents while it burns, and again for as long as it is finding someone.
		Hero.AddResource( Property( "HeatGainRate", -1f ) * carry );
		if ( burning.Count > 0 )
			Hero.AddResource( Property( "HeatGainRateHittingEnemy", -20f ) * carry );

		if ( beam.IsValid() && beam.ControlPoints.Count > 1 )
			beam.ControlPoints[1].WorldPosition = end;
	}

	public override void End()
	{
		left = 0f;
		if ( beam.IsValid() )
			PlaySound( Slot.Data?.GetStringProperty( "m_BeamStopSound" ) );
		DeadlockHero.StopEffect( ref beam );
	}

	/// <summary>The game's scorch: its damage over the debuff's own length.</summary>
	private DeadlockStatusSpec Scorch
	{
		get
		{
			var over = MathF.Max( Property( "DebuffDuration", 7f ), 0.1f );
			return new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = over,
				DamagePerSecond = Scaled( "ScorchDamage", Property( "ScorchDamage" ) ) / over,
				TickInterval = 1f,
			};
		}
	}
}

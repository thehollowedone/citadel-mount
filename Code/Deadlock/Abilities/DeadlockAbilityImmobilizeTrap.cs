using System;

namespace Deadlock;

/// <summary>
/// Orion's Immobilize Trap (ability_immobilize_trap): a trap thrown at the game's own projectile speed (1600) and up
/// speed (100) that sticks where it lands, arms after ArmTime (2) wearing its arming particle, and stands Lifetime
/// (22) against the first enemy to come within Radius (6.5m). The catch takes Damage (25), holds it TetherDuration
/// (2.25) and slows it SlowPercent (24), wearing the glitch modifier's own particle and the trap's burst effects. The
/// trap's bullet-armor shred and its charged-shot synergy ride stats this package's statuses don't reach.
/// </summary>
public sealed class DeadlockAbilityImmobilizeTrap : DeadlockAbilityProjectile
{
	private float arming;
	private bool armed;

	public DeadlockAbilityImmobilizeTrap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Immobilize Trap";

	protected override bool Sticks => true;

	// The trap doesn't burn a fuse: it stands its lifetime and bursts on the first enemy in reach.
	protected override float FuseTime => Property( "Lifetime", 22f );

	protected override string ThrowParticle => Slot.CastParticle ?? base.ThrowParticle;

	public override bool Cast( SceneTraceResult aim )
	{
		arming = Property( "ArmTime", 2f );
		armed = false;
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		return base.Cast( aim );
	}

	public override void Tick( float dt )
	{
		if ( Stuck && !armed )
		{
			arming -= dt;
			if ( arming <= 0f )
			{
				armed = true;
				Play( Slot.Data?.GetStringProperty( "m_ArmedParticle" ), projectile.WorldPosition, Rotation.Identity, false );
				PlaySound( Slot.Data?.GetStringProperty( "m_strArmedSound" ), projectile.WorldPosition );
			}
		}

		if ( armed )
		{
			if ( AimedUnit( projectile.WorldPosition, Radius ) is { } caught )
			{
				Detonate( default, caught.WorldPosition );
				return;
			}
		}

		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ) ?? Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ), at );
		PlaySound( Slot.Data?.GetStringProperty( "m_strImmobilizeTargetSound" ), at );
		DamageArea( at, Radius, Property( "Damage", 25f ), status: Catch );
		Finish();
	}

	private float Radius => Property( "Radius", 6.5f * DeadlockHeroData.UnitsPerMeter );

	private DeadlockStatusSpec Catch => new()
	{
		Attacker = Hero.GameObject,
		Name = GlitchModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "TetherDuration", 2.25f ),
		Stunned = true,
		SlowPercent = Property( "SlowPercent" ),
		Particle = GlitchModifier?.GetStringProperty( "m_DebuffParticle" ),
	};

	private KVObject GlitchModifier => Slot.Data?.GetSubCollection( "m_GlitchModifier" );
}

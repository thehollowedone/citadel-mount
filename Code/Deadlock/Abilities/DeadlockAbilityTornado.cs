using System;

namespace Deadlock;

/// <summary>
/// Mirage's Tornado (mirage_tornado): a dust devil that rolls TornadoSpeed (24 m/s) along the aim for the cast's
/// AbilityCastRange (20m), stinging everything in Radius (4m) around it every TickRate (0.25) for Damage (65,
/// spirit-scaled) and slowing it by SlowPercent (24) for SlowDuration (3), wearing the tornado aura's own particle
/// and end sound. The lift it gives (LiftHeight 3m, EnemyLiftDuration 0.2) and the whirlwind evasion it leaves
/// (WhirlwindEvasionChance 30 for WhirlwindDuration 4) need states this package's status host doesn't carry.
/// </summary>
public sealed class DeadlockAbilityTornado : DeadlockAbilityProjectile
{
	private float tickCarry;

	public DeadlockAbilityTornado( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Tornado";

	// The devil rolls over whatever it crosses rather than bursting on it.
	protected override bool PassThroughWorld => true;

	protected override bool DetonatesOnUnit => false;

	protected override float ThrowSpeed => Property( "TornadoSpeed", 24f * DeadlockHeroData.UnitsPerMeter );

	protected override float ThrowGravityScale => 0f;

	protected override float LifeTime
		=> Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter ) / MathF.Max( ThrowSpeed, 1f );

	protected override string ThrowParticle
		=> Slot.Data?.GetSubCollection( "m_TornadoAura" )?.GetStringProperty( "m_strParticleEffect" );

	public override void Tick( float dt )
	{
		base.Tick( dt );
		if ( !projectile.IsValid() ) return;

		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		tickCarry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );

		DamageArea( projectile.WorldPosition, Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ), status: SlowAtRank() );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		PlaySound( Slot.Data?.GetSubCollection( "m_TornadoAura" )?.GetStringProperty( "m_sExpiredSound" ), at );
		Finish();
	}
}

using System;

namespace Deadlock;

/// <summary>
/// Lash's Ground Strike (citadel_ability_lash_down_strike): a stomp that launches the grounded hero up at the
/// game's StrikeVelocity (50m/s) after its own cast delay, or waits out an air cast, then lands the game's stomp:
/// StompDamage (60, spirit-scaled) plus StompDamagePerMeterPrimary (5.5, spirit-scaled) a meter of fall, up to
/// StompDamagePrimaryRange (25m), on everything in Radius (10m), wearing the game's impact particle and sounds.
/// The game also flings its victims upward; nothing here can launch an NPC yet.
/// </summary>
public sealed class DeadlockAbilityDownStrike : DeadlockAbility
{
	private float pending;
	private bool airborne;
	private float peak;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityDownStrike( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "StompDamage" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 0.15f );
		airborne = !Hero.Controller.IsOnGround;
		peak = Hero.WorldPosition.z;
		trail = Play( TrailParticle, Hero.WorldPosition, Hero.WorldRotation, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		// The game winds the stomp up for its own cast delay before the launch.
		if ( pending > 0f )
		{
			pending -= dt;
			if ( pending > 0f ) return;

			if ( !airborne )
			{
				// The ground cast flings the hero straight up; the stomp lands where the fall does.
				Hero.Launch( Vector3.Zero, Property( "StrikeVelocity", 50f * DeadlockHeroData.UnitsPerMeter ) );
				airborne = true;
			}
			return;
		}

		peak = MathF.Max( peak, Hero.WorldPosition.z );
		if ( !Hero.Controller.IsOnGround )
			return;

		Impact();
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	private void Impact()
	{
		DeadlockHero.StopEffect( ref trail );

		var at = Hero.WorldPosition;
		Play( ImpactParticle, at, Rotation.Identity, false );
		PlaySound( ExplosionSound, at );

		// The game pays by the meter of fall, up to its own primary range of it (the VData keeps that range
		// in meters, "25m", which the property reader hands back in game units).
		var fall = MathF.Max( peak - at.z, 0f ) / DeadlockHeroData.UnitsPerMeter;
		var cap = Property( "StompDamagePrimaryRange" ) / DeadlockHeroData.UnitsPerMeter;
		if ( cap <= 0f ) cap = 25f;
		var damage = Scaled( "StompDamage", Property( "StompDamage" ) )
			+ Scaled( "StompDamagePerMeterPrimary", Property( "StompDamagePerMeterPrimary" ) )
				* MathF.Min( fall, cap );
		DamageArea( at, Property( "Radius", 10f * DeadlockHeroData.UnitsPerMeter ), damage );
		Finish();
	}

	private string TrailParticle => Slot.Data?.GetStringProperty( "m_ChargingParticle" );

	private string ImpactParticle => Slot.Data?.GetStringProperty( "m_StompImpactParticle" );

	private string ExplosionSound => Slot.Data?.GetStringProperty( "m_StompExplosionSound" );
}

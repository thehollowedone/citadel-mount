using System;

namespace Deadlock;

/// <summary>
/// Yamato's Flying Strike (citadel_ability_flying_strike): the caster flies to the unit it aimed at, within
/// AbilityCastRange (23m), at m_flGrappleSpeed (2000) under the game's flying and grapple loops, and strikes it on
/// arrival: Damage (spirit-scaled) out to a body's reach and SlowPercent (40) for SlowDuration (2.5), wearing the
/// game's impact and slash particles and its hit sounds. The strike is one hit on what the cast landed on rather
/// than the game's 20 degree cone, and the alt-cast grapple to allies rides a second cast this slot doesn't have.
/// </summary>
public sealed class DeadlockAbilityFlyingStrike : DeadlockAbility
{
	public override bool ClaimsMovement => true;

	private Vector3 destination;
	private GameObject target;
	private float left;
	private float speed;
	private DeadlockSoundVoice flight;
	private DeadlockSoundVoice grapple;

	public DeadlockAbilityFlyingStrike( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( across.Length < 16f || across.Length > Property( "AbilityCastRange", 23f * DeadlockHeroData.UnitsPerMeter ) + 64f )
			return false;

		destination = aim.EndPosition;
		target = aim.GameObject.IsValid() ? aim.GameObject : null;
		speed = DataFloat( "m_flGrappleSpeed", 2000f );
		left = 2f;
		flight = Loop( Slot.Data?.GetStringProperty( "m_strFlyingLoop" ) );
		grapple = Loop( Slot.Data?.GetStringProperty( "m_strGrappleLoop" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strStartFlyingToTarget" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		left -= dt;
		var controller = Hero.Controller;
		var at = target.IsValid() && target.Active ? target.WorldPosition : destination;
		var across = at - Hero.WorldPosition;
		var flat = across.WithZ( 0f );

		// The flight holds its altitude and drives at the strike point; it gives up when it is close enough or out
		// of time rather than hanging in the air.
		controller.Velocity = flat.Normal * MathF.Min( speed, flat.Length / MathF.Max( dt, 0.001f ) );
		controller.Move();

		if ( flat.Length > DataFloat( "m_flFlyingCloseEnoughToTarget", 100f ) && left > 0f ) return;

		Strike();
		Finish();
	}

	private void Strike()
	{
		var radius = Hero.Radius + 32f;
		var status = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 2.5f ),
			SlowPercent = Property( "SlowPercent", 40f ),
		};

		Play( Slot.Data?.GetStringProperty( "m_SlashParticle" ), Hero.WorldPosition, Hero.WorldRotation, false );
		Play( Slot.ImpactParticle, Hero.WorldPosition, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strGrappleHitTarget" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );

		var damage = Scaled( "Damage", Property( "Damage" ) );
		if ( damage > 0f )
			DamageArea( Hero.WorldPosition, radius, damage, 0f, status );
		else
			StatusArea( Hero.WorldPosition, radius, status );
	}

	public override void End()
	{
		target = null;
		left = 0f;
	}

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}

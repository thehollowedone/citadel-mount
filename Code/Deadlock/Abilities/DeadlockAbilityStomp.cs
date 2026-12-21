using System;

namespace Deadlock;

/// <summary>
/// Dynamo's Stomp (citadel_ability_stomp): a wave that runs StompRange (16m) along the aim, StompWidth (5.5m) wide,
/// after the game's AbilityCastDelay (0.42), hitting what it rolls over for Damage (115, spirit-scaled). The game
/// also lifts and carries its caster along the wave (TossSpeed 450, ClimbHeight 1m); the hero stays where it stands.
/// </summary>
public sealed class DeadlockAbilityStomp : DeadlockAbility
{
	private float delay;
	private Vector3 direction;

	public DeadlockAbilityStomp( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "StompRange" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		delay = Property( "AbilityCastDelay", 0.42f );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		delay -= dt;
		if ( delay > 0f ) return;

		var from = Hero.WorldPosition;
		var end = from + direction * Property( "StompRange", 16f * DeadlockHeroData.UnitsPerMeter );
		var width = Property( "StompWidth", 5.5f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius;

		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), from );
		Play( Slot.ImpactParticle, from, Rotation.LookAt( direction ), false );
		DamageLine( from, end, width, Scaled( "Damage", Property( "Damage" ) ) );
		Finish();
	}
}

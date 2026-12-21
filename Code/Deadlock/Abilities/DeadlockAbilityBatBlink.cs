using System;

namespace Deadlock;

/// <summary>
/// The Vampirebat's Bat Blink (ability_vampirebat_batblink): a blink to the aimed point, no further than
/// AbilityCastRange (9m) and never into what the hero wouldn't fit against, wearing the game's flash where it left
/// and its end effect where it arrives. The hero leaves at ExitVelocity (5m) along the blink and rises at
/// EndJumpVelocity (200). The game lets one recast fire inside RecastWindow (4) and leaves a short buff behind it;
/// nothing here reads the hero's buttons, so the blink is the whole cast.
/// </summary>
public sealed class DeadlockAbilityBatBlink : DeadlockAbility
{
	public DeadlockAbilityBatBlink( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 9f * DeadlockHeroData.UnitsPerMeter );
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( range <= 0f || across.Length < 1f ) return false;

		var direction = across.Normal;
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ),
			new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.9f ) );
		var path = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + direction * MathF.Min( across.Length, range ) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		var from = Hero.WorldPosition;
		var landing = path.Hit ? path.EndPosition - direction * (Hero.Radius + 2f) : path.EndPosition;
		if ( (landing - from).Length < 16f ) return false;

		Play( Slot.Data?.GetStringProperty( "m_BlinkStartParticle" ), from, Rotation.LookAt( direction ), false );
		Play( Slot.Data?.GetStringProperty( "m_BlinkTravelParticle" ), (from + landing) * 0.5f, Rotation.LookAt( direction ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_BlinkStartSound" ), from );

		Hero.WorldPosition = landing;
		Hero.Controller.Velocity = (landing - from).Normal * Property( "ExitVelocity", 5f * DeadlockHeroData.UnitsPerMeter )
			+ Vector3.Up * Property( "EndJumpVelocity", 200f );

		Play( Slot.Data?.GetStringProperty( "m_BlinkEndParticle" ), landing, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_BlinkEndSound" ), landing );
		PlaySound( Slot.Data?.GetStringProperty( "m_BlinkEndFinalSound" ), landing );
		Finish();
		return true;
	}
}

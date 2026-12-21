using System;

namespace Deadlock;

/// <summary>
/// Astro's Bounce Pad (ability_bounce_pad): the game's own pad model goes down PlaceDistance (200) ahead, on the
/// ground, and stands AbilityDuration (22) as a body that throws any hero standing on it up BounceVelocity (750)
/// stretched by UpFactor (1.2), wearing the pad's deployment and bounce effects. The pad's stomp on landing
/// (StompDamage) and the air-control buff it grants ride rules this package doesn't run, so the throw is what it
/// carries.
/// </summary>
public sealed class DeadlockAbilityBouncePad : DeadlockAbility
{
	public DeadlockAbilityBouncePad( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "BounceVelocity" ) <= 0f ) return false;

		var ahead = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward * Property( "PlaceDistance", 200f );
		var point = aim.EndPosition + Vector3.Up * 8f;
		if ( (point - Hero.WorldPosition).WithZ( 0f ).Length > Property( "PlaceDistance", 200f ) )
			point = Hero.WorldPosition + ahead;

		var ground = Hero.Scene.Trace.Ray( point + Vector3.Up * 96f, point - Vector3.Up * 2000f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		var at = ground.Hit ? ground.HitPosition + Vector3.Up * 4f : point;

		var deployment = Slot.Data?.GetSubCollection( "m_deploymentInfo" );
		var pad = new GameObject( true, "Bounce Pad" );
		pad.WorldPosition = at;
		pad.WorldRotation = Rotation.FromYaw( Hero.EyeAngles.yaw );

		var model = deployment?.GetStringProperty( "m_previewModel" );
		if ( !string.IsNullOrWhiteSpace( model ) )
		{
			var renderer = pad.Components.Create<ModelRenderer>();
			renderer.Model = Model.Load( DeadlockMounts.Path( model ) );
		}

		var body = pad.Components.Create<DeadlockBouncePad>();
		body.Owner = Hero;
		body.Radius = Property( "Radius", 9f * DeadlockHeroData.UnitsPerMeter );
		body.BounceSpeed = Property( "BounceVelocity", 750f );
		body.UpFactor = Property( "UpFactor", 1.2f );
		body.Lifetime = Slot.Duration;

		Play( Slot.Data?.GetStringProperty( "m_previewParticle" ), at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), at );
		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}

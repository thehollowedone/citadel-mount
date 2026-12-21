using System;

namespace Deadlock;

/// <summary>
/// Wraith's Project Mind (citadel_ability_projectmind): the mind is sent to the aimed point, within AbilityCastRange
/// (25m), after the game's AbilityCastDelay (1), wearing the deployment's own particle and sound, and the hero
/// follows it there. The game leaves the mind standing at the point and returns the hero to it on the recast; nothing
/// here reads a recast, so the deploy and the return are the one cast and the hero arrives at once.
/// </summary>
public sealed class DeadlockAbilityProjectMind : DeadlockAbility
{
	private Vector3 at;
	private float delay;
	private bool placed;
	private DeadlockParticleEffect deploy;

	public DeadlockAbilityProjectMind( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 25f * DeadlockHeroData.UnitsPerMeter );
		var across = aim.EndPosition - Hero.WorldPosition;
		if ( across.Length < 1f ) return false;

		at = across.Length > range ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		at = Ground( at );

		delay = Property( "AbilityCastDelay", 1f );
		placed = true;
		deploy = Play( DeployParticle, at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !placed ) return;

		delay -= dt;
		if ( delay > 0f ) return;

		placed = false;
		DeadlockHero.StopEffect( ref deploy );
		Play( DeployParticle, Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		Play( DeployParticle, at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		Hero.WorldPosition = at;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();
		Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref deploy );
		placed = false;
	}

	// The point settles on the ground under it, the way the game's deployment traces down.
	private Vector3 Ground( Vector3 point )
	{
		var trace = Hero.Scene.Trace.Ray( point + Vector3.Up * 64f, point - Vector3.Up * 2000f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		return trace.Hit ? trace.HitPosition + Vector3.Up * 8f : point;
	}

	private string DeployParticle => Slot.Data?.GetSubCollection( "m_deploymentInfo" )?.GetStringProperty( "m_previewParticle" );
}

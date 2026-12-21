using System;

namespace Deadlock;

/// <summary>
/// Swan's Jeté (ability_swan_leap): the hero leaves in the aimed direction at JumpSpeed (20m a second) raised JumpPitch
/// (30 degrees, which the entry writes as -30 in the game's downward-positive pitch) over the ground, or straight up
/// when the aim is under the hero's own feet. The entry's BuffDuration (7) belongs to m_BuffModifier, a bare modifier
/// with no numbers on it, so nothing rides the launch here.
/// </summary>
public sealed class DeadlockAbilitySwanLeap : DeadlockAbility
{
	public DeadlockAbilitySwanLeap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var speed = Property( "JumpSpeed" );
		if ( speed <= 0f ) return false;

		var pitch = MathF.Abs( Property( "JumpPitch", -30f ) ) * (MathF.PI / 180f);
		var flat = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var heading = flat.Length > 64f ? flat.Normal : Vector3.Zero;
		var across = heading * (speed * MathF.Cos( pitch ));

		Hero.Launch( across, speed * MathF.Sin( pitch ) );
		Play( Slot.CastParticle, Hero.WorldPosition, Rotation.LookAt( heading == Vector3.Zero ? Vector3.Forward : heading ), false );
		Hero.Trigger( Slot.CastAction );
		Finish();
		return true;
	}
}

using System;

namespace Deadlock;

/// <summary>
/// Lash's Grapple (citadel_ability_lash): the whip takes the aimed unit or point within AbilityCastRange (30m) and pulls
/// the caster to it at the game's m_flDashSpeed (1200), then throws him on with JumpVelocity (20m), wearing the game's
/// whip particle and its cast and target cues. The game's air control while the whip is out rides a movement modifier
/// this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityGrapple : DeadlockAbility
{
	public override bool ClaimsMovement => true;

	private Vector3 hold;
	private float speed;
	private bool pulled;
	private DeadlockParticleEffect whip;

	public DeadlockAbilityGrapple( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a unit, but the whip takes the aimed point as well and swings the caster to it: no body to
	// require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var reach = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		if ( across.Length < 16f || across.Length > reach + 64f ) return false;

		hold = aim.EndPosition;
		speed = DataFloat( "m_flDashSpeed", 1200f );
		pulled = false;

		whip = Play( Slot.Data?.GetStringProperty( "m_LashParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strVictimCastSound" ), hold );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		var controller = Hero.Controller;
		if ( !pulled )
		{
			var across = (hold - Hero.WorldPosition).WithZ( 0f );
			var flat = across.WithZ( 0f );
			if ( flat.Length > 48f )
			{
				var along = flat.Normal * MathF.Min( speed, flat.Length / MathF.Max( dt, 0.001f ) );
				controller.Velocity = along.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z );
				controller.Move();
				return;
			}

			// The whip has reeled him in: the game throws him up off it.
			pulled = true;
			DeadlockHero.StopEffect( ref whip );
			controller.Velocity = Vector3.Zero;
			Hero.Launch( Vector3.Zero, Property( "JumpVelocity", 20f * DeadlockHeroData.UnitsPerMeter ) );
			return;
		}

		if ( controller.IsOnGround ) Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref whip );

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}

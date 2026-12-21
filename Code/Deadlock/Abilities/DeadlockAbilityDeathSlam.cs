using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Lash's Death Slam (citadel_ability_lash_ultimate): the grab holds the hero for the game's AbilityCastDelay (0.3)
/// and AbilityChannelTime (2.3s) - the time the game spends lifting what its LockonConeAngle (40) caught within
/// AbilityCastRange (20m) - then slams down ThrowDistance (14m) along the aim for ImpactDamage (105, spirit-scaled)
/// in ImpactRadius (6m), slowing what it lands on by SlowPercent (40) for SlowDuration (4), and stunning it for
/// StunDuration (0 at rank one, 1.2 from tier three).
/// <para>
/// The caught bodies ride the game's own timed lift while the grab holds them: up at UpBoostSpeed (400 u/s) for
/// BoostTime (1.0), stopping once they have climbed LiftHeight (6m) above where the grab took them, then standing
/// still for HangTime (0.6) and past it until the slam - the channel (2.3) outlasts the hang, and the grabbed body
/// hangs rather than being punched up and dropped. At the slam the bodies still held are thrown at the impact point
/// at SlamSpeed (1600) so they land with it. A lane trooper rides the same lift on the carry, its brain held while
/// it is off the ground.
/// </para>
/// </summary>
public sealed class DeadlockAbilityDeathSlam : DeadlockAbility
{
	private float windup;
	private float liftTime;
	private bool winding;
	private Vector3 impact;
	private readonly List<(GameObject Body, float From)> held = [];

	public DeadlockAbilityDeathSlam( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names an enemy hero, but the slam lands on the aimed ground and takes what it catches: no body to
	// require.
	internal override bool TargetsUnit => false;

	// The hero hangs through the lift.
	public override bool ClaimsMovement => winding;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "ImpactDamage" ) <= 0f || Property( "ImpactRadius" ) <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var heading = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var reach = MathF.Min( Property( "ThrowDistance", 14f * DeadlockHeroData.UnitsPerMeter ), across.Length > 1f ? across.Length : 0f );
		impact = Hero.WorldPosition + heading * reach;

		winding = true;
		liftTime = 0f;
		windup = Property( "AbilityCastDelay", 0.3f ) + Property( "AbilityChannelTime", 2.3f );
		Lift();
		Play( Slot.CastParticle, Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	// What the grab catches starts its climb here; the height it started from is what LiftHeight is measured over.
	private void Lift()
	{
		held.Clear();
		var caught = ConeTargets( Hero.EyeAngles.yaw, Property( "LockonConeAngle", 40f ),
			Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter ),
			Math.Max( 0, (int)Property( "AbilityUnitTargetLimit", 6f ) ) );

		foreach ( var victim in caught )
			if ( Toss( victim, Vector3.Up * Property( "UpBoostSpeed", 400f ) ) )
				held.Add( (victim, victim.WorldPosition.z) );
	}

	public override void Tick( float dt )
	{
		if ( !winding ) return;

		windup -= dt;
		CarryLift( dt );
		if ( windup > 0f ) return;
		winding = false;

		Throw();

		var slow = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "SlowDuration", 4f ),
			SlowPercent = Property( "SlowPercent", 40f ),
		};

		Play( Slot.ImpactParticle, impact, Rotation.Identity, false );
		DamageArea( impact, Property( "ImpactRadius", 6f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "ImpactDamage", Property( "ImpactDamage" ) ), status: slow );
		if ( Property( "StunDuration" ) > 0f )
			StatusArea( impact, Property( "ImpactRadius", 6f * DeadlockHeroData.UnitsPerMeter ), StunAtRank() );
		Finish();
	}

	// The lift, re-issued every update because nothing else holds a body up: the boost runs at UpBoostSpeed for
	// BoostTime and stops at LiftHeight, and what it has raised is held still from there - the game's hang, which
	// its grab keeps until the slam.
	private void CarryLift( float dt )
	{
		liftTime += dt;
		var speed = Property( "UpBoostSpeed", 400f );
		var height = Property( "LiftHeight", 6f * DeadlockHeroData.UnitsPerMeter );
		var boosting = liftTime < Property( "BoostTime", 1f );

		foreach ( var (body, from) in held )
		{
			if ( !body.IsValid() || !body.Active ) continue;
			var rise = boosting && body.WorldPosition.z - from < height;
			Toss( body, rise ? Vector3.Up * speed : Vector3.Zero );
		}
	}

	// The held bodies come down where the slam lands: thrown at the impact point at the game's slam speed.
	private void Throw()
	{
		var speed = Property( "SlamSpeed", 1600f );
		foreach ( var (body, _) in held )
		{
			if ( !body.IsValid() || !body.Active ) continue;
			var across = (impact - body.WorldPosition).WithZ( 0f );
			if ( across.Length < 1f ) continue;
			Toss( body, across.Normal * MathF.Max( speed, 1f ) );
		}
		held.Clear();
	}

	public override void End()
	{
		winding = false;
		held.Clear();
	}
}

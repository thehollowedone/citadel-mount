using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Fencer's Super Slash (ability_fencer_ultimate): the Fencer holds the blade for AbilityCastDelay (1.5) under the
/// game's hold effect and cast-delay loop, then drives DashRange (27m) along the aim at DashSpeed (10000) through
/// everything within DashRadius (7m), which takes ImpactDamage (70, spirit-scaled), and DelayedDamage (200, spirit-scaled)
/// DebuffDuration (1.8) after the dash. The game's camera sweep and its per-tile cleave ride shapes this package
/// doesn't carry, so the two cuts are what the slash leaves.
/// </summary>
public sealed class DeadlockAbilityFencerUltimate : DeadlockAbility
{
	private enum Phase { WindUp, Dash, Wait }

	private readonly List<GameObject> caught = [];
	private Phase phase;
	private Vector3 direction;
	private float left;
	private float wait;
	private DeadlockParticleEffect hold;

	public DeadlockAbilityFencerUltimate( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The hold and the dash drive the hero; the wait for the second cut lets him move again.
	public override bool ClaimsMovement => phase != Phase.Wait;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "ImpactDamage" ) <= 0f || Property( "DashRange" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
		phase = Phase.WindUp;
		left = Property( "AbilityCastDelay", 1.5f );
		wait = 0f;
		caught.Clear();

		hold = Play( Slot.Data?.GetStringProperty( "m_UltHoldEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		var controller = Hero.Controller;

		if ( phase == Phase.WindUp )
		{
			controller.Velocity = controller.Velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z );
			controller.Move();
			left -= dt;
			if ( left > 0f ) return;

			// The blade is up: the slash is the dash itself.
			phase = Phase.Dash;
			left = Property( "DashRange", 27f * DeadlockHeroData.UnitsPerMeter ) / MathF.Max( Property( "DashSpeed", 10000f ), 1f );
			DeadlockHero.StopEffect( ref hold );
			Play( Slot.Data?.GetStringProperty( "m_DashLineEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), false );
			// The blade's own swing rides the dash (m_DashSwingEffect, melee_swing.vpcf).
			Play( Slot.Data?.GetStringProperty( "m_DashSwingEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), false );
			return;
		}

		if ( phase == Phase.Dash )
		{
			left -= dt;
			var from = Hero.WorldPosition;
			var to = from + direction * (Property( "DashSpeed", 10000f ) * dt);
			var wall = Hero.Scene.Trace.Ray( from + Vector3.Up * 32f, to + Vector3.Up * 32f )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();

			Hold( from, wall.Hit ? wall.EndPosition : to );
			controller.Velocity = direction * Property( "DashSpeed", 10000f );
			controller.Move();

			if ( left > 0f && !(wall.Hit && MathF.Abs( wall.Normal.z ) < 0.7f) ) return;

			phase = Phase.Wait;
			wait = Property( "DebuffDuration", 1.8f );
			PlaySound( Slot.Data?.GetStringProperty( "m_strDashHitEnemy" ) );
		}
	}

	// The wait runs here, not in Move: the cast stops claiming the hero's movement at the dash's end, and a cast
	// that stops claiming it stops hearing Move.
	public override void Tick( float dt )
	{
		if ( phase != Phase.Wait ) return;

		wait -= dt;
		if ( wait > 0f ) return;

		// The slash's second cut.
		var damage = Scaled( "DelayedDamage", Property( "DelayedDamage" ) );
		Play( Slot.Data?.GetStringProperty( "m_TargetPreviewParticle" ), Hero.WorldPosition, Rotation.LookAt( direction ), false );
		if ( damage > 0f )
			DamageArea( Hero.WorldPosition, Property( "DashRadius", 7f * DeadlockHeroData.UnitsPerMeter ), damage );
		Finish();
	}

	/// <summary>Takes the enemies the dash sweeps, once each, at the impact damage.</summary>
	private void Hold( Vector3 from, Vector3 to )
	{
		var radius = Property( "DashRadius", 7f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius;
		var damage = Scaled( "ImpactDamage", Property( "ImpactDamage" ) );
		foreach ( var unit in Hero.Scene.FindInPhysics(
			new BBox( Vector3.Min( from, to ) - Vector3.One * (radius + 64f), Vector3.Max( from, to ) + Vector3.One * (radius + 64f) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) || caught.Contains( unit ) ) continue;
			if ( SegmentDistance( unit.WorldPosition + Vector3.Up * 32f, from, to ) > radius ) continue;

			caught.Add( unit );
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref hold );
}

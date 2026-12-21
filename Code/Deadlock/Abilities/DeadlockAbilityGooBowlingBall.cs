using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Viscous' Goo Ball (viscous_goo_bowling_ball): the hero rolls as a ball for AbilityDuration (11) after the game's
/// spin-up (AbilityCastDelay 0.55), steered by the look at MoveSpeedMax (7m a second) and wearing the rolling
/// modifier's own trail and direction particles. Every body it rolls over takes Damage (110, spirit-scaled) once and
/// is stunned StunDuration (0.5). The rolling modifier carries its TechResist and BulletResist (35 each) for as long
/// as it rolls. The game bounces the ball off walls at m_flElasticity and lets the roll jump; the wall and the jump
/// ride movement rules this cast doesn't carry, and each victim takes the hit once per roll rather than on every
/// contact.
/// </summary>
public sealed class DeadlockAbilityGooBowlingBall : DeadlockAbility
{
	private float spin;
	private float left;
	private float tickCarry;
	private bool rolling;
	private DeadlockParticleEffect trail;
	private readonly HashSet<GameObject> struck = [];

	public DeadlockAbilityGooBowlingBall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The roll owns the hero's movement from the cast on, so the framework hands it over before the spin-up ends.
	public override bool ClaimsMovement => true;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "Damage" ) <= 0f ) return false;

		spin = Property( "AbilityCastDelay", 0.55f );
		left = Slot.Duration;
		tickCarry = 0f;
		rolling = false;
		struck.Clear();
		Play( Slot.Data?.GetStringProperty( "m_TransformStartFx" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( !rolling )
		{
			spin -= dt;
			if ( spin > 0f ) return;

			rolling = true;
			trail = Play( Slot.Data?.GetSubCollection( "m_RollingModifier" )?.GetStringProperty( "m_TrailParticle" ),
				Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
			Loop( Slot.Data?.GetStringProperty( "m_BallLoopSound" ) );
			DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Data?.GetSubCollection( "m_RollingModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
				Duration = left,
				TechResistPercent = Property( "TechResist", 35f ),
				BulletDamageTakenPercent = -Property( "BulletResist", 35f ),
			} );
		}

		left -= dt;
		if ( left <= 0f )
		{
			Burst();
			return;
		}

		var controller = Hero.Controller;
		var direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var speed = Property( "MoveSpeedMax", 7f * DeadlockHeroData.UnitsPerMeter );
		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		tickCarry -= dt;
		if ( tickCarry > 0f ) return;
		tickCarry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
		RollOver();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref trail );
		struck.Clear();
		rolling = false;
	}

	/// <summary>Whatever the ball rolled over this tick that it hasn't hit yet.</summary>
	private void RollOver()
	{
		var reach = Property( "BallHitRadius", 1.8f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		var damage = Scaled( "Damage", Property( "Damage", 110f ) );
		var knock = Property( "KnockForce" );

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, reach ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( unit ) ) continue;
			if ( !struck.Add( unit ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			PlaySound( Slot.Data?.GetStringProperty( "m_PlayerImpactSound" ), unit.WorldPosition );

			DeadlockStatus.Apply( unit, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = Property( "StunDuration", 0.5f ),
				Stunned = true,
			} );

			var away = (unit.WorldPosition - Hero.WorldPosition).WithZ( 0f );
			if ( knock > 0f && away.Length > 1f )
				Toss( unit, away.Normal * knock + Vector3.Up * knock * 0.25f );
		}
	}

	private void Burst()
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplodeFX" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_WallImpactSound" ) );
		Finish();
	}
}

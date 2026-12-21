using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// A cast that carries the hero forward: it runs along the hero's facing for the cast's own time, hitting every
/// unit it passes within its radius once, and stops at the first wall. The casts that use it (the goat flip, the
/// kickflip) set the speed, the time and the reach from their own VData; a hop leaves the ground with the lift they
/// give it and the rush is steered by where the hero looks, no harder than their turn rate allows.
/// </summary>
public abstract class DeadlockAbilityRush : DeadlockAbility
{
	public override bool ClaimsMovement => left > 0f;

	private Vector3 direction;
	private float left;
	private float speed;
	private bool lifted;
	private readonly List<GameObject> struck = [];

	protected DeadlockAbilityRush( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	/// <summary>Units a second the rush carries the hero (the goat flip's ChargeSpeed, the kickflip's own leap).</summary>
	protected abstract float RushSpeed { get; }

	/// <summary>Seconds the rush carries the hero.</summary>
	protected abstract float RushTime { get; }

	/// <summary>How near a unit has to be to the rush to take its hit.</summary>
	protected abstract float RushRadius { get; }

	/// <summary>What a unit the rush passes takes.</summary>
	protected virtual float RushDamage => 0f;

	/// <summary>What the rush leaves on a unit it passes.</summary>
	protected virtual DeadlockStatusSpec RushStatus => null;

	/// <summary>A second status the rush leaves on a unit with a length of its own (the kickflip's disarm).</summary>
	protected virtual DeadlockStatusSpec RushExtraStatus => null;

	/// <summary>Upward speed the rush leaves the ground with, zero staying on it.</summary>
	protected virtual float RushLift => 0f;

	/// <summary>Degrees a second the rush turns toward the hero's look (the game's CameraTurnRateMax); zero keeps the cast's heading.</summary>
	protected virtual float RushTurnRate => 0f;

	/// <summary>The rush's own start, once <see cref="DeadlockAbility.Cast"/> has taken the aim. False refuses the cast.</summary>
	protected virtual bool Begin() => true;

	/// <summary>Whether the rush's hit needs the unit in front of it (a kick) or anywhere beside it (a spin).</summary>
	protected virtual bool ForwardOnly => false;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( RushSpeed <= 0f || RushTime <= 0f || !Begin() ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		speed = RushSpeed;
		left = RushTime;
		lifted = false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( left <= 0f ) return;

		var controller = Hero.Controller;
		left -= dt;
		if ( RushTurnRate > 0f )
		{
			var wish = Hero.EyeAngles.yaw;
			var from = DeadlockHero.YawOf( direction );
			direction = Rotation.FromYaw( from + Math.Clamp( MathX.DeltaDegrees( from, wish ), -RushTurnRate * dt, RushTurnRate * dt ) ).Forward;
		}

		var velocity = direction * speed;
		if ( RushLift > 0f && !lifted && controller.IsOnGround )
		{
			lifted = true;
			Hero.Launch( velocity, RushLift );
		}
		else
		{
			// The rush holds the ground it runs on; through the air it falls.
			velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
			controller.Velocity = velocity;
			controller.Move();
		}

		Strike();
		if ( left <= 0f || WallAhead( speed * dt ) )
			left = 0f;
	}

	public override void Tick( float dt )
	{
		if ( left <= 0f )
			Finish();
	}

	/// <summary>Hits everything the rush carries into reach, each unit once for the whole rush.</summary>
	private void Strike()
	{
		if ( RushDamage <= 0f && RushStatus is null && RushExtraStatus is null ) return;

		var facing = DeadlockHero.YawOf( direction );
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, RushRadius + 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) || struck.Contains( target ) ) continue;

			var toVictim = (target.WorldPosition - Hero.WorldPosition).WithZ( 0f );
			if ( toVictim.Length > RushRadius + Hero.Radius ) continue;
			if ( ForwardOnly && MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toVictim ), facing ) ) > 90f ) continue;

			struck.Add( target );
			if ( RushDamage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = RushDamage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				victim.OnDamage( hit );
			}
			DeadlockStatus.Apply( target, RushStatus );
			DeadlockStatus.Apply( target, RushExtraStatus );
			Play( Slot.ImpactParticle, target.WorldPosition + Vector3.Up * 32f, Rotation.LookAt( direction ), false );
		}
	}

	/// <summary>The first wall in the rush's path: true ends it there.</summary>
	private bool WallAhead( float step )
	{
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ), new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.8f ) );
		var trace = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + direction * (step + 8f) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		// A slope the controller will step up isn't a wall to stop at.
		return trace.Hit && !trace.StartedSolid && trace.GameObject.IsValid() && MathF.Abs( trace.Normal.z ) <= 0.7f;
	}

	public override void End() => left = 0f;
}

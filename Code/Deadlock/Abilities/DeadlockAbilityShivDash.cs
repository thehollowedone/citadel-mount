using System;

namespace Deadlock;

/// <summary>
/// Shiv's Slice and Dice (citadel_ability_shiv_dash): a dash at DashSpeed (2400) along the hero's look for DashRange
/// (12m) that cuts the first enemy it passes for ImpactDamage (75, spirit-scaled) within DashRadius (2.5m). The
/// game's tech-armor shred on the victim rides a resist stat this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityShivDash : DeadlockAbility
{
	private Vector3 direction;
	private float left;
	private bool cut;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityShivDash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => left > 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DashSpeed" ) <= 0f || Property( "DashRange" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = Property( "DashRange" );
		cut = false;
		trail = Play( Slot.Data?.GetSubCollection( "m_DashModifier" )?.GetStringProperty( "m_DashTrailParticle" ),
			Hero.WorldPosition, Rotation.LookAt( direction ), true );
		// The blade's own swing rides the dash (m_DashSwingEffect, melee_swing.vpcf).
		Play( Slot.Data?.GetStringProperty( "m_DashSwingEffect" ), Hero.WorldPosition, Rotation.LookAt( direction ), false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( left <= 0f ) return;
		var controller = Hero.Controller;
		var speed = Property( "DashSpeed", 2400f );
		var step = MathF.Min( speed * dt, left );
		left -= step;

		// A held stun ends the dash where it is.
		if ( DeadlockStatus.IsHeld( Hero.GameObject ) )
			left = 0f;

		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		Cut();
		if ( WallAhead( step ) )
			left = 0f;
	}

	public override void Tick( float dt )
	{
		if ( left <= 0f ) Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	// The dash cuts the first enemy it reaches, once, and pushes on through.
	private void Cut()
	{
		if ( cut ) return;
		var reach = Property( "DashRadius", 2.5f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		var center = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.5f);

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, reach ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			cut = true;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = Scaled( "ImpactDamage", Property( "ImpactDamage" ) ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			Play( Slot.ImpactParticle, target.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
			return;
		}
	}

	private bool WallAhead( float step )
	{
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ), new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.8f ) );
		var trace = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + direction * (step + 8f) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		return trace.Hit && !trace.StartedSolid && trace.GameObject.IsValid() && MathF.Abs( trace.Normal.z ) <= 0.7f;
	}
}

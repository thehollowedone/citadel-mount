using System;

namespace Deadlock;

/// <summary>
/// Calico's Leaping Slash (ability_nano_dash): a dash at DashSpeed (2400) along the hero's look for the cast's
/// AbilityCastRange (9m) that cuts everything in SlashRadius (4m) at its end for ImpactDamage (10, spirit-scaled)
/// and heals the hero HealAmount (40) when the cut lands. The game's post-dash speed and its bounty ride movement
/// and reward rules this package doesn't run.
/// </summary>
public sealed class DeadlockAbilityNanoDash : DeadlockAbility
{
	private Vector3 direction;
	private float left;
	private DeadlockParticleEffect trail;

	public DeadlockAbilityNanoDash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a unit with an assist cone, but the dash runs along the hero's own facing: no body to require.
	internal override bool TargetsUnit => false;

	public override bool ClaimsMovement => left > 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DashSpeed" ) <= 0f || Property( "AbilityCastRange" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = Property( "AbilityCastRange", 9f * DeadlockHeroData.UnitsPerMeter );
		trail = Play( Slot.Data?.GetSubCollection( "m_DashModifier" )?.GetStringProperty( "m_DashTrailParticle" ),
			Hero.WorldPosition, Rotation.LookAt( direction ), true );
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

		if ( DeadlockStatus.IsHeld( Hero.GameObject ) )
			left = 0f;

		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		if ( left <= 0f || WallAhead( step ) )
		{
			left = 0f;
			Slash();
		}
	}

	public override void Tick( float dt )
	{
		if ( left <= 0f ) Finish();
	}

	public override void End() => DeadlockHero.StopEffect( ref trail );

	// The slash lands where the dash stops, ahead of the hero at the game's own offset.
	private void Slash()
	{
		var center = Hero.WorldPosition + direction * Property( "SlashForwardOffset", 1.5f * DeadlockHeroData.UnitsPerMeter )
			+ Vector3.Up * (Hero.StandingHeight * 0.5f);
		var damage = Scaled( "ImpactDamage", Property( "ImpactDamage" ) );
		var hitAny = false;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, Property( "SlashRadius", 4f * DeadlockHeroData.UnitsPerMeter ) ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			hitAny = true;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
		}

		Play( Slot.ImpactParticle, center, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strSlashImpactSound" ), center );
		if ( hitAny )
			Hero.Heal( Property( "HealAmount" ) );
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

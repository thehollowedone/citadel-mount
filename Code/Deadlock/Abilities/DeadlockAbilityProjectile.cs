using System;

namespace Deadlock;

/// <summary>
/// A thrown projectile, the shape of the grenade casts: it lobs at the game's own bullet speed and gravity
/// (m_mapWeaponInfos' primary) and bursts on the first thing it touches, or at its life's end. The flight is the
/// package's projectile primitive; the options below are the shapes the game names on other projectiles - its
/// PROJECTILE_PASS_THROUGH_WORLD bit, TrackingSpeed, the sticky bomb's FuseTime, the goo grenade's MaxBounces -
/// all off by default, for the future casts to set from their own VData.
/// </summary>
public abstract class DeadlockAbilityProjectile : DeadlockAbility
{
	// The throw and its tracer are the parts the cast tests read back out.
	protected GameObject projectile;
	protected DeadlockParticleEffect trail;
	private Vector3 velocity;
	private float radius;
	private float life;
	private GameObject homingTarget;
	private Vector3 homingPoint;
	private int bouncesLeft;
	private float fuseLeft;
	private bool stuck;

	protected DeadlockAbilityProjectile( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	/// <summary>The game's PROJECTILE_PASS_THROUGH_WORLD: the world can't stop the throw, only a unit or the life's end can.</summary>
	protected virtual bool PassThroughWorld => false;

	/// <summary>How fast the throw turns toward what the cast aimed at, degrees a second (the game's TrackingSpeed). Zero flies straight.</summary>
	protected virtual float HomingTurnRate => 0f;

	/// <summary>Attach to whatever it strikes and burst when the fuse runs out (the sticky bomb's attach), instead of bursting at once.</summary>
	protected virtual bool Sticks => false;

	/// <summary>Seconds attached before the burst (the sticky bomb's FuseTime).</summary>
	protected virtual float FuseTime => 0f;

	/// <summary>How many times the throw bounces off the world instead of bursting (the goo grenade's MaxBounces).</summary>
	protected virtual int MaxBounces => 0;

	/// <summary>The speed a bounce leaves at (the scrap grenade's BounceGrenadeSpeed); zero keeps the incoming speed.</summary>
	protected virtual float BounceSpeed => 0f;

	/// <summary>What the throw is called in the scene.</summary>
	protected virtual string ProjectileName => "Projectile";

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Damage <= 0f ) return false;

		// The throw is the game's own projectile: its speed, radius and gravity, from the ability's weapon infos.
		var info = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );
		var speed = MathF.Max( info?.GetFloatProperty( "m_flBulletSpeed", 1600f ) ?? 1600f, 100f );
		radius = MathF.Max( info?.GetFloatProperty( "m_flBulletRadius", 1.5f ) ?? 1.5f, 1f );

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var across = aim.EndPosition - from;
		if ( across.Length < 16f ) return false;

		projectile = new GameObject( true, ProjectileName );
		projectile.WorldPosition = from;
		velocity = across.Normal * speed;
		life = LifeTime;
		bouncesLeft = MaxBounces;
		fuseLeft = FuseTime;
		homingTarget = aim.GameObject.IsValid() ? aim.GameObject : null;
		homingPoint = aim.EndPosition;
		trail = Play( TracerParticle, from, Rotation.Identity, false, parent: projectile );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !projectile.IsValid() )
		{
			Finish();
			return;
		}

		// Attached to what it struck: ride the victim until the fuse. A body that dies under it takes the
		// throw with it (the parent's death destroys the projectile), a world attach sits out its fuse.
		if ( stuck )
		{
			fuseLeft -= dt;
			if ( fuseLeft > 0f )
				return;
			Detonate( projectile.WorldPosition );
			return;
		}

		life -= dt;
		var from = projectile.WorldPosition;
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * GravityScale * dt );
		Steer( from, dt );
		var to = from + velocity * dt;

		var trace = Hero.Scene.Trace.Ray( from, to ).Radius( radius )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		projectile.WorldPosition = trace.Hit ? trace.EndPosition : to;

		if ( trace.Hit )
		{
			if ( Sticks )
			{
				Attach( trace );
				return;
			}
			if ( UnitAt( trace ) is null )
			{
				if ( bouncesLeft > 0 )
				{
					bouncesLeft--;
					var reflected = velocity - 2f * Vector3.Dot( velocity, trace.Normal ) * trace.Normal;
					velocity = BounceSpeed > 0f ? reflected.Normal * BounceSpeed : reflected;
					return;
				}
				if ( PassThroughWorld && life > 0f && to.z > -500f )
					return;
			}
		}

		if ( !trace.Hit && life > 0f && to.z > -500f )
			return;

		Detonate( trace.Hit ? trace.EndPosition : to );
	}

	public override void End()
	{
		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;
		DeadlockHero.StopEffect( ref trail );
	}

	/// <summary>The burst: whatever the throw does where it lands.</summary>
	protected abstract void Detonate( Vector3 at );

	/// <summary>Turns the flight toward what the cast aimed at, no faster than the option allows.</summary>
	private void Steer( Vector3 from, float dt )
	{
		if ( HomingTurnRate <= 0f ) return;
		var toward = homingTarget.IsValid() ? homingTarget.WorldPosition : homingPoint;
		var want = toward - from;
		if ( want.Length < 1f ) return;

		var dir = velocity.Normal;
		want = want.Normal;
		var angle = MathF.Acos( Math.Clamp( Vector3.Dot( dir, want ), -1f, 1f ) );
		if ( angle < 0.001f ) return;

		var axis = Vector3.Cross( dir, want );
		if ( axis.Length < 0.001f ) return;

		var step = MathF.Min( angle, HomingTurnRate * dt * (MathF.PI / 180f) );
		velocity = Rotation.FromAxis( axis.Normal, step * 180f / MathF.PI ) * dir * velocity.Length;
	}

	private void Attach( SceneTraceResult trace )
	{
		stuck = true;
		velocity = Vector3.Zero;
		if ( trace.GameObject.IsValid() )
			projectile.SetParent( trace.GameObject, true );
	}

	/// <summary>Whether the trace struck a unit that can take the payload, as against the world.</summary>
	private static Component.IDamageable UnitAt( SceneTraceResult trace )
		=> trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;

	/// <summary>How long the throw lives before it gives up (and bursts where it is).</summary>
	protected virtual float LifeTime => 3f;

	private float GravityScale => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetFloatProperty( "m_flBulletGravityScale", 1f ) ?? 1f;

	private string TracerParticle => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_szBulletTravelTracerParticle" );
}

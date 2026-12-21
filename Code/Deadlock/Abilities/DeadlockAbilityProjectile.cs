using System;

namespace Deadlock;

/// <summary>
/// A thrown projectile, the shape of the grenade casts: it lobs at the game's own speed and gravity - the ability's
/// <c>m_mapProjectileInfos</c> primary when it names one (the sticky bomb, the flask), else its weapon infos' primary -
/// and bursts on the first thing it touches, or at its life's end. The options below are the shapes the game names on
/// other projectiles (TrackingSpeed, the sticky bomb's FuseTime, the goo grenade's MaxBounces), all off by default.
/// </summary>
public abstract class DeadlockAbilityProjectile : DeadlockAbility
{
	// The throw and its tracer are the parts the cast tests read back out.
	protected GameObject projectile;
	protected DeadlockParticleEffect trail;
	private Vector3 velocity;
	private float radius;
	private float worldRadius;
	private float life;
	private GameObject homingTarget;
	private Vector3 homingPoint;
	private int bouncesLeft;
	private float fuseLeft;
	private bool stuck;
	private DeadlockSoundVoice flight;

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

	/// <summary>
	/// One bounce off the world, as the throw carries on: what an entry's own skip art and bounce cue answer to
	/// (the goo ball's m_GooGrenadeSkipParticle, the scrap grenade's m_BounceSound).
	/// </summary>
	protected virtual void Bounced( Vector3 at ) { }

	/// <summary>The speed a bounce leaves at (the scrap grenade's BounceGrenadeSpeed); zero keeps the incoming speed.</summary>
	protected virtual float BounceSpeed => 0f;

	/// <summary>
	/// The velocity a bounce leaves at, the mirror of the incoming one: a throw that scatters its own ricochet turns it
	/// (the thumper's shell leaves within BounceRadians of the mirror).
	/// </summary>
	protected virtual Vector3 Scattered( Vector3 reflected, Vector3 normal ) => reflected;

	/// <summary>What the throw is called in the scene.</summary>
	protected virtual string ProjectileName => "Projectile";

	/// <summary>Whether the throw carries a payload at all. The lightning ball throws none, only its shock aura.</summary>
	protected virtual bool HasPayload => Slot.Damage > 0f;

	/// <summary>Whether touching a unit bursts the throw. The ball flies through what it passes instead.</summary>
	protected virtual bool DetonatesOnUnit => true;

	// The throw's numbers live on the ability's own projectile infos when it names one, falling back to the weapon
	// infos the grenade casts keep.
	private KVObject ProjectileInfo => Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" );

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );

	/// <summary>Flight speed, units a second (the projectile infos' m_flSpeed, else the weapon's m_flBulletSpeed).</summary>
	protected virtual float ThrowSpeed
		=> MathF.Max( ProjectileInfo?.GetFloatProperty( "m_flSpeed", 0f ) is { } speed && speed > 0f ? speed
			: WeaponInfo?.GetFloatProperty( "m_flBulletSpeed", 1600f ) ?? 1600f, 100f );

	/// <summary>Upward speed added to the lob (the flask's m_flUpSpeed). Zero keeps the aim as thrown.</summary>
	protected virtual float ThrowUpSpeed => ProjectileInfo?.GetFloatProperty( "m_flUpSpeed", 0f ) ?? 0f;

	/// <summary>
	/// Degrees the throw's own pitch is raised before it leaves (m_flVerticalAimBias: the ice grenade's 10, the
	/// dragonfire's 20, the sticky bomb's 0). The projectile infos' key wins where they carry it; a throw whose
	/// projectile infos leave it out reads the weapon infos' one, the way the spec and gravity do.
	/// </summary>
	protected virtual float VerticalAimBias
	{
		get
		{
			var info = ProjectileInfo;
			if ( info?.ContainsKey( "m_flVerticalAimBias" ) == true )
				return info.GetFloatProperty( "m_flVerticalAimBias", 0f );
			return WeaponInfo?.GetFloatProperty( "m_flVerticalAimBias", 0f ) ?? 0f;
		}
	}

	/// <summary>Gravity scale in flight (the projectile infos' m_flGravityScale, else the weapon's m_flBulletGravityScale).</summary>
	protected virtual float ThrowGravityScale
		=> ProjectileInfo is { } info ? info.GetFloatProperty( "m_flGravityScale", 1f )
			: WeaponInfo?.GetFloatProperty( "m_flBulletGravityScale", 1f ) ?? 1f;

	/// <summary>How far out the throw reaches units (m_flPhysicsRadius, else the weapon's m_flBulletRadius).</summary>
	protected virtual float ThrowRadius
		=> ProjectileInfo?.GetFloatProperty( "m_flPhysicsRadius", 0f ) is { } physics && physics > 0f ? physics
			: MathF.Max( WeaponInfo?.GetFloatProperty( "m_flBulletRadius", 1.5f ) ?? 1.5f, 1f );

	/// <summary>How far out the throw reaches the world (the weapon's m_flBulletRadiusVsWorld, the sleep dagger's 1.5
	/// against its 24.5 unit reach). Defaults to the unit reach, as the grenade casts throw.</summary>
	protected virtual float ThrowRadiusVsWorld
		=> WeaponInfo?.GetFloatProperty( "m_flBulletRadiusVsWorld", ThrowRadius ) ?? ThrowRadius;

	/// <summary>The throw's own flight sound: the projectile infos' m_LoopingSound, else the weapon infos' m_strBulletLoopingSound.</summary>
	protected virtual string FlightSound
		=> ProjectileInfo?.GetStringProperty( "m_LoopingSound" ) ?? WeaponInfo?.GetStringProperty( "m_strBulletLoopingSound" );

	/// <summary>The throw's own particle (the projectile infos' m_particle, else the weapon's travel tracer).</summary>
	protected virtual string ThrowParticle
	{
		get
		{
			var particle = ProjectileInfo?.GetStringProperty( "m_particle" );
			return string.IsNullOrWhiteSpace( particle ) ? WeaponInfo?.GetStringProperty( "m_szBulletTravelTracerParticle" ) : particle;
		}
	}

	public override bool Cast( SceneTraceResult aim )
	{
		if ( !HasPayload ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		// A throw the entry aims at a unit flies at that body: the sticky bomb latches on to what it was cast on,
		// not at the patch of ground the reticle happened to end on.
		var at = TargetedUnit.IsValid() ? TargetedUnit.WorldPosition : aim.EndPosition;
		var across = at - from;
		if ( across.Length < 16f ) return false;

		projectile = new GameObject( true, ProjectileName );
		projectile.WorldPosition = from;
		radius = ThrowRadius;
		worldRadius = ThrowRadiusVsWorld;
		// An up speed (the flask's m_flUpSpeed) throws along the aim's heading and lifts on its own; the rest
		// throw at what was aimed, its pitch raised by the infos' m_flVerticalAimBias, which puts the arc of a
		// grenade above the reticle.
		var up = ThrowUpSpeed;
		velocity = up != 0f && across.WithZ( 0f ).Length > 1f
			? across.WithZ( 0f ).Normal * ThrowSpeed + Vector3.Up * up
			: Pitched( across.Normal, VerticalAimBias ) * ThrowSpeed;
		life = LifeTime;
		bouncesLeft = MaxBounces;
		fuseLeft = FuseTime;
		homingTarget = TargetedUnit.IsValid() ? TargetedUnit : aim.GameObject.IsValid() ? aim.GameObject : null;
		homingPoint = at;
		trail = Play( ThrowParticle, from, Rotation.Identity, false, parent: projectile );
		flight = Loop( FlightSound, projectile, from );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	// A direction raised by degrees of pitch, its heading kept.
	private static Vector3 Pitched( Vector3 dir, float degrees )
	{
		if ( degrees == 0f ) return dir;
		var pitch = MathF.Asin( Math.Clamp( dir.z, -1f, 1f ) ) + degrees * (MathF.PI / 180f);
		var yaw = MathF.Atan2( dir.y, dir.x );
		var level = MathF.Cos( pitch );
		return new Vector3( level * MathF.Cos( yaw ), level * MathF.Sin( yaw ), MathF.Sin( pitch ) );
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
			Detonate( default, projectile.WorldPosition );
			return;
		}

		life -= dt;
		var from = projectile.WorldPosition;
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * ThrowGravityScale * dt );
		Steer( from, dt );
		var to = from + velocity * dt;

		var trace = Hero.Scene.Trace.Ray( from, to ).Radius( radius )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		// The game lets a throw reach units wider than it reaches the world (the sleep dagger's 24.5 unit bullet
		// radius against its 1.5 unit bullet radius vs world). A fat trace that found nothing at the world's own
		// reach was a graze: the throw keeps flying.
		if ( trace.Hit && UnitAt( trace ) is null && worldRadius < radius )
		{
			var worldTrace = Hero.Scene.Trace.Ray( from, to ).Radius( worldRadius )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();
			if ( !worldTrace.Hit )
			{
				projectile.WorldPosition = to;
				if ( life > 0f && to.z > -500f ) return;
				Detonate( worldTrace, to );
				return;
			}
			trace = worldTrace;
		}

		var unit = trace.Hit ? UnitAt( trace ) : null;
		// A throw that passes through units keeps its flight position, not the contact point.
		var throughUnit = unit is not null && !DetonatesOnUnit;
		projectile.WorldPosition = trace.Hit && !throughUnit ? trace.EndPosition : to;

		if ( trace.Hit )
		{
			if ( Sticks )
			{
				Attach( trace );
				return;
			}
			if ( unit is null )
			{
				if ( bouncesLeft > 0 )
				{
					bouncesLeft--;
					var reflected = velocity - 2f * Vector3.Dot( velocity, trace.Normal ) * trace.Normal;
					var bounced = Scattered( reflected, trace.Normal );
					velocity = BounceSpeed > 0f ? bounced.Normal * BounceSpeed : bounced;
					Bounced( projectile.WorldPosition );
					return;
				}
				if ( PassThroughWorld && life > 0f && to.z > -500f )
					return;
			}
			else if ( throughUnit && life > 0f && to.z > -500f )
				return;
		}

		if ( !trace.Hit && life > 0f && to.z > -500f )
			return;

		Detonate( trace, trace.Hit ? trace.EndPosition : to );
	}

	public override void End()
	{
		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;
		DeadlockHero.StopEffect( ref trail );
	}

	/// <summary>The burst: whatever the throw does where it lands. The trace is empty (no hit) when the life ran out.</summary>
	protected abstract void Detonate( SceneTraceResult trace, Vector3 at );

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

	/// <summary>
	/// Latches the throw to a unit it flew near, within the game's trigger radius (the sticky bomb's
	/// m_flTriggerRadius), without waiting for a direct touch. False: nothing in reach.
	/// </summary>
	protected bool TryAttachNear( float reach )
	{
		if ( !projectile.IsValid() || stuck || reach <= 0f ) return false;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( projectile.WorldPosition, reach ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( target ) ) continue;
			stuck = true;
			velocity = Vector3.Zero;
			projectile.SetParent( target, true );
			return true;
		}
		return false;
	}

	/// <summary>Whether the throw is riding a unit or the world it stuck to.</summary>
	protected bool Stuck => stuck;

	/// <summary>Whether the trace struck a unit that can take the payload, as against the world.</summary>
	private static Component.IDamageable UnitAt( SceneTraceResult trace )
		=> trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;

	/// <summary>How long the throw lives before it gives up (and bursts where it is).</summary>
	protected virtual float LifeTime => 3f;
}

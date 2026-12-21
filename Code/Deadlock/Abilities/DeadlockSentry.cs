using System;

namespace Deadlock;

/// <summary>
/// The body McGinnis' Sentry (citadel_ability_shieldedsentry) stands in the scene: the game's own turret, with the
/// health the ability names, taking hits like any other body while it swings toward the nearest enemy and fires on
/// its cadence. Every number it runs on comes from the ability that deployed it.
/// </summary>
public sealed partial class DeadlockSentry : Component, Component.IDamageable
{
	/// <summary>Who deployed it: its shots carry the owner for the teams' checks and for kill credit.</summary>
	public DeadlockHero Owner { get; set; }

	public float MaxHealth { get; set; }

	public float Health { get; set; }

	/// <summary>How far out it looks for something to shoot (TurretAttackRange).</summary>
	public float Range { get; set; }

	/// <summary>Damage a second against heroes (TurretDPS); anything else takes its NonHero share.</summary>
	public float Dps { get; set; }

	/// <summary>Seconds between shots (TurretAttackDelay).</summary>
	public float AttackDelay { get; set; } = 0.2f;

	/// <summary>How far off its facing it fires, in degrees (AttackConeAngle).</summary>
	public float ConeAngle { get; set; } = 10f;

	/// <summary>Degrees a second it swings toward what it shoots at (TrackingSpeed).</summary>
	public float TrackingSpeed { get; set; } = 430f;

	/// <summary>What a shot does to a body that isn't a hero, in percent (NonHeroDamagePercentOutgoing).</summary>
	public float NonHeroDamagePercent { get; set; } = 100f;

	/// <summary>
	/// Where its fire starts losing damage and where it ends up at FalloffEndScale, in units
	/// (TurretAttackFalloffStart, TurretAttackFalloffEnd, m_flDamageFalloffEndScale).
	/// </summary>
	public float FalloffStart { get; set; }
	public float FalloffEnd { get; set; }
	public float FalloffEndScale { get; set; } = 1f;

	/// <summary>
	/// The shield its VData name promises: the tech and melee damage it shrugs off, in percent (TechResist,
	/// MeleeResist).
	/// </summary>
	public float TechResistPercent { get; set; }
	public float MeleeResistPercent { get; set; }

	/// <summary>Seconds it stands (TurretLifetime).</summary>
	public float Lifetime { get; set; }

	/// <summary>What a shot sounds like (the turret weapon's own Forge.Turret.Shoot).</summary>
	public string ShotSound { get; set; }

	/// <summary>
	/// What it may not stray from, and how far out that reaches (the Magician's clone, LeashRadius 20m): a body
	/// left outside its leash goes with the cast that put it down.
	/// </summary>
	public GameObject LeashTarget { get; set; }
	public float LeashRadius { get; set; }

	/// <summary>How many times its caster may still trade places with it (the clone's TotalSwaps, 2).</summary>
	public int SwapsLeft { get; set; }

	private float yaw, shotCarry, age;
	private bool finished;

	public bool KnockedDown => MaxHealth > 0f && Health <= 0f;

	/// <summary>
	/// Said when the body leaves the scene, with the reason, while the body still stands so a cue can be placed where
	/// it ended. A cast whose entry cues its endings sets this; one whose entry does not (McGinnis' turret) leaves it
	/// null and the body leaves the same way it always did.
	/// </summary>
	public Action<DeadlockSentry, DeadlockSummonEnd> Ended { get; set; }

	/// <summary>
	/// Takes the body out of the scene and says why: knocked down, its lifetime spent, its caster gone, or left
	/// outside its leash. Every path that ends a sentry calls this, so <see cref="Ended"/> hears the reason.
	/// </summary>
	public void Finish( DeadlockSummonEnd reason )
	{
		if ( finished || !GameObject.IsValid() ) return;

		finished = true;
		Ended?.Invoke( this, reason );
		if ( GameObject.IsValid() ) GameObject.Destroy();
	}

	protected override void OnStart()
	{
		yaw = WorldRotation.Yaw();
		shotCarry = MathF.Max( AttackDelay, 0.05f );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || finished ) return;

		age += Time.Delta;
		if ( KnockedDown )
		{
			Finish( DeadlockSummonEnd.Killed );
			return;
		}

		if ( age >= Lifetime )
		{
			Finish( DeadlockSummonEnd.Expired );
			return;
		}

		if ( !Owner.IsValid() )
		{
			Finish( DeadlockSummonEnd.Dissipated );
			return;
		}

		if ( Leashed() )
		{
			Finish( DeadlockSummonEnd.Dismissed );
			return;
		}

		var target = Nearest();
		if ( target.IsValid() )
		{
			var want = DeadlockHero.YawOf( (target.WorldPosition - WorldPosition).WithZ( 0f ) );
			yaw += Math.Clamp( MathX.DeltaDegrees( yaw, want ), -TrackingSpeed * Time.Delta, TrackingSpeed * Time.Delta );
			WorldRotation = Rotation.FromYaw( yaw );
		}

		shotCarry -= Time.Delta;
		if ( shotCarry > 0f || !target.IsValid() ) return;

		// It fires only what its cone covers, so a body off its facing waits for the swing.
		var toTarget = (target.WorldPosition - WorldPosition).WithZ( 0f );
		if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toTarget ), yaw ) ) > ConeAngle * 0.5f ) return;

		shotCarry = MathF.Max( AttackDelay, 0.05f );
		Fire( target );
	}

	// True when its caster has walked out of the reach it is allowed to keep.
	private bool Leashed()
		=> LeashRadius > 0f && LeashTarget.IsValid() &&
			(LeashTarget.WorldPosition - WorldPosition).WithZ( 0f ).Length > LeashRadius;

	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || finished || KnockedDown ) return;

		// The turret's shield: spirit and ability hits answer to its tech resist, a claw to its melee resist.
		var tech = damage.Tags.Has( "spirit" ) || damage.Tags.Has( "ability" ) || damage.Tags.Has( "status" );
		var resist = tech ? TechResistPercent : 0f;
		if ( damage.Tags.Has( "melee" ) ) resist += MeleeResistPercent;

		float taken = MathF.Max( 0f, damage.Damage * (1 - Math.Clamp( resist, -100f, 90f ) * .01f) );
		Health = MathF.Max( 0f, Health - taken );
		// The hit as it landed, so a listener answers the turret the way it answers a trooper or a camp.
		DeadlockDamage.Damaged( GameObject, damage, damage.Attacker, taken );
		if ( Health <= 0f )
			Finish( DeadlockSummonEnd.Killed );
	}

	/// <summary>The nearest enemy body inside the turret's reach, or null when there is none.</summary>
	private GameObject Nearest()
	{
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var unit in Scene.FindInPhysics( new Sphere( WorldPosition, Range ) ) )
		{
			if ( !unit.IsValid() || unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( unit == GameObject || GameObject.IsDescendant( unit ) || Owner.GameObject.IsDescendant( unit ) ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - WorldPosition).Length;
			if ( distance >= closest || distance > Range ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	// The turret reads its owner's side, not its own: a body the map does not place has no side to fire for.
	private bool IsEnemy( GameObject unit )
		=> DeadlockLaneRoutes.Hostile( Owner.IsValid() ? Owner.GameObject : GameObject, unit );

	private void Fire( GameObject target )
	{
		var from = WorldPosition + Vector3.Up * 48f;
		var trace = Scene.Trace.Ray( from, target.WorldPosition + Vector3.Up * 32f )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Owner.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		var struck = trace.Hit && trace.GameObject.IsValid() ? trace.GameObject : target;
		var damage = Dps * MathF.Max( AttackDelay, 0.05f );

		// The turret's reach falls off between the two ranges the ability names.
		if ( FalloffEnd > FalloffStart )
		{
			var distance = (target.WorldPosition - WorldPosition).Length;
			var t = Math.Clamp( (distance - FalloffStart) / (FalloffEnd - FalloffStart), 0f, 1f );
			damage *= MathX.Lerp( 1f, FalloffEndScale, t );
		}

		if ( struck.GetComponentInParent<DeadlockHero>() is not { Active: true } )
			damage *= MathF.Max( NonHeroDamagePercent, 0f ) * 0.01f;

		var hit = new DamageInfo { Attacker = Owner.GameObject, Position = trace.Hit ? trace.HitPosition : target.WorldPosition, Damage = damage };
		hit.Tags.Add( "turret" );
		DeadlockStatus.ScaleIncoming( struck, hit );
		struck.GetComponentInParent<Component.IDamageable>()?.OnDamage( hit );
		DeadlockMapAudio.PlayEvent( ShotSound, from );
	}
}

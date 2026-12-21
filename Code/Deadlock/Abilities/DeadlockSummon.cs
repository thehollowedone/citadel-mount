using System;

namespace Deadlock;

/// <summary>
/// Why a summon's body left the scene. An entry that cues its endings separately (one sound for a kill, another for
/// the loop's end) needs the two told apart, and a body that simply stops existing cannot tell them.
/// </summary>
public enum DeadlockSummonEnd
{
	/// <summary>Its health was taken.</summary>
	Killed,

	/// <summary>Its lifetime ran out.</summary>
	Expired,

	/// <summary>What it followed is gone: its caster, or the body it was hunting.</summary>
	Dissipated,

	/// <summary>The cast that made it took it back.</summary>
	Dismissed,
}

/// <summary>
/// A body an ability puts in the scene and keeps alive for a while: the Familiar's helpers, the shamblers Necro's
/// Decree raises. It wears the model its VData unit names, flies to the body it was told to follow (a helper rides
/// its infested host) or hunts what it can see (a shambler walks at what is nearest), turns to face where it goes,
/// and takes hits like any other body while its health holds. What it does to what it reaches - the helper's aura,
/// the shambler's claw - is the cast's own, which owns this body and calls <see cref="Strike"/>.
/// </summary>
public sealed partial class DeadlockSummon : Component, Component.IDamageable
{
	/// <summary>Who summoned it: its blows carry the caster for the teams' checks and for kill credit.</summary>
	public DeadlockHero Owner { get; set; }

	/// <summary>The body it rides at, for a summon that follows one (a Familiar helper and its host).</summary>
	public GameObject Host { get; set; }

	/// <summary>Where it stands when it has nowhere to go: it holds this point (a gravestone).</summary>
	public Vector3 HoldPoint { get; set; }

	/// <summary>How fast it travels, units a second (the VData unit's walk speed).</summary>
	public float Speed { get; set; } = 150f;

	/// <summary>How far from its host it settles, and how high over the ground it floats.</summary>
	public float FollowDistance { get; set; } = 96f;
	public float HoverHeight { get; set; } = 48f;

	/// <summary>
	/// Whether it has reached the host it was sent to. Until it has it flies there at <see cref="Speed"/>; after that it
	/// keeps station on the host by kinematic move, the way the game's follow task does, so a host faster than the
	/// body's own walk doesn't leave it behind.
	/// </summary>
	public bool Arrived { get; set; }

	/// <summary>Seconds after it appears before it acts (the ability's m_flNewlySpawnedWaitTime).</summary>
	public float ArmDelay { get; set; }

	public bool Armed => age >= ArmDelay;

	/// <summary>Whether it hunts: the radius it looks in, how close it strikes from, and whether it floats.</summary>
	public bool Chase { get; set; }
	public float SightRange { get; set; }
	public float Reach { get; set; }

	/// <summary>Which of its owner's summons it is, so a group spreads out around the host instead of stacking.</summary>
	public int Index { get; set; }

	/// <summary>The scripts/npc_units.vdata unit it wears, for a cast that keeps one body of a kind (a chess piece).</summary>
	public string Unit { get; set; }

	public float MaxHealth { get; set; }
	public float Health { get; set; }

	/// <summary>Seconds it stands before it goes (zero stands until the cast takes it down).</summary>
	public float Lifetime { get; set; }

	/// <summary>Damage one blow deals and how often it lands (SummonMeleeDamage, and the game's claw cadence).</summary>
	public float Damage { get; set; }
	public float AttackInterval { get; set; } = 1f;

	/// <summary>What its claw sounds like when it lands.</summary>
	public string HitSound { get; set; }

	private float age;
	private float swing;
	private GameObject prey;
	private bool finished;

	public bool KnockedDown => MaxHealth > 0f && Health <= 0f;

	/// <summary>
	/// Said when the body leaves the scene, with the reason, while the body still stands so a cue can be placed where
	/// it ended. A cast whose entry cues its endings differently sets this; one whose entry does not leaves it null.
	/// </summary>
	public Action<DeadlockSummon, DeadlockSummonEnd> Ended { get; set; }

	/// <summary>
	/// Takes the body out of the scene and says why. Every path that ends a summon calls this, including the cast's
	/// own teardown, so <see cref="Ended"/> hears the reason; destroying the game object directly says nothing.
	/// </summary>
	public void Finish( DeadlockSummonEnd reason )
	{
		if ( finished || !GameObject.IsValid() ) return;

		finished = true;
		Ended?.Invoke( this, reason );
		if ( GameObject.IsValid() ) GameObject.Destroy();
	}

	/// <summary>
	/// Puts a body in the scene wearing the model its own unit names in scripts/npc_units.vdata, at the unit's model
	/// scale and with the health it gives the unit: the flag's rats (npc_ratking_rat) and the Chessmaster's bishop
	/// (citadel_chesspiece_bishop, which the data gives no health and no damage taken) are both npc units of their own.
	/// A unit the game does not ship stands bare rather than stopping the cast.
	/// </summary>
	public static DeadlockSummon Spawn( DeadlockHero owner, string unitKey, Vector3 at, string name, float hover = 0f )
	{
		var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( unitKey );
		var summon = Spawn( owner, at, name,
			unit?.GetStringProperty( "m_sModelName" ) ?? unit?.GetStringProperty( "m_RatModel" ),
			unit?.GetFloatProperty( "m_nMaxHealth", 0f ) ?? 0f,
			unit?.GetFloatProperty( "m_flModelScale", unit?.GetFloatProperty( "m_flModelScaleMax", 1f ) ?? 1f ) ?? 1f,
			hover, unitKey );
		return summon;
	}

	/// <summary>
	/// Puts a body in the scene wearing a model the ability itself names, for the bodies scripts/npc_units.vdata has
	/// no unit for (the Chessmaster's rook piece, the Bookworm's five riders).
	/// </summary>
	public static DeadlockSummon Spawn( DeadlockHero owner, Vector3 at, string name, string model,
		float health = 0f, float scale = 1f, float hover = 0f, string unitKey = null )
	{
		var body = new GameObject( true, name );
		body.WorldPosition = at;

		if ( !string.IsNullOrWhiteSpace( model ) )
		{
			var renderer = body.Components.Create<ModelRenderer>();
			renderer.Model = Model.Load( DeadlockMounts.Path( model ) );
			if ( scale > 0f ) renderer.WorldScale = Vector3.One * scale;
		}

		var summon = body.Components.Create<DeadlockSummon>();
		summon.Owner = owner;
		summon.Unit = unitKey;
		summon.HoverHeight = hover;
		summon.MaxHealth = summon.Health = MathF.Max( 0f, health );
		return summon;
	}

	protected override void OnStart()
	{
		if ( HoldPoint == default )
			HoldPoint = WorldPosition;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || finished ) return;

		var dt = Time.Delta;
		age += dt;

		if ( KnockedDown )
		{
			Finish( DeadlockSummonEnd.Killed );
			return;
		}

		if ( Lifetime > 0f && age >= Lifetime )
		{
			Finish( DeadlockSummonEnd.Expired );
			return;
		}

		if ( !Owner.IsValid() )
		{
			Finish( DeadlockSummonEnd.Dissipated );
			return;
		}

		Step( dt );
		Claw( dt );
	}

	/// <summary>Where it wants to be this update: near its host, on what it hunts, or where it was left standing.</summary>
	private void Step( float dt )
	{
		var want = HoldPoint;
		var roam = false;

		if ( Host.IsValid() && Host.Active )
		{
			// A ring around the host, one slot per helper, so a group of them does not stand in one spot.
			var ring = Rotation.FromYaw( Index * (360f / MathF.Max( 1f, 4f )) ).Forward * FollowDistance;
			want = Host.WorldPosition + ring + Vector3.Up * HoverHeight;
			if ( Arrived )
			{
				WorldPosition = want;
				return;
			}
			roam = true;
		}

		if ( Chase && Prey() is { } target )
		{
			want = target.WorldPosition + Vector3.Up * HoverHeight;
			roam = true;
		}

		var flat = (want - WorldPosition).WithZ( 0f );
		if ( roam && flat.Length > 8f )
		{
			var step = flat.Normal * MathF.Min( Speed * dt, flat.Length );
			var climb = HoverHeight > 0f ? MathF.Min( Speed * dt, MathF.Abs( want.z - WorldPosition.z ) ) * MathF.Sign( want.z - WorldPosition.z ) : 0f;
			WorldPosition += step + Vector3.Up * climb;
			WorldRotation = Rotation.Lerp( WorldRotation, Rotation.FromYaw( DeadlockHero.YawOf( flat ) ), MathF.Min( 1f, dt * 8f ) );
		}
	}

	private void Claw( float dt )
	{
		if ( Damage <= 0f || Reach <= 0f ) return;

		swing -= dt;
		if ( swing > 0f || Prey() is not { } target ) return;
		if( (target.WorldPosition - WorldPosition).WithZ( 0f ).Length > Reach ) return;

		swing = MathF.Max( AttackInterval, 0.1f );
		Strike( target );
	}

	/// <summary>Hits a body for the summon's own damage, the way every ability's direct hit does.</summary>
	public void Strike( GameObject target ) => Strike( target, Damage );

	/// <summary>Hits a body for <paramref name="damage"/>: what a cast whose body does not strike for itself calls.</summary>
	public void Strike( GameObject target, float damage )
	{
		if ( damage <= 0f || !target.IsValid() || target.GetComponentInParent<Component.IDamageable>() is not { } victim ) return;

		var hit = new DamageInfo { Attacker = Owner.IsValid() ? Owner.GameObject : GameObject, Position = target.WorldPosition, Damage = damage };
		hit.Tags.Add( "summon" );
		DeadlockStatus.ScaleIncoming( target, hit );
		victim.OnDamage( hit );
		DeadlockMapAudio.PlayEvent( HitSound, target.WorldPosition );
	}

	/// <summary>
	/// The nearest enemy body it can see, refreshed each update it hunts. Its own side, its owner and the summon
	/// itself are left alone.
	/// </summary>
	private GameObject Prey()
	{
		if ( prey.IsValid() && prey.Active && (prey.WorldPosition - WorldPosition).Length <= SightRange * 1.5f )
			return prey;

		prey = null;
		var closest = float.MaxValue;
		foreach ( var unit in Scene.FindInPhysics( new Sphere( WorldPosition, SightRange ) ) )
		{
			if ( !unit.IsValid() || unit == GameObject || GameObject.IsDescendant( unit ) ) continue;
			if ( Owner.IsValid() && (Owner.GameObject.IsDescendant( unit ) || unit == Owner.GameObject) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - WorldPosition).Length;
			if ( distance >= closest || distance > SightRange ) continue;
			closest = distance;
			prey = unit;
		}
		return prey;
	}

	// The summon reads its owner's side, not its own: a body the map does not place has no side to fight for.
	private bool IsEnemy( GameObject unit )
		=> DeadlockLaneRoutes.Hostile( Owner.IsValid() ? Owner.GameObject : GameObject, unit );

	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || KnockedDown || MaxHealth <= 0f ) return;
		Health = MathF.Max( 0f, Health - damage.Damage );
		// The hit as it landed, so a listener answers a summon the way it answers a trooper or a camp.
		DeadlockDamage.Damaged( GameObject, damage, damage.Attacker, damage.Damage );
		if ( Health <= 0f )
			Finish( DeadlockSummonEnd.Killed );
	}
}

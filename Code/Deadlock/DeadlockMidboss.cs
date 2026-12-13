using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockMidboss : Component
{
	[Property] public DeadlockPracticeTarget Target { get; set; }
	[Property] public float InitialDelay { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public float Change { get; set; }
	[Property] public float Growth { get; set; }
	[Property] public float BaseHealth { get; set; }
	[Property] public float Regen { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Period { get; set; }
	[Property] public float Range { get; set; }
	[Property] public float DeathDelay { get; set; }
	[Property] public float DropHeight { get; set; }
	[Property] public float DropTime { get; set; }
	[Property] public float Spread { get; set; }
	[Property] public float Clearance { get; set; }
	[Property] public int Count { get; set; }
	[Property] public int Value { get; set; }
	[Property] public int PerMinute { get; set; }
	[Property] public float BuffDuration { get; set; }
	[Property] public float[] TrooperHealth { get; set; } = [];
	[Property] public float[] Recovery { get; set; } = [];
	[Sync( SyncFlags.FromHost )] public int AmberStacks { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SapphireStacks { get; private set; }
	private int amberUntil, sapphireUntil;

	private int Stacks( int team ) => !Active || !round.IsValid() || !round.RoundLive ? 0 :
		team == 2 && round.RoundSeconds < amberUntil ? AmberStacks :
		team == 3 && round.RoundSeconds < sapphireUntil ? SapphireStacks : 0;

	internal float RecoveryScale( int team ) => Factor( Recovery, Stacks( team ), .1f, 1 );
	internal float WaveScale( int team ) => Factor( TrooperHealth, Stacks( team ), 1, 3 );

	private static float Factor( float[] data, int stacks, float min, float max ) =>
		stacks > 0 && stacks <= data.Length && data[stacks - 1] >= min && data[stacks - 1] <= max
			? data[stacks - 1] : 1;
	[Property] public string Beam { get; set; }
	[Property] public string Explosion { get; set; }
	[Property] public string Falling { get; set; }
	[Property] public string Ready { get; set; }
	[Property] public DeadlockMapAudioSource Telegraph { get; set; }
	[Property] public DeadlockMapAudioSource Pickup { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Waiting { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SpawnAt { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject Focus { get; private set; }
	private DeadlockLaneRoutes round;
	private readonly List<DeadlockMidbossDrop> drops = [];
	private GameObject beam, end, explosion, shown;
	private float fireAt, nextScan, lastContact, release, clearBurst;
	private int kills;
	private bool engaged;
	private Vector3 Eye => WorldPosition + Vector3.Up * 120;
	public bool AcceptsHits => Active && !Waiting && (!round.IsValid() || round.RoundLive);

	internal void Restart( DeadlockLaneRoutes match )
	{
		if ( !Networking.IsHost || !Target.IsValid() ) return;
		Clear();
		round = match;
		kills = 0;
		SpawnAt = round.IsValid() ? (int)Math.Ceiling( Math.Max( 0, InitialDelay ) ) : 0;
		Waiting = SpawnAt > 0;
		Target.ResetMidboss( BaseHealth );
	}

	internal void Hit()
	{
		if ( !round.IsValid() || !round.RoundLive || Waiting ) return;
		if ( Target.DamageTaken < Target.TotalHealth )
		{
			if ( !engaged ) { nextScan = 0; lastContact = Time.Now; }
			engaged = true;
			return;
		}
		Focus = null;
		Waiting = true;
		engaged = false;
		SpawnAt = round.RoundSeconds + (int)Math.Ceiling( Math.Max( Minimum, Interval + Change * kills ) );
		kills++;
		release = Time.Now + Math.Max( .05f, DeathDelay );
	}

	private bool Visible( GameObject pawn, Vector3 aim )
	{
		if ( !Target.InsideShield( pawn ) || Eye.DistanceSquared( aim ) > Range * Range || DeadlockVents.HiddenFrom( pawn, GameObject ) ) return false;
		var hit = Scene.Trace.Ray( Eye, aim ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( pawn ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	internal static Vector3 Aim( GameObject pawn ) => pawn.GetComponent<PlayerController>() is { } pc
		? pc.EyePosition : pawn.WorldPosition + Vector3.Up * (pawn.GetComponent<DeadlockHero>()?.CameraHeight ?? 60);

	private void Track()
	{
		if ( Time.Now < nextScan ) return;
		nextScan = Time.Now + .1f;
		Component.IDamageable victim = null;
		GameObject nearest = null;
		float distance = float.MaxValue;
		void Consider( Component c )
		{
			if ( !DeadlockSouls.Eligible( c ) ) return;
			var pawn = c.GameObject;
			float d = pawn == Focus ? 0 : Eye.DistanceSquared( pawn.WorldPosition );
			if ( d >= distance || pawn.GetComponent<Component.IDamageable>() is not { } receiver || !Visible( pawn, Aim( pawn ) ) ) return;
			nearest = pawn;
			distance = d;
			victim = receiver;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Consider( pc );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		if ( nearest != Focus )
		{
			Focus = nearest;
			fireAt = Time.Now + .85f;
		}
		if ( !nearest.IsValid() )
		{
			if ( Time.Now - lastContact >= 8 )
			{
				Target.ResetMidboss( Target.Capacity );
				engaged = false;
			}
			return;
		}
		lastContact = Time.Now;
		if ( Time.Now < fireAt ) return;
		fireAt = Time.Now + Math.Max( .1f, Period );
		victim.OnDamage( new DamageInfo { Attacker = GameObject, Position = Aim( nearest ), Damage = Damage } );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Target.IsValid() ) return;
		if ( Networking.IsHost && round.IsValid() )
		{
			if ( !round.RoundLive )
			{
				if ( engaged || release > 0 || drops.Count > 0 || explosion.IsValid() || AmberStacks + SapphireStacks > 0 ) Clear();
				return;
			}
			if ( AmberStacks > 0 && round.RoundSeconds >= amberUntil ) AmberStacks = 0;
			if ( SapphireStacks > 0 && round.RoundSeconds >= sapphireUntil ) SapphireStacks = 0;
			if ( release > 0 && Time.Now >= release )
			{
				release = 0;
				explosion = Effect( Explosion, Eye );
				clearBurst = Time.Now + 3;
				DropRewards();
			}
			if ( explosion.IsValid() && Time.Now >= clearBurst ) explosion.Destroy();
			if ( Waiting && round.RoundSeconds >= SpawnAt )
			{
				ClearDrops();
				Target.ResetMidboss( BaseHealth + Growth * (round.RoundSeconds / 60) );
				Waiting = false;
			}
			if ( !Waiting && engaged )
			{
				Target.RegenerateMidboss( Regen * Time.Delta );
				Track();
			}
		}
		if ( Application.IsDedicatedServer ) return;
		if ( shown != Focus || (!Focus.IsValid() && beam.IsValid()) )
		{
			ClearBeam();
			if ( Focus.IsValid() )
			{
				shown = Focus;
				end = new GameObject( true, "Midboss aim" ) { NetworkMode = NetworkMode.Never, WorldPosition = Aim( Focus ) };
				beam = Effect( Beam, Eye, end );
				DeadlockMapAudio.PlayAt( Telegraph, Eye );
			}
		}
		if ( end.IsValid() && Focus.IsValid() ) end.WorldPosition = Aim( Focus );
	}

	internal GameObject Effect( string path, Vector3 at, GameObject aim = null )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } particle ) return null;
		var go = new GameObject( false, "Pit effect" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		var fx = go.Components.Create<DeadlockParticleEffect>();
		fx.Particle = particle;
		if ( aim.IsValid() ) fx.ControlPoints = [go, aim];
		go.Enabled = true;
		return go;
	}

	private bool FindLanding( float yaw, float sector, out Vector3 location, out Vector3 origin )
	{
		origin = location = default;
		var start = WorldPosition + Vector3.Up * 100;
		// Keep the original spoke first. Try nearer ground and both sides of a ledge.
		foreach ( var offset in new[] { 0f, .25f, -.25f } )
		{
			var dir = Rotation.FromYaw( yaw + offset * sector ) * Vector3.Forward;
			var wall = Scene.Trace.Ray( start, start + dir * Spread ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( wall.StartedSolid ) return false;
			var distance = Math.Max( 0, Spread * wall.Fraction - Clearance );
			for ( int step = 0; step < 4; step++ )
			{
				var point = start + dir * (distance * (1 - step * .25f));
				var ground = Scene.Trace.Ray( point, point + Vector3.Down * 420 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < .65f ) continue;
				var candidate = ground.EndPosition + Vector3.Up * 44;
				if ( drops.Any( other => other.IsValid() && other.Landing.DistanceSquared( candidate ) < 64 * 64 ) ) continue;
				var ceiling = Scene.Trace.Sphere( DeadlockMidbossDrop.Radius, candidate, candidate + Vector3.Up * DropHeight )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
				if ( ceiling.StartedSolid || ceiling.EndPosition.z <= candidate.z ) continue;
				location = candidate;
				origin = ceiling.EndPosition;
				return true;
			}
		}
		return false;
	}

	private void DropRewards()
	{
		var count = Math.Clamp( Count, 0, 8 );
		for ( int i = 0; i < count; i++ )
		{
			if ( !FindLanding( i * 360f / count, 360f / count, out var location, out var origin ) ) continue;
			var go = new GameObject( false, "Pit reward" ) { NetworkMode = NetworkMode.Object, WorldPosition = origin };
			go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
			var drop = go.Components.Create<DeadlockMidbossDrop>();
			drop.Boss = this;
			drop.Landing = location;
			drop.Start = origin;
			drop.Souls = Math.Clamp( Value + PerMinute * (round.RoundSeconds / 60), 1, 10000 );
			if ( Networking.IsActive && !go.NetworkSpawn( true, null ) ) { go.Destroy(); continue; }
			drops.Add( drop );
			go.Enabled = true;
		}
	}

	internal bool Claim( DeadlockMidbossDrop drop, GameObject pawn )
	{
		if ( !Networking.IsHost || !round.IsValid() || !round.RoundLive || !drops.Contains( drop ) ||
			DeadlockLaneRoutes.TeamFor( pawn ) is not (2 or 3) ||
			!DeadlockSouls.Emit( GameObject, pawn, drop.Souls, drop.WorldPosition ) ) return false;
		drops.Remove( drop );
		int team = DeadlockLaneRoutes.TeamFor( pawn );
		int stacks = Math.Min( 3, Stacks( team ) + 1 );
		int until = round.RoundSeconds + (int)Math.Ceiling( BuffDuration );
		if ( team == 2 ) { AmberStacks = stacks; amberUntil = until; }
		if ( team == 3 ) { SapphireStacks = stacks; sapphireUntil = until; }
		DeadlockMapAudio.PlayAt( Pickup, drop.WorldPosition );
		return true;
	}

	private void ClearBeam()
	{
		if ( beam.IsValid() ) beam.Destroy();
		if ( end.IsValid() ) end.Destroy();
		shown = beam = end = null;
	}

	private void ClearDrops()
	{
		foreach ( var drop in drops ) if ( drop.IsValid() ) drop.GameObject.Destroy();
		drops.Clear();
	}

	private void Clear()
	{
		ClearBeam();
		if ( explosion.IsValid() ) explosion.Destroy();
		if ( !Networking.IsHost ) return;
		Focus = null;
		release = 0;
		AmberStacks = SapphireStacks = amberUntil = sapphireUntil = 0;
		engaged = false;
		ClearDrops();
	}

	protected override void OnDisabled() => Clear();
}

[Hide]
public sealed partial class DeadlockMidbossDrop : Component, Component.IDamageable
{
	internal const float Radius = 24;
	[Property] public DeadlockMidboss Boss { get; set; }
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 Landing { get; set; }
	[Property] public int Souls { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Landed { get; private set; }
	private GameObject effect;
	private bool ready, claimed, attempted;
	private float elapsed;

	protected override void OnUpdate()
	{
		if ( !Boss.IsValid() ) return;
		if ( Networking.IsHost && !Landed )
		{
			elapsed += Time.Delta;
			float t = Math.Clamp( elapsed / Math.Max( .1f, Boss.DropTime ), 0, 1 );
			WorldPosition = Vector3.Lerp( Start, Landing, t );
			if ( t >= 1 )
			{
				Landed = true;
				var hull = Components.Create<SphereCollider>();
				hull.Static = true;
				hull.Radius = Radius;
			}
		}
		if ( Application.IsDedicatedServer ) return;
		if ( ready != Landed || !attempted )
		{
			attempted = true;
			if ( effect.IsValid() ) effect.Destroy();
			ready = Landed;
			effect = Boss.Effect( ready ? Boss.Ready : Boss.Falling, WorldPosition );
		}
		if ( effect.IsValid() ) effect.WorldPosition = WorldPosition;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Active || !Landed || claimed || !Boss.IsValid() || !hit.Tags.Has( "melee" ) ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 || !hit.Attacker.IsValid() || hit.Attacker.Scene != Scene ) return;
		var actor = (Component)hit.Attacker.GetComponentInParent<PlayerController>() ?? hit.Attacker.GetComponentInParent<DeadlockHero>();
		if ( !actor.IsValid() || !DeadlockSouls.Eligible( actor ) ) return;
		var eye = DeadlockMidboss.Aim( actor.GameObject );
		if ( !(eye.DistanceSquared( WorldPosition ) <= 125 * 125) ) return;
		var ray = Scene.Trace.Ray( eye, WorldPosition ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger" ).Run();
		if ( ray.Hit || ray.StartedSolid || !Boss.Claim( this, actor.GameObject ) ) return;
		claimed = true;
		GameObject.Destroy();
	}

	protected override void OnDisabled()
	{
		attempted = false;
		if ( effect.IsValid() ) effect.Destroy();
	}
}

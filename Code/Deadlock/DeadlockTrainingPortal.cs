using System;
using System.Threading.Tasks;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// A hideout booth, as <c>citadel_trigger_hideout_teleport</c> works in the game: a body that stands inside for
/// <c>citadel_hideout_teleport_trigger_delay</c> seconds follows the booth to the map its <c>Map</c> names and lands
/// on that map's <c>info_landmark</c> named by its <c>Landmark</c>. The game reads the wait as
/// <c>citadel_modifier_hideout_teleport</c> ("Leaving Hideout") and changes level; it takes no key press, and any
/// body the booth lets in is carried - a hero, a host player or a plain one.
/// </summary>
/// <remarks>
/// The wait is not silent: the pad's charge particle builds at the booth, <c>Teleport.Enter</c> plays under it,
/// and the booth's own trigger text counts the seconds down on screen. The install ships no build-up or arrival
/// teleport sound, so those two cues are the pad's particles and nothing else.
/// </remarks>
[Hide]
public sealed partial class DeadlockTrainingPortal : Component
{
	/// <summary>citadel_hideout_teleport_trigger_delay, seconds.</summary>
	private const float Charge = 3f;

	[Property] public ModelCollider Volume { get; set; }

	/// <summary>This map's own landing spot, where a body arriving from <see cref="Map"/> is put.</summary>
	[Property] public GameObject Arrival { get; set; }

	/// <summary>The map this booth sends to, by the name the mount lists it under.</summary>
	[Property] public string Map { get; set; }

	[Property] public DeadlockTeleportAudio Audio { get; set; }
	[Property] public string ChargeParticle { get; set; }

	private readonly Dictionary<GameObject, (Component Body, float Elapsed)> waiting = new();
	private readonly HashSet<GameObject> present = new();
	private readonly List<Collider> contacts = [];
	private readonly List<GameObject> keys = [];
	private DeadlockParticleEffect chargeEffect;
	private bool showingCharge;
	private bool visiting;

	/// <summary>
	/// Whether a session can change level: the host, in play, with nobody else connected. A swap takes the
	/// ground from under every other player's feet, so a booth carries nobody while a second player is in.
	/// </summary>
	internal static bool TravelAllowed =>
		Networking.IsHost && !Application.IsDedicatedServer && (!Networking.IsActive || Connection.All.Count <= 1);

	/// <summary>
	/// Whether the body is still inside the booth, and this session can carry it. The map checks this again
	/// after each await of a trip, since the body may walk out while the next map loads.
	/// </summary>
	internal bool Contains( Component body ) => TravelAllowed && Inside( body );

	/// <summary>Whether the body stands in the brush, whatever this session can do about it.</summary>
	private bool Inside( Component body )
	{
		if ( !Active || Scene.IsEditor || Application.IsDedicatedServer ||
			!body.IsValid() || !body.Active || body.Scene != Scene || body.IsProxy ||
			body.GetComponentInParent<DeadlockMap>().IsValid() ||
			!Volume.IsValid() || !Volume.Active || !Volume.IsTrigger ) return false;
		if ( body is DeadlockHero hero ) return hero.TouchesVolume( Volume );
		if ( body is BaseNpc npc )
		{
			var hull = npc.GetComponent<CapsuleCollider>();
			return Touches( npc.WorldPosition, hull.IsValid() ? hull.Radius : 16f,
				hull.IsValid() ? hull.End.z + hull.Radius : 72f, npc.WorldScale );
		}
		if ( body is PlayerController player )
		{
			if ( !player.Body.IsValid() || !player.Body.MotionEnabled || player.IsClimbing || player.Body.Tags.Has( "noclip" ) )
				return false;
			return Touches( player.WorldPosition, player.BodyRadius, player.BodyHeight, body.WorldScale );
		}
		if ( body.Components.GetInAncestorsOrSelf<CharacterController>() is { } controller )
			return Touches( controller.WorldPosition, controller.Radius, controller.Height, body.WorldScale );
		return Volume.FindClosestPoint( body.WorldPosition ).DistanceSquared( body.WorldPosition ) <= 32 * 32;
	}

	// A hero's own capsule test is DeadlockHero.TouchesVolume, which also knows about a knockout.
	private bool Touches( Vector3 position, float width, float tall, Vector3 scale )
	{
		var radius = width * MathF.Abs( scale.x );
		var height = MathF.Max( tall * MathF.Abs( scale.z ), radius * 2 );
		var bottom = position + Vector3.Up * radius;
		var top = position + Vector3.Up * (height - radius);
		var closest = Volume.FindClosestPoint( (bottom + top) * .5f );
		var axis = bottom.WithZ( Math.Clamp( closest.z, bottom.z, top.z ) );
		return Volume.FindClosestPoint( axis ).DistanceSquared( axis ) <= radius * radius;
	}

	/// <summary>The one component of a body that carries it through the map swap.</summary>
	private static Component Body( Collider shape )
	{
		if ( !shape.IsValid() )
			return null;
		if ( shape.GetComponentInParent<DeadlockHero>() is { } hero ) return hero;
		if ( shape.GetComponentInParent<PlayerController>() is { } player ) return player;
		if ( shape.GetComponentInParent<BaseNpc>() is { } npc ) return npc;
		if ( shape.GetComponentInParent<CharacterController>() is { } controller ) return controller;
		return shape.GetComponentInParent<Rigidbody>();
	}

	/// <summary>The booth's own text for the map it sends to, from the trigger's <c>LocString</c>.</summary>
	private static string Sending( string map ) => map switch
	{
		"new_player_basics" => "Teleporting to Sandbox",
		"dl_hideout" => "Teleporting to Hideout",
		_ => "Teleporting",
	};

	public Task<bool> TryTravel( Component body )
	{
		var map = GetComponentInParent<DeadlockMap>();
		if ( !map.IsValid() || string.IsNullOrEmpty( Map ) || !Contains( body ) ) return Task.FromResult( false );
		var source = map.MapName;
		// The far side's own booth is the landmark to arrive on, the way the game's paired trigger brushes
		// name each other: the booth that sends back to this map is this map's landing spot.
		return map.Travel( Map, body, () => this.IsValid() && Contains( body ), staged =>
			Far( staged, source ) );
	}

	private static GameObject Far( GameObject staged, string source )
	{
		foreach ( var booth in staged.GetComponentsInChildren<DeadlockTrainingPortal>( true ) )
			if ( booth.Map == source && booth.Arrival.IsValid() && booth.Volume.IsValid() && booth.Volume.IsTrigger )
				return booth.Arrival;
		return null;
	}

	protected override void OnDisabled()
	{
		StopCharge();
		if ( Audio.IsValid() ) Audio.Stop();
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Networking.IsHost || !Active || visiting ) return;
		if ( !Volume.IsValid() || !Volume.Active || !Volume.IsTrigger ) return;

		present.Clear();
		contacts.Clear();
		Volume.GetTouching( contacts );
		foreach ( var shape in contacts )
		{
			if ( !shape.IsValid() || shape.IsTrigger || shape.IsProxy ) continue;
			if ( Body( shape ) is { } body && Inside( body ) )
			{
				present.Add( body.GameObject );
				waiting[body.GameObject] = (body, waiting.TryGetValue( body.GameObject, out var last ) ? last.Elapsed : 0);
			}
		}

		// Without a rigidbody to touch, a hero's capsule registers no contact with the brush.
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.IsValid() && !hero.IsProxy && Inside( hero ) )
			{
				present.Add( hero.GameObject );
				waiting[hero.GameObject] = (hero, waiting.TryGetValue( hero.GameObject, out var last ) ? last.Elapsed : 0);
			}

		// A session that cannot change level says so where the player is standing, instead of charging a
		// booth that will not carry anyone.
		if ( !TravelAllowed )
		{
			if ( present.Count > 0 ) Announce( "Travel is single player only" );
			waiting.Clear();
			StopCharge();
			if ( Audio.IsValid() ) Audio.Stop();
			return;
		}

		Component leaving = null;
		float furthest = 0;
		keys.Clear();
		keys.AddRange( waiting.Keys );
		foreach ( var id in keys )
		{
			// Leaving the booth cancels the wait, as the modifier ends with the touch.
			if ( !present.Contains( id ) || !id.IsValid() )
			{
				waiting.Remove( id );
				continue;
			}
			var entry = waiting[id];
			waiting[id] = entry = (entry.Body, entry.Elapsed + Time.Delta);
			furthest = MathF.Max( furthest, entry.Elapsed );
			if ( entry.Elapsed >= Charge && !leaving.IsValid() ) leaving = entry.Body;
		}

		bool charging = furthest > 0f;
		if ( charging )
		{
			float left = MathF.Max( 1f, MathF.Ceiling( Charge - furthest ) );
			Announce( $"{Sending( Map )} {left:0}" );
		}
		ShowCharge( charging );
		if ( Audio.IsValid() && Audio.Active ) Audio.UpdateContact( charging, null );

		if ( leaving.IsValid() )
		{
			visiting = true;
			_ = Visit( leaving );
		}
	}

	// The pad's own charge builds at the booth, from the brush the body stands in.
	private void ShowCharge( bool charging )
	{
		if ( charging == showingCharge ) return;
		showingCharge = charging;
		if ( !charging )
		{
			StopCharge();
			return;
		}

		if ( !chargeEffect.IsValid() )
		{
			if ( DeadlockParticleSystem.Load( ChargeParticle ) is not { } particle ) return;
			var emitter = new GameObject( GameObject, false, "Booth charge" );
			emitter.NetworkMode = NetworkMode.Never;
			chargeEffect = emitter.Components.Create<DeadlockParticleEffect>();
			chargeEffect.Particle = particle;
			chargeEffect.StartActive = false;
			emitter.Enabled = true;
		}
		chargeEffect.WorldPosition = Volume.WorldPosition;
		chargeEffect.Play();
	}

	private void StopCharge()
	{
		showingCharge = false;
		if ( chargeEffect.IsValid() ) chargeEffect.StopEmission();
	}

	private void Announce( string line ) =>
		DeadlockInteractPrompt.Draw( this, [new DeadlockInteractPrompt.Row( null, line )] );

	private async Task Visit( Component body )
	{
		try
		{
			// The charge is spent; a body that walks out now does not retry this frame's trip.
			waiting.Remove( body.GameObject );
			if ( !await TryTravel( body ) )
			{
				// A trip the map refused leaves the booth idle rather than charged.
				StopCharge();
				if ( Audio.IsValid() ) Audio.Stop();
			}
		}
		finally
		{
			visiting = false;
		}
	}
}

public partial class DeadlockMap
{
	private bool travelling;

	/// <summary>
	/// Loads <paramref name="target"/> in place of this map and puts <paramref name="body"/> on the landmark
	/// <paramref name="arrival"/> picks out of it. <paramref name="current"/> answers whether the caller's reason
	/// for travelling still holds after every await.
	/// </summary>
	internal async Task<bool> Travel( string target, Component body, Func<bool> current, Func<GameObject, GameObject> arrival )
	{
		int revision = _revision;
		var source = MapName;
		bool Current() => this.IsValid() && Active && revision == _revision && _loadedMap == source &&
			MapName == source && body.IsValid() && body.Active && current();
		if ( travelling || _loading is { IsCompleted: false } || string.IsNullOrEmpty( target ) || target == source ||
			!Current() ) return false;
		travelling = true;
		GameObject staging = null;
		try
		{
			// Swap maps outside the caller's own update, even when the next scene is cached.
			await Task.Delay( 1 );
			if ( !Current() ) return false;
			if ( PrepareResources is { } prepare ) await prepare( target, Current );
			if ( !Current() ) return false;
			var file = await SceneFile.LoadAsync( DeadlockMounts.MapScene( target ) );
			if ( file?.GameObjects is null || !Current() ) return false;

			using var scope = Scene.Push();
			staging = new GameObject( false, "Map transition" ) { WorldTransform = WorldTransform };
			staging.Flags |= GameObjectFlags.NotSaved;
			CreateContents( file, staging );
			var exit = arrival is null ? null : arrival( staging );
			if ( !exit.IsValid() )
			{
				Log.Warning( $"{source}: nothing in {target} to arrive at, so the trip is not taken." );
				return false;
			}
			if ( !Current() ) return false;

			// Transfer ownership of an automatically spawned traveller across the map swap.
			bool owned = loadedRoots.Remove( body.GameObject );
			UnloadMap();
			if ( owned ) loadedRoots.Add( body.GameObject );
			MapName = _loadedMap = target;
			staging.SetParent( GameObject, true );
			loadedRoots.Add( staging );
			staging.Enabled = true;
			staging = null;
			Place( body, exit );
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Map transition from {source} to {target} failed: {e.Message}" );
			return false;
		}
		finally
		{
			if ( staging.IsValid() ) staging.DestroyImmediate();
			travelling = false;
		}
	}

	/// <summary>
	/// A team's spawn marker in a staged map, or a marker that states no team when that side has none. A side that
	/// resolves to no team is the sandbox team. The other side's markers are never a fallback: arriving on one lands
	/// the traveller inside the base whose guardians shoot them.
	/// </summary>
	internal static GameObject Spawn( GameObject staged, int team )
	{
		if ( team is not (2 or 3) ) team = DeadlockLaneRoutes.SandboxTeam;
		GameObject unteamed = null;
		foreach ( var point in staged.GetComponentsInChildren<SpawnPoint>( true ) )
		{
			if ( point.GetComponent<DeadlockEntity>() is { Classname: "info_team_spawn" } marker &&
				int.TryParse( marker.Get( "teamnumber" ), out var number ) )
			{
				if ( number == team ) return point.GameObject;
				continue;
			}
			unteamed ??= point.GameObject;
		}
		return unteamed;
	}

	/// <summary>Put a body on a landmark, facing the way it faces, and stop it dead.</summary>
	private static void Place( Component body, GameObject marker )
	{
		var at = marker.WorldPosition;
		DeadlockTeleport.Play( DeadlockTeleport.ArrivalParticle, at );

		var facing = new Angles( 0, marker.WorldRotation.Yaw(), 0 );
		if ( body is DeadlockHero hero )
		{
			hero.WorldPosition = at;
			hero.GameObject.Transform.ClearInterpolation();
			hero.EnterPracticeMap( facing );
			return;
		}

		body.WorldPosition = at;
		body.GameObject.Transform.ClearInterpolation();
		switch ( body )
		{
			case PlayerController player:
				player.Body.Velocity = Vector3.Zero;
				player.EyeAngles = facing;
				break;
			case BaseNpc npc:
				// The schedule walks from the transform, so the rotation lands with it.
				npc.WorldRotation = facing.ToRotation();
				break;
			case CharacterController controller:
				controller.Velocity = Vector3.Zero;
				controller.WorldRotation = facing.ToRotation();
				break;
			case Rigidbody rigidbody:
				rigidbody.Velocity = Vector3.Zero;
				rigidbody.AngularVelocity = Vector3.Zero;
				rigidbody.WorldRotation = facing.ToRotation();
				break;
		}
	}
}

using System;

namespace Deadlock;

public sealed partial class DeadlockLaneRoutes
{
	public sealed class Departure
	{
		[Property] public GameObject Anchor { get; set; }
		[Property] public int Team { get; set; }
		[Property] public int TrackIndex { get; set; }
		[Property] public int Level { get; set; }
		[Property] public bool GroundOnly { get; set; }
	}

	[Property] public List<Departure> Departures { get; set; } = [];

	// citadel_trooper_max_per_lane: the game ships 0, which disables the cap; a positive value is
	// the manual override that bounds how many living troopers one lane may field.
	[Property] public int MaxPerLane { get; set; }

	// The mount fields no canisters, so a lane's living troopers are the whole count the convar's
	// "including canisters" describes.
	private int LanePopulation( int team, int lane )
	{
		int living = 0;
		foreach ( var d in deployed )
			if ( d.Source.Team == team && Tracks[d.Source.TrackIndex].Lane == lane &&
				d.Actor.IsValid() && d.Unit.IsValid() && d.Unit.Health > 0 ) living++;
		return living;
	}

	private sealed class Deployment
	{
		public Departure Source;
		public GameObject Actor;
		public MountedLaneTrooper Unit;
		public Component[] Suspended;
		public DeadlockZiplines Rails;
		public DeadlockZiplines.Track Cable;
		public Vector3 Landing;
		public float Start, End, Travel, Elapsed;
		// The intro's muster holds ground troopers at their base anchor until this
		// time; a cable rider's hold is a negative Elapsed instead.
		public float HoldUntil;
		// Kept animating through a muster hold so the massed troopers idle in
		// place; a cable rider drops it once the ride takes over.
		public Component HoldAnim;
		// Starvation watch: the plan count this rider was last seen at and where it stood then, plus
		// how many times the deployment has had to put it back on its lane.
		public int Plans = -1;
		public Vector3 StuckAt;
		public int Reseats;
		public bool Starved;
	}

	private readonly List<Deployment> deployed = [];
	private readonly List<(GameObject Body, float Until)> fallen = [];

	// The unit a departure has put on the lane. It exists from the moment the rider is created, including while the
	// cable ride or the muster hold keeps its components suspended, so a caller that needs a fighting unit asks
	// RiderSuspended too: this answers "a rider is assigned here", not "a trooper is standing here".
	public MountedLaneTrooper UnitAt( Departure source )
	{
		foreach ( var trip in deployed )
			if ( trip.Source == source && trip.Actor.IsValid() && trip.Unit.IsValid() && trip.Unit.Health > 0 ) return trip.Unit;
		return null;
	}

	/// <summary>Whether a departure's rider still exists, whether or not it has landed.</summary>
	public bool RiderExists( Departure source )
	{
		foreach ( var trip in deployed )
			if ( trip.Source == source && trip.Actor.IsValid() ) return true;
		return false;
	}

	/// <summary>Whether a departure's rider is still held out of the lane by its cable ride or the intro muster.</summary>
	public bool RiderSuspended( Departure source )
	{
		foreach ( var trip in deployed )
			if ( trip.Source == source && trip.Suspended != null ) return true;
		return false;
	}

	// A fallen shrine promotes the troopers already in the lane, not only the next wave.
	internal void PromoteSuperTroopers( int team )
	{
		foreach ( var trip in deployed )
			if ( trip.Source.Team == team && trip.Unit.IsValid() && trip.Unit.Health > 0 )
				trip.Unit.BecomeSuperTrooper();
	}

	// Manual deployment remains idempotent. Only the round clock can reinforce a live slot.
	public bool TryDeployTrooper( int team, int lane, int slot, bool medic = false ) =>
		Deploy( team, lane, slot, medic, false );

	// modifier_zipline_speed_trooper_reinforcement (100 %) and ..._first_wave (33.3333 %) of the
	// cable's own speed: the game sends its opening wave up at a third of a reinforcement wave's
	// pace. Read at load; a missing modifier leaves the mount's own cable speed in place.
	[Property] public float ZiplineSpeed { get; set; } = CableSpeed;
	[Property] public float ZiplineFirstWaveSpeed { get; set; } = CableSpeed;

	private float RideSpeed( bool firstWave )
	{
		float speed = firstWave && ZiplineFirstWaveSpeed is >= 50 and <= 5000 ? ZiplineFirstWaveSpeed : ZiplineSpeed;
		return speed is >= 50 and <= 5000 ? speed : CableSpeed;
	}

	// A positive delay holds the trooper at its base anchor: the match intro's muster, or the
	// wave spread between the troopers of one squad.
	private bool Deploy( int team, int lane, int slot, bool medic, bool reinforce, float delay = 0, bool firstWave = false )
	{
		if ( !Active || !Networking.IsHost || Scene.IsEditor || team is not (2 or 3) ) return false;
		if ( !reinforce ) RetireDefeated();
		int index = Tracks.FindIndex( t => t.Lane == lane && t.Slot == slot );
		if ( index < 0 || Tracks[index].Points.Count < 2 ) return false;
		var source = Departures.FirstOrDefault( d => d.Team == team && d.TrackIndex == index );
		if ( source == null || !source.Anchor.IsValid() || !source.Anchor.Active ) return false;
		// The game spawns a wave at its spawn points beside whatever still stands there, so only a
		// manual deploy stays idempotent per spawn point. A wave whose marker still holds a live
		// trooper lands beside it, and a rider still on its cable queues behind the one ahead of it
		// rather than costing the wave its slot.
		foreach ( var other in deployed )
			if ( other.Source == source && !reinforce ) return false;
		if ( MaxPerLane > 0 && LanePopulation( team, lane ) >= MaxPerLane ) return false;

		var trip = new Deployment { Source = source };
		var start = source.Anchor.WorldPosition;
		if ( !source.GroundOnly )
		{
			trip.Rails = GetComponent<DeadlockZiplines>();
			if ( !trip.Rails.IsValid() || !trip.Rails.Active ) return false;
			var cable = trip.Cable = trip.Rails.Tracks.FirstOrDefault( c => c.Lane == lane );
			if ( cable == null || cable.Length <= 0 ) return false;
			var local = WorldTransform.PointToLocal( start );
			bool reverse = local.DistanceSquared( cable.points[0] ) > local.DistanceSquared( cable.points[^1] );
			var points = Tracks[index].Points;
			var entry = team == 2 ? points[0] : points[^1];
			// Project onto this base's half only. Cable order differs by lane.
			int begin = reverse ? cable.points.Count - 1 : 0;
			int step = reverse ? -1 : 1;
			float nearest = float.MaxValue, exit = float.MaxValue;
			for ( int i = begin; i >= 0 && i < cable.points.Count; i += step )
			{
				float along = cable.distances[i];
				if ( (reverse ? cable.Length - along : along) > cable.Length * .5f ) break;
				var p = cable.points[i];
				float a = local.DistanceSquared( p ), b = (entry - p).WithZ( 0 ).LengthSquared;
				if ( a < nearest ) { nearest = a; trip.Start = along; }
				if ( b < exit ) { exit = b; trip.End = along; }
			}
			float ride = RideSpeed( firstWave );
			trip.Travel = (trip.End - trip.Start) * step / ride;
			if ( nearest > 512 * 512 || !(trip.Travel > 0) || !TryLanding( trip, out trip.Landing ) ) return false;
			if ( delay > 0 ) trip.Elapsed = -delay;
			// Queue behind the most recent departure even when the host
			// requests the slots out of order or between simulation ticks.
			foreach ( var other in deployed )
				if ( other.Suspended != null && other.Cable == cable && other.Source.Team == team )
					trip.Elapsed = Math.Min( trip.Elapsed, other.Elapsed + (other.Start - trip.Start) * step / ride - .11f );
		}

		var slug = (medic ? "medic_trooper" : "trooper") + (team == 2 ? "_ally" : "");
		var prefab = PrefabFile.Load( DeadlockMounts.Path( $"entities/npcs/{slug}.prefab" ) );
		if ( prefab is null ) return false;
		var actor = trip.Actor = GameObject.Clone( prefab, new CloneConfig
		{
			Transform = new Transform( start, source.Anchor.WorldRotation ), StartEnabled = false
		} );
		if ( !actor.IsValid() ) return false;
		// A rider body, not a structure: the landing probes ignore "unit" so a trooper standing on a spot
		// does not block the next one, while everything the loader spawns as an objective stays solid.
		actor.Tags.Add( "unit" );
		if ( actor.GetComponent<MountedLaneTrooper>( true ) is not { } npc ) { actor.Destroy(); return false; }
		trip.Unit = npc;
		npc.AssignLane( this, index, team );
		if ( RoundLive )
		{
			GetComponent<DeadlockRift>()?.Empower( npc, team );
			// Trooper damage grows with the round at the rate its own kind declares; only the medic has one.
			// The pit and rift buffs multiply on top, and the objective damage bonus rides the round clock.
			float growth = npc.GrowthPerMinute;
			float damage = growth > 0 ? 1 + MathF.Min( 100, RoundSeconds / 60f * growth ) * .01f : 1;
			npc.Health = npc.MaxHealth *= WaveHealth;
			npc.LaneDps *= damage;
			npc.ContactDamage *= damage;
			npc.VsDamageScale *= damage;
			npc.ObjectiveDamageScale = SiegeMultiplier;
			if ( ShrineDown( team ) ) npc.BecomeSuperTrooper();
			if ( pit.IsValid() ) npc.Health = npc.MaxHealth *= pit.WaveScale( team );
		}
		if ( trip.Cable != null || delay > 0 )
		{
			// The prefab's visual child can ride (or idle out the intro muster)
			// while the ground controller, collision, senses and abilities wait
			// for a clear landing or a released lane. A held trooper keeps its
			// animator so the muster idles in place; the ride freezes it as before.
			// The trooper itself is not in that set: the game's troopers are named, counted and drawn
			// on the tick they spawn, so a rider is held out of the lane, not out of the world.
			trip.Suspended = actor.Components.GetAll<Component>( FindMode.InSelf | FindMode.Enabled | FindMode.Disabled )
				.Where( c => c.Enabled && c != npc && (delay <= 0 || c is not MountedTrooperAnimator) ).ToArray();
			foreach ( var c in trip.Suspended ) c.Enabled = false;
			npc.SetRiding( true );
			if ( delay > 0 )
			{
				trip.HoldAnim = actor.GetComponent<MountedTrooperAnimator>( true );
				if ( trip.Cable == null ) trip.HoldUntil = Time.Now + delay;
			}
		}
		if ( !actor.NetworkSpawn( true, null ) ) { actor.Destroy(); return false; }
		deployed.Add( trip );
		return true;
	}

	private bool TryLanding( Deployment trip, out Vector3 landing ) => TryLanding( trip, 0, out landing );

	private bool TryLanding( Deployment trip, int offset, out Vector3 landing )
	{
		var path = Tracks[trip.Source.TrackIndex].Points;
		// A body standing on the spot is not blocked ground, but a structure is: the units are tagged
		// "unit" while every objective the loader spawns carries "npc", so ignoring "npc" here let a
		// rider be dropped inside a barracks. The first pass lands clear of bodies, the second ignores
		// them only, so a crowded base cannot destroy the rider that has nowhere else to land.
		for ( int pass = 0; pass < 2; pass++ )
		{
			var bodies = pass == 0 ? new[] { "trigger" } : new[] { "trigger", "player", "unit" };
			for ( int i = offset; i < Math.Min( offset + 12, path.Count ); i++ )
			{
				var at = WorldTransform.PointToWorld( trip.Source.Team == 2 ? path[i] : path[^(i + 1)] );
				var floor = Scene.Trace.Ray( at + Vector3.Up * 48, at + Vector3.Down * 128 )
					.WithoutTags( "trigger", "player", "unit" ).Run();
				if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .75f ) continue;
				landing = floor.EndPosition + Vector3.Up * 2;
				var center = landing + Vector3.Up * 55;
				var space = Scene.Trace.Box( new Vector3( 40, 40, 110 ), center, center + Vector3.Up )
					.WithoutTags( bodies ).Run();
				if ( !space.Hit && !space.StartedSolid ) return true;
			}
		}
		landing = default;
		return false;
	}

	// Sandbox may retain the GameObject after a death. Free its slot
	// immediately while allowing the death animation to finish separately.
	private void RetireDefeated()
	{
		for ( int i = deployed.Count - 1; i >= 0; i-- )
		{
			var d = deployed[i];
			if ( d.Actor.IsValid() && d.Unit.IsValid() && d.Unit.Health > 0 ) continue;
			deployed.RemoveAt( i );
			if ( !d.Actor.IsValid() ) continue;
			if ( fallen.Count >= 24 )
			{
				if ( fallen[0].Body.IsValid() ) fallen[0].Body.Destroy();
				fallen.RemoveAt( 0 );
			}
			fallen.Add( (d.Actor, Time.Now + 2f) );
		}
	}

	protected override void OnUpdate()
	{
		UpdateMatch();
		RetireDefeated();
		for ( int i = fallen.Count - 1; i >= 0; i-- )
		{
			var (body, until) = fallen[i];
			if ( body.IsValid() && Time.Now < until ) continue;
			if ( body.IsValid() ) body.Destroy();
			fallen.RemoveAt( i );
		}
		for ( int i = deployed.Count - 1; i >= 0; i-- )
		{
			var d = deployed[i];
			if ( d.Suspended == null ) continue;
			if ( d.Cable == null )
			{
				// A muster hold waits at its base anchor until the intro releases
				// the lane; a disabled anchor has nothing to hold for.
				if ( !d.Source.Anchor.IsValid() || !d.Source.Anchor.Active ) { d.Actor.Destroy(); deployed.RemoveAt( i ); continue; }
				if ( Time.Now < d.HoldUntil ) continue;
				Release( d );
				continue;
			}
			if ( d.Source.Anchor.IsValid() && d.Source.Anchor.Active && d.Rails.IsValid() && d.Rails.Active && d.Cable.Length > 0 )
			{
				Advance( d );
				continue;
			}
			// Only a cable that went away strands a ride. Everything still holding a cable
			// reaches the landing below.
			d.Actor.Destroy();
			deployed.RemoveAt( i );
		}
		ReclaimStarved();
	}

	// Three failed plans without a metre of movement is a wedge, not a long lane: the march retries
	// from the same spot every 0.6 s and the lane goes quiet with no trace. Name the lane and the
	// spot once, then put the rider back on its own track so the march can plan again.
	private const int StarvedPlans = 3;
	private float nextStarveCheck;

	private void ReclaimStarved()
	{
		if ( !Networking.IsHost || Time.Now < nextStarveCheck ) return;
		nextStarveCheck = Time.Now + .5f;
		foreach ( var d in deployed )
		{
			if ( d.Starved || !d.Actor.IsValid() ) continue;
			if ( d.Source.TrackIndex < 0 || d.Source.TrackIndex >= Tracks.Count ) continue;
			// A held or dead rider plans nothing, so the watch restarts from whatever it holds next.
			if ( d.Suspended != null || !d.Unit.IsValid() || d.Unit.Health <= 0 ) { d.Plans = -1; continue; }
			var at = d.Actor.WorldPosition;
			// Both counters mean the march could not move it: an exhausted plan and a rejected step.
			int plans = d.Unit.BlockedPlans + d.Unit.BlockedSteps;
			if ( d.Plans < 0 ) { d.Plans = plans; d.StuckAt = at; continue; }
			int failed = plans - d.Plans;
			if ( failed < StarvedPlans ) continue;
			bool moved = at.DistanceSquared( d.StuckAt ) > 32 * 32;
			d.Plans = plans;
			d.StuckAt = at;
			if ( moved ) continue;
			int lane = Tracks[d.Source.TrackIndex].Lane;
			// Only a spot its own stretch of track can carry: sending a wedged rider back to its base
			// end would undo the lane it has already walked.
			if ( TryLanding( d, NearestOffset( d ), out var landing ) )
			{
				d.Actor.WorldPosition = landing;
				d.Landing = landing;
				d.StuckAt = landing;
				Log.Warning( $"Lane {LaneName( lane )}: trooper wedged at {at} through {failed} failed marches; re-seated at {landing}." );
				// A lane that keeps re-wedging the same slot has a broken track, which one line has
				// already named. Stop walking it round a map that cannot hold it.
				if ( ++d.Reseats >= 3 ) d.Starved = true;
				continue;
			}
			d.Starved = true;
			Log.Warning( $"Lane {LaneName( lane )}: trooper wedged at {at} through {failed} failed marches, and its track offers no clear landing." );
		}
	}

	// How far along the rider's own track the ground under it sits, counted from that team's base end
	// in the direction the team walks, which is the order TryLanding probes in.
	private int NearestOffset( Deployment d )
	{
		var points = Tracks[d.Source.TrackIndex].Points;
		bool amber = d.Source.Team == 2;
		var here = WorldTransform.PointToLocal( d.Actor.WorldPosition );
		int best = 0;
		float nearest = float.MaxValue;
		for ( int i = 0; i < points.Count; i++ )
		{
			float distance = points[amber ? i : points.Count - 1 - i].DistanceSquared( here );
			if ( distance >= nearest ) continue;
			nearest = distance;
			best = i;
		}
		return best;
	}

	// The one way a held rider comes back to its body: landed, released from the muster, or a cable
	// that went away. The components it was held out of the lane with come back and the brain wakes
	// on the same tick; no exit may leave the trooper riding a cable that is no longer carrying it.
	private void Release( Deployment d )
	{
		foreach ( var c in d.Suspended ) if ( c.IsValid() ) c.Enabled = true;
		if ( d.Unit.IsValid() ) d.Unit.SetRiding( false );
		d.Suspended = null;
	}

	private void Advance( Deployment d )
	{
		float elapsed = d.Elapsed += Time.Delta;
		if ( elapsed <= 0 ) return;
		if ( d.HoldAnim.IsValid() )
		{
			// The muster's idle ends where the ride's frozen glide begins.
			d.HoldAnim.Enabled = false;
			d.HoldAnim = null;
		}
		float t = Math.Clamp( elapsed / d.Travel, 0, 1 );
		var point = WorldTransform.PointToWorld( d.Cable.Sample( d.Start + (d.End - d.Start) * t ) ) - Vector3.Up * 72;
		var next = Vector3.Lerp( d.Source.Anchor.WorldPosition, point, Math.Clamp( elapsed * 5, 0, 1 ) );
		if ( t >= 1 )
		{
			float fall = Math.Clamp( (elapsed - d.Travel) / .8f, 0, 1 );
			next = Vector3.Lerp( point, d.Landing, fall * fall );
			if ( fall >= 1 )
			{
				// The landing was probed clear at the departure and only a body can have moved onto
				// it since, which the probe ignores on its second pass. A spot that reads solid now
				// still takes the rider: the wave it belongs to must not evaporate over a re-probe.
				if ( !TryLanding( d, out next ) ) next = d.Landing;
				d.Actor.WorldPosition = next;
				Release( d );
				return;
			}
		}
		var direction = (next - d.Actor.WorldPosition).WithZ( 0 );
		if ( direction.LengthSquared > .01f ) d.Actor.WorldRotation = Rotation.LookAt( direction );
		d.Actor.WorldPosition = next;
	}

	protected override void OnDisabled()
	{
		EndMatch();
		ClearUnits();
	}

	private void ClearUnits()
	{
		foreach ( var d in fallen ) if ( d.Body.IsValid() ) d.Body.Destroy();
		fallen.Clear();
		foreach ( var d in deployed ) if ( d.Actor.IsValid() ) d.Actor.Destroy();
		deployed.Clear();
	}
}

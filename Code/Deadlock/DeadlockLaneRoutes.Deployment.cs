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
	}

	private readonly List<Deployment> deployed = [];
	private readonly List<(GameObject Body, float Until)> fallen = [];

	public MountedLaneTrooper UnitAt( Departure source )
	{
		foreach ( var trip in deployed )
			if ( trip.Source == source && trip.Unit.IsValid() && trip.Unit.Health > 0 ) return trip.Unit;
		return null;
	}

	// Manual deployment remains idempotent. Only the round clock can reinforce a live slot.
	public bool TryDeployTrooper( int team, int lane, int slot, bool medic = false ) =>
		Deploy( team, lane, slot, medic, false );

	// A positive delay holds the trooper at its base anchor for the match intro's muster.
	private bool Deploy( int team, int lane, int slot, bool medic, bool reinforce, float delay = 0 )
	{
		if ( !Active || !Networking.IsHost || Scene.IsEditor || team is not (2 or 3) ) return false;
		if ( !reinforce ) RetireDefeated();
		int index = Tracks.FindIndex( t => t.Lane == lane && t.Slot == slot );
		if ( index < 0 || Tracks[index].Points.Count < 2 ) return false;
		var source = Departures.FirstOrDefault( d => d.Team == team && d.TrackIndex == index );
		if ( source == null || !source.Anchor.IsValid() || !source.Anchor.Active ) return false;
		// Bound stalled waves per marker so a blocked lane cannot exhaust another lane's budget.
		int survivors = 0;
		foreach ( var other in deployed )
		{
			if ( other.Source != source ) continue;
			survivors++;
			if ( !reinforce || other.Suspended != null || survivors >= 3 ) return false;
		}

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
			trip.Travel = (trip.End - trip.Start) * step / 1050f;
			if ( nearest > 512 * 512 || !(trip.Travel > 0) || !TryLanding( trip, out trip.Landing ) ) return false;
			if ( delay > 0 ) trip.Elapsed = -delay;
			// Queue behind the most recent departure even when the host
			// requests the slots out of order or between simulation ticks.
			foreach ( var other in deployed )
				if ( other.Suspended != null && other.Cable == cable && other.Source.Team == team )
					trip.Elapsed = Math.Min( trip.Elapsed, other.Elapsed + (other.Start - trip.Start) * step / 1050f - .11f );
		}

		var slug = (medic ? "medic_trooper" : "trooper") + (team == 2 ? "_ally" : "");
		var prefab = PrefabFile.Load( DeadlockMounts.Path( $"entities/npcs/{slug}.prefab" ) );
		if ( prefab is null ) return false;
		var actor = trip.Actor = GameObject.Clone( prefab, new CloneConfig
		{
			Transform = new Transform( start, source.Anchor.WorldRotation ), StartEnabled = false
		} );
		if ( !actor.IsValid() ) return false;
		if ( actor.GetComponent<MountedLaneTrooper>( true ) is not { } npc ) { actor.Destroy(); return false; }
		trip.Unit = npc;
		npc.AssignLane( this, index, team );
		if ( RoundLive )
		{
			GetComponent<DeadlockRift>()?.Empower( npc, team );
			// Later waves field tougher troopers. The pit and rift buffs multiply on top.
			npc.Health = npc.MaxHealth *= WaveHealth;
			npc.LaneDps *= WaveDamage;
			npc.ContactDamage *= WaveDamage;
			npc.VsDamageScale *= WaveDamage;
			if ( pit.IsValid() ) npc.Health = npc.MaxHealth *= pit.WaveScale( team );
		}
		if ( trip.Cable != null || delay > 0 )
		{
			// The prefab's visual child can ride (or idle out the intro muster)
			// while the ground controller, collision, senses and abilities wait
			// for a clear landing or a released lane. A held trooper keeps its
			// animator so the muster idles in place; the ride freezes it as before.
			trip.Suspended = actor.Components.GetAll<Component>( FindMode.InSelf | FindMode.Enabled | FindMode.Disabled )
				.Where( c => c.Enabled && (delay <= 0 || c is not MountedTrooperAnimator) ).ToArray();
			foreach ( var c in trip.Suspended ) c.Enabled = false;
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

	private bool TryLanding( Deployment trip, out Vector3 landing )
	{
		var path = Tracks[trip.Source.TrackIndex].Points;
		for ( int i = 0; i < Math.Min( 12, path.Count ); i++ )
		{
			var at = WorldTransform.PointToWorld( trip.Source.Team == 2 ? path[i] : path[^(i + 1)] );
			var floor = Scene.Trace.Ray( at + Vector3.Up * 48, at + Vector3.Down * 128 )
				.WithoutTags( "trigger", "player", "npc" ).Run();
			if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .75f ) continue;
			landing = floor.EndPosition + Vector3.Up * 2;
			var center = landing + Vector3.Up * 55;
			var space = Scene.Trace.Box( new Vector3( 40, 40, 110 ), center, center + Vector3.Up ).WithoutTags( "trigger" ).Run();
			if ( !space.Hit && !space.StartedSolid ) return true;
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
				foreach ( var c in d.Suspended ) if ( c.IsValid() ) c.Enabled = true;
				d.Suspended = null;
				continue;
			}
			if ( d.Source.Anchor.IsValid() && d.Source.Anchor.Active && d.Rails.IsValid() && d.Rails.Active && d.Cable.Length > 0 && Advance( d ) ) continue;
			d.Actor.Destroy();
			deployed.RemoveAt( i );
		}
	}

	private bool Advance( Deployment d )
	{
		float elapsed = d.Elapsed += Time.Delta;
		if ( elapsed <= 0 ) return true;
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
				if ( !TryLanding( d, out next ) ) return false;
				d.Actor.WorldPosition = next;
				foreach ( var c in d.Suspended ) if ( c.IsValid() ) c.Enabled = true;
				d.Suspended = null;
				return true;
			}
		}
		var direction = (next - d.Actor.WorldPosition).WithZ( 0 );
		if ( direction.LengthSquared > .01f ) d.Actor.WorldRotation = Rotation.LookAt( direction );
		d.Actor.WorldPosition = next;
		return true;
	}

	protected override void OnDisabled()
	{
		DropIntroAudio();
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

using System;

namespace Deadlock;

public sealed partial class DeadlockZiplines
{
	// X is the last stop owned from the start. Y is the first owned from the end.
	// A default pair means unrestricted practice. Lane 1 starts at the opposite base.
	[Sync( SyncFlags.FromHost )] public Vector2 Yellow { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector2 Blue { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector2 Purple { get; private set; }
	private Vector2 shownYellow, shownBlue, shownPurple;

	private Vector2 Limits( int lane ) => lane switch { 1 => Yellow, 4 => Blue, 6 => Purple, _ => default };

	private void SetLimits( int lane, Vector2 limits )
	{
		switch ( lane )
		{
			case 1: Yellow = limits; break;
			case 4: Blue = limits; break;
			case 6: Purple = limits; break;
		}
	}

	internal void ResetControl( bool live )
	{
		if ( !Networking.IsHost ) return;
		Yellow = Blue = Purple = default;
		if ( !live ) return;
		foreach ( var track in Tracks )
		{
			var nodes = track.Nodes;
			if ( nodes.Count < 2 || nodes[0].Team is not (2 or 3) || nodes[^1].Team != 5 - nodes[0].Team ) continue;
			int a = 0, b = nodes.Count - 1;
			while ( nodes[a + 1].Team == nodes[0].Team ) a++;
			while ( nodes[b - 1].Team == nodes[^1].Team ) b--;
			SetLimits( track.Lane, new Vector2( a, b ) );
		}
	}

	// Host rule: a fallen guard yields its stretch up to the next defended stop.
	// Only a fresh guard defeat can move the boundary. Destruction of one of a
	// pair of watchers does not open their stop while the other is still alive.
	internal void GuardDown( int lane, int defending, string name, Func<string, bool> defended )
	{
		// The stop a guard holds stays shut while any other guard of the same name still stands: a barracks
		// pair shares one cable node, so the stretch it anchors opens on the second kill, not the first.
		if ( !Networking.IsHost || string.IsNullOrEmpty( name ) || Limits( lane ) == Vector2.Zero || defended( name ) ) return;
		var track = Tracks.Find( t => t.Lane == lane );
		if ( track == null ) return;
		var nodes = track.Nodes;
		int index = nodes.FindIndex( n => n.Team == defending && n.Guard == name && n.Capturable );
		if ( index < 0 ) return;
		int step = nodes[0].Team == defending ? -1 : 1;
		int edge = index;
		while ( edge + step >= 0 && edge + step < nodes.Count )
		{
			var next = nodes[edge + step];
			if ( !next.Capturable || next.Team != defending ||
				(!string.IsNullOrEmpty( next.Guard ) && defended( next.Guard )) ) break;
			edge += step;
		}
		int left = step < 0 ? edge - 1 : edge;
		if ( left >= 0 && left + 1 < nodes.Count ) SetLimits( lane, new Vector2( left, left + 1 ) );
	}

	public bool CanRide( Track track, int team, float distance )
	{
		if ( track == null || !(distance >= 0 && distance <= track.Length) || track.stops.Count < 2 ) return false;
		var limits = Limits( track.Lane );
		if ( limits == Vector2.Zero ) return true;
		// A guard at the cable's last stop takes the whole lane: the frontier then sits one past the
		// final stop, which is the owning side's stretch, not a lane neither side may ride.
		if ( team is 2 or 3 && limits.y >= track.stops.Count ) return team == track.Nodes[0].Team;
		if ( team is not (2 or 3) || !(limits.x >= 0 && limits.y > limits.x && limits.y < track.stops.Count) ) return false;
		if ( team == track.Nodes[0].Team ) return distance <= track.stops[(int)limits.x];
		return team == track.Nodes[^1].Team && distance >= track.stops[(int)limits.y];
	}

	private Gradient CableColors( Track track )
	{
		var limits = Limits( track.Lane );
		if ( limits == Vector2.Zero || !(limits.x >= 0 && limits.y > limits.x && limits.y < track.stops.Count) )
			return new Gradient( new Gradient.ColorFrame( 0, track.Tint ), new Gradient.ColorFrame( 1, track.Tint ) );
		Color Side( int team ) => team == 2 ? new Color( 1f, .57f, .13f ) : new Color( .28f, .65f, 1f );
		var start = Side( track.Nodes[0].Team );
		var end = Side( track.Nodes[^1].Team );
		float a = track.stops[(int)limits.x] / track.Length;
		float b = track.stops[(int)limits.y] / track.Length;
		float blend = Math.Min( .004f, (b - a) * .25f );
		var neutral = track.Tint * .36f;
		return new Gradient( new Gradient.ColorFrame( 0, start ), new Gradient.ColorFrame( a, start ),
			new Gradient.ColorFrame( a + blend, neutral ), new Gradient.ColorFrame( b - blend, neutral ),
			new Gradient.ColorFrame( b, end ), new Gradient.ColorFrame( 1, end ) );
	}

	private void UpdateCableColors()
	{
		if ( shownYellow == Yellow && shownBlue == Blue && shownPurple == Purple ) return;
		foreach ( var (track, line) in cables )
			if ( line.IsValid() ) line.Color = CableColors( track );
		shownYellow = Yellow;
		shownBlue = Blue;
		shownPurple = Purple;
	}
}

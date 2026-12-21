using System;

namespace Deadlock;

/// <summary>Local waypoints for idle NPCs. Ground clearance and movement stay with the NPC controller.</summary>
[Hide]
public sealed partial class DeadlockLaneRoutes : Component
{
	public sealed class Track
	{
		[Property] public int Lane { get; set; }
		[Property] public int Slot { get; set; }
		[Property] public int NodeCount { get; set; }
		[Property] public List<Vector3> Points { get; set; } = [];
	}

	[Property] public List<Track> Tracks { get; set; } = [];

	// trooper_base's m_flSquadDistance: the gap the game keeps between the troopers of one lane
	// squad. Zero leaves every slot on the track itself.
	[Property] public float SquadDistance { get; set; }

	// The cable's own ride speed, which the two zipline-speed modifiers scale.
	public const float CableSpeed = 1050;

	/// <summary>Pass -1 to acquire the closest slot. Keep the returned index across combat detours.</summary>
	public bool TryGuide( Vector3 position, bool reverse, ref int lane, out Vector3 destination ) =>
		TryGuide( position, reverse, ref lane, out destination, out _ );

	internal bool TryGuide( Vector3 position, bool reverse, ref int lane, out Vector3 destination, out bool arrived, bool escort = false, int retry = 0 )
	{
		arrived = false;
		destination = position;
		if ( !Active || lane < -1 || lane >= Tracks.Count ) return false;
		var transform = WorldTransform;
		var local = transform.PointToLocal( position );
		if ( !float.IsFinite( local.LengthSquared ) ) return false;

		// A new actor must be close to street level. A returning actor can rejoin its original slot.
		var best = lane < 0 && !escort ? 320f * 320f : 1600f * 1600f;
		int selected = -1, edge = 0;
		var nearest = Vector3.Zero;
		for ( int i = 0; i < Tracks.Count; i++ )
		{
			if ( lane >= 0 && lane != i ) continue;
			var points = Tracks[i].Points;
			for ( int j = 1; j < points.Count; j++ )
			{
				var a = points[j - 1];
				var delta = points[j] - a;
				if ( delta.LengthSquared < 0.001f ) continue;
				var t = Math.Clamp( (local - a).Dot( delta ) / delta.LengthSquared, 0, 1 );
				var foot = a + delta * t;
				var error = local.DistanceSquared( foot );
				// The larger rejoin radius applies horizontally. Don't pull an actor
				// on a different floor toward a waypoint directly overhead.
				if ( !(error < best) || MathF.Abs( foot.z - local.z ) > (escort && lane >= 0 ? 384 : 128) ) continue;
				best = error;
				selected = i;
				edge = j;
				nearest = foot;
			}
		}
		if ( selected < 0 ) return false;

		lane = selected;
		var track = Tracks[selected].Points;
		var endpoint = reverse ? track[0] : track[^1];
		arrived = escort ? (local - endpoint).WithZ( 0 ).LengthSquared < 29 * 29 && MathF.Abs( local.z - endpoint.z ) < 128
			: local.DistanceSquared( endpoint ) < 24 * 24;
		if ( arrived ) return false;
		// Short goals let a returning actor respond to new contacts and keep
		// the steering direction aimed at the lane instead of cutting a corner.
		if ( !escort && best > 220f * 220f )
		{
			destination = transform.PointToWorld( local + (nearest - local).Normal * 220f );
			return true;
		}
		var target = nearest;
		// An escort joins from the side of the street. Lead the entry toward
		// the opposing base so the closest projection cannot pull it backwards.
		float remaining = escort ? (retry % 3) switch { 1 => 640, 2 => 1440, _ => 1040 } : 220;
		for ( int j = reverse ? edge - 1 : edge; j >= 0 && j < track.Count; j += reverse ? -1 : 1 )
		{
			var distance = target.Distance( track[j] );
			if ( distance >= remaining )
			{
				target = Vector3.Lerp( target, track[j], remaining / distance );
				break;
			}
			remaining -= distance;
			target = track[j];
		}
		// Open paths terminate at the far base. Never wrap or swap to a neighboring lane.
		if ( (target - local).WithZ( 0 ).LengthSquared < 24 * 24 ) return false;
		destination = transform.PointToWorld( escort ? target : SlotLine( selected, nearest, target ) );
		return true;
	}

	// A lane slot's own line: m_flSquadDistance either side of the track, so the four troopers of
	// a wave advance abreast instead of standing on one guide point. The slots are centred on the
	// track rather than trailing off one side, and a line with no standable ground under it keeps
	// the slot on the track, which the landing probe already proved. Escorts leave for a capture
	// point rather than walking a lane, so their goal stays where it is.
	private Vector3 SlotLine( int track, Vector3 from, Vector3 to )
	{
		float reach = Math.Clamp( SquadDistance, 0, 512 );
		if ( reach <= 0 ) return to;
		int slots = 0;
		foreach ( var other in Tracks )
			if ( other.Lane == Tracks[track].Lane ) slots++;
		float side = (Tracks[track].Slot - (slots - 1) * .5f) * reach;
		if ( MathF.Abs( side ) < .5f ) return to;
		var forward = (to - from).WithZ( 0 );
		if ( forward.LengthSquared < 1 ) return to;
		var line = to + Vector3.Cross( Vector3.Up, forward.Normal ) * side;
		return Standable( line ) ? line : to;
	}

	// The same ground the landing probe takes: walkable, level with the track, and clear for a body.
	// Troopers are tagged "unit" so four abreast do not reject each other's lines.
	private bool Standable( Vector3 local )
	{
		var at = WorldTransform.PointToWorld( local );
		var floor = Scene.Trace.Ray( at + Vector3.Up * 48, at + Vector3.Down * 128 )
			.WithoutTags( "trigger", "player", "unit" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .75f ) return false;
		if ( floor.EndPosition.z - at.z is < -96 or > 64 ) return false;
		var center = floor.EndPosition + Vector3.Up * 57;
		var space = Scene.Trace.Box( new Vector3( 40, 40, 110 ), center, center + Vector3.Up )
			.WithoutTags( "trigger", "player", "unit" ).Run();
		return !space.Hit && !space.StartedSolid;
	}
}

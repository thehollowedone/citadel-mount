using Deadlock;
using System;
using System.Text.Json;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildLaneRoutes( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		DeadlockLaneRoutes routes = null;
		var keys = new HashSet<(int, int)>();
		foreach ( var (entity, marker) in entities.Where( x => x.Entity.Classname == "lane_marker_path" )
			.OrderBy( x => x.Entity.GetInt( "LaneNum" ) ).ThenBy( x => x.Entity.GetInt( "LaneSlot" ) ) )
		{
			var lane = entity.GetInt( "LaneNum", -1 );
			var slot = entity.GetInt( "LaneSlot", -1 );
			if ( lane is not (1 or 4 or 6) || slot is < 0 or > 3 || keys.Contains( (lane, slot) ) ) continue;
			var track = ReadLaneTrack( entity.GetString( "pathNodes" ), marker.LocalTransform );
			if ( track is null ) continue;
			keys.Add( (lane, slot) );
			track.Lane = lane;
			track.Slot = slot;
			routes ??= root.Components.Create<DeadlockLaneRoutes>();
			routes.Tracks.Add( track );
		}

		if ( routes is null ) return;
		// Sandbox economy target. Two complete four-trooper waves buy a first-tier passive.
		if ( Host.ItemPrice( 1 ) is > 0 and var price ) routes.TrooperSouls = Math.Clamp( price / 8, 1, 10000 );
		if ( Host.GetVData( "m_ObjectiveParams" ) is { } rewards )
		{
			routes.GuardianSouls = rewards.GetInt32( "m_nTier1GoldKill" );
			routes.WalkerSouls = rewards.GetInt32( "m_nTier2GoldKill" );
			routes.WatcherSouls = rewards.GetInt32( "m_nBaseGuardiansGoldKill" );
			routes.ShrineSouls = rewards.GetInt32( "m_nShrinesGoldKill" );
			routes.NearShare = rewards.GetInt32( "m_NearPlayerSplitPct" );
			routes.SiegeStart = rewards.GetFloat( "m_flTrooperObjectiveDamageBonusStartTime" );
			routes.SiegeEnd = rewards.GetFloat( "m_flTrooperObjectiveDamageBonusEndTime" );
			routes.SiegeBonus = rewards.GetFloat( "m_flTrooperObjectiveDamageBonusMaxPct" );
		}
		foreach ( var batch in entities.Where( x => x.Entity.Classname == "info_trooper_spawn" )
			.GroupBy( x => (Team: x.Entity.GetInt( "teamnumber" ), Lane: x.Entity.GetInt( "LaneNum" )) ) )
		{
			var (team, lane) = batch.Key;
			if ( team is not (2 or 3) || batch.Count() != 4 || routes.Tracks.Count( t => t.Lane == lane ) != 4 ) continue;
			// No slot is stored on the spawn. Assign the front of each queue first.
			int slot = 0;
			foreach ( var (source, marker) in batch.OrderBy( x => x.GameObject.LocalPosition.y * (team == 2 ? -1 : 1) ) )
			{
				routes.Departures.Add( new DeadlockLaneRoutes.Departure
				{
					Anchor = marker, Team = team, TrackIndex = routes.Tracks.FindIndex( t => t.Lane == lane && t.Slot == slot ),
					Level = source.GetInt( "TrooperLevel" ), GroundOnly = source.GetBool( "DisableZiplining" )
				} );
				slot++;
			}
		}
	}

	private static DeadlockLaneRoutes.Track ReadLaneTrack( string text, Transform marker )
	{
		// Hammer serializes each row as position, incoming handle and outgoing handle, with trailing commas.
		if ( text is not { Length: > 0 and <= 32768 } ) return null;
		float[][] rows;
		try
		{
			rows = JsonSerializer.Deserialize<float[][]>( text, new JsonSerializerOptions { AllowTrailingCommas = true, MaxDepth = 3 } );
		}
		catch ( JsonException ) { return null; }
		if ( rows is not { Length: >= 2 and <= 128 } ||
			rows.Any( row => row is not { Length: 9 } || row.Any( x => !float.IsFinite( x ) || MathF.Abs( x ) > 65536 ) ) )
			return null;

		static Vector3 Read( float[] row, int index ) => new( row[index], row[index + 1], row[index + 2] );
		var track = new DeadlockLaneRoutes.Track { NodeCount = rows.Length };
		var a = marker.PointToWorld( Read( rows[0], 0 ) );
		track.Points.Add( a );
		for ( int i = 1; i < rows.Length; i++ )
		{
			var prev = Read( rows[i - 1], 0 );
			var next = Read( rows[i], 0 );
			var b = marker.PointToWorld( prev + Read( rows[i - 1], 6 ) );
			var c = marker.PointToWorld( next + Read( rows[i], 3 ) );
			var d = marker.PointToWorld( next );
			var length = a.Distance( b ) + b.Distance( c ) + c.Distance( d );
			if ( !float.IsFinite( length ) || length > 4096 || a.DistanceSquared( d ) < 1 ) return null;
			int steps = Math.Clamp( (int)MathF.Ceiling( length / 64 ), 4, 64 );
			for ( int j = 1; j <= steps; j++ )
			{
				float t = (float)j / steps, s = 1 - t;
				track.Points.Add( a * (s * s * s) + b * (3 * s * s * t) + c * (3 * s * t * t) + d * (t * t * t) );
			}
			a = d;
		}
		return track;
	}
}

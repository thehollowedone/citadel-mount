using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildZiplines( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_midtown" or "dl_hideout") ) return;
		var paths = entities.Where( x => x.Entity.Classname == "citadel_zipline_path" )
			.ToLookup( x => x.Entity.GetString( "hammerUniqueId" ) );
		var groups = entities.Where( x => x.Entity.Classname == "citadel_zipline_path_node" )
			.GroupBy( x => x.Entity.GetString( "path_uniqueid" ) );
		DeadlockZiplines network = null;
		foreach ( var group in groups )
		{
			// Lane numbers can repeat. Only the Hammer ID links an ordered set of nodes to a path.
			if ( string.IsNullOrWhiteSpace( group.Key ) || paths[group.Key].Count() != 1 ) continue;
			var path = paths[group.Key].First().Entity;
			if ( !path.GetBool( "start_active" ) ) continue;
			var nodes = group.OrderBy( x => x.Entity.GetInt( "path_Index", -1 ) ).ToArray();
			if ( nodes.Length is < 2 or > 128 || nodes.Where( (x, i) =>
				x.Entity.GetInt( "path_Index", -1 ) != i || !x.Entity.GetBool( "Enabled" ) ||
				x.Entity.GetBool( "one_way" ) || x.Entity.GetFloat( "speed_multiplier", 1 ) != 1 ||
				x.GameObject.Parent != root ).Any() ) continue;

			var color = path.GetVector( "color_tint", 3, [255, 255, 255] );
			var track = new DeadlockZiplines.Track
			{
				Lane = path.GetInt( "lane_number" ),
				Tint = new Color( color[0] / 255, color[1] / 255, color[2] / 255 ),
			};
			foreach ( var (node, go) in nodes )
			{
				var a = node.GetVector( "in_tangent_local", 3 );
				var b = node.GetVector( "out_tangent_local", 3 );
				if ( a is null || b is null ) break;
				var pose = go.LocalTransform;
				track.Nodes.Add( new DeadlockZiplines.Node
				{
					Point = pose.Position,
					In = pose.PointToWorld( new Vector3( a[0], a[1], a[2] ) ),
					Out = pose.PointToWorld( new Vector3( b[0], b[1], b[2] ) ),
					AllowLatch = !node.GetBool( "disable_zipping_to" ),
					Team = node.GetInt( "teamnumber" ),
					Capturable = node.GetBool( "capturable" ),
					Guard = node.GetString( "guard_boss_name" ),
					Secondary = node.GetString( "secondary_guard_boss_name" ),
					Tertiary = node.GetString( "tertiary_guard_boss_name" ),
					ToBase = node.GetFloat( "speed_multiplier_to_base_bonus" ),
					FromBase = node.GetFloat( "speed_multiplier_from_base_bonus" )
				} );
			}
			if ( track.Nodes.Count != nodes.Length || !track.Prepare() ) continue;
			network ??= root.Components.Create<DeadlockZiplines>();
			network.Tracks.Add( track );
		}
	}
}

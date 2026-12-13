using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildTunnels( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_midtown" ) return;
		var nodes = entities.Where( x => x.Entity.Classname == "citadel_tunnel_node" && x.Entity.TargetName.Length > 0 )
			.GroupBy( x => x.Entity.TargetName, StringComparer.OrdinalIgnoreCase )
			.Where( g => g.Count() == 1 ).ToDictionary( g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase );
		foreach ( var group in entities.Where( x => x.Entity.Classname == "citadel_tunnel_trigger" &&
			!x.Entity.GetBool( "StartDisabled" ) && string.IsNullOrEmpty( x.Entity.GetString( "filtername" ) ) )
			.GroupBy( x => x.Entity.GetInt( "tunnel_id", -1 ) ) )
		{
			if ( group.Key < 0 ) continue;
			var volumes = group.Select( x => x.GameObject.GetComponent<ModelCollider>() )
				.Where( x => x is { IsTrigger: true } ).ToList();
			if ( volumes.Count == 0 ) continue;
			var links = new List<DeadlockTunnel.Link>();
			foreach ( var (node, start) in nodes.Values )
			{
				if ( node.GetInt( "tunnel_id", -1 ) != group.Key ) continue;
				for ( int slot = 1; slot <= 3; slot++ )
				{
					var name = node.GetString( $"connecting_node_0{slot}" );
					if ( string.IsNullOrEmpty( name ) || !nodes.TryGetValue( name, out var end ) ||
						end.Entity.GetInt( "tunnel_id", -1 ) != group.Key || end.GameObject == start ) continue;
					// Exit nodes need not link back, and several names have no matching node.
					if ( links.Any( x => x.A == end.GameObject && x.B == start || x.B == end.GameObject && x.A == start ) ) continue;
					links.Add( new() { A = start, B = end.GameObject } );
				}
			}
			if ( links.Count == 0 ) continue;
			var root = group.First().GameObject.Parent;
			var tunnel = root.Components.Create<DeadlockTunnel>();
			tunnel.Routes = root.GetComponent<DeadlockSmallRoute>();
			tunnel.Volumes = volumes;
			tunnel.Links = links;
		}
	}
}

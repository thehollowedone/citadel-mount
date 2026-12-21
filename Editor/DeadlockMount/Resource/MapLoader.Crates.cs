using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// The map's item crates. Midtown ships six item_crate_spawn entities; each one becomes a
	/// DeadlockItemCrate that opens on the game's clock (citadel_crate_spawn_initial_delay and
	/// citadel_crate_respawn_interval), so the map's placement decides where and the round decides when.
	/// </summary>
	private void BuildItemCrates( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		int built = 0;
		foreach ( var (entity, _) in entities )
		{
			if ( !entity.Classname.Equals( "item_crate_spawn", StringComparison.OrdinalIgnoreCase ) ) continue;
			var origin = entity.GetVector( "origin", 3, [0, 0, 0] );
			var crate = new GameObject( true, "Item Crate" );
			crate.SetParent( root, false );
			crate.WorldPosition = new Vector3( origin[0], origin[1], origin[2] );
			var component = crate.Components.Create<DeadlockItemCrate>();
			component.Slot = entity.GetInt( "objective_position" );
			component.LootType = entity.GetInt( "loot_type" );
			built++;
		}
		if ( built > 0 )
			Log.Info( $"{mapName}: {built} item crate spawn(s)." );
	}
}

using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private static void BuildLaneShops( List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		// A lane prefab's name and its interior prefab's name can differ. Resolve the
		// associated relay and then use the pulse's own fixup prefix for both children.
		var relays = entities.Where( x => x.Entity.Classname == "point_pulse" &&
			x.Entity.GetString( "graph_def" ) == "pulse/maps/prefabs/shop.vpulse" &&
			x.Entity.GetBool( "prefab_relay_interface" ) )
			.ToLookup( x => x.Entity.GetString( "_procedural_connection_world_target" ), x => x.Entity );
		foreach ( var (entity, source) in entities )
		{
			var zone = entity.Classname == "trigger_item_shop_safe_zone";
			if ( !source.Enabled || (!zone && entity.Classname != "info_super_trooper_spawn") ) continue;
			var defender = source.GetComponent<DeadlockPracticeTarget>();
			if ( !zone && !defender.IsValid() ) continue;
			EntityConnection Wire( string output, string input ) => entity.Connections.FirstOrDefault( x =>
				x.Output == output && x.Input == input && x.Delay == 0 && x.TimesToFire == -1 && string.IsNullOrEmpty( x.Parameter ) );
			var link = zone ? Wire( "OnContested", "InputDisable" ) : Wire( "OnTrooperKilled", "InputKill" );
			if ( link?.Target is not { Length: > 0 } name || (zone && Wire( "OnNotContested", "InputEnable" )?.Target != name) ||
				!byName.TryGetValue( name, out var prefab ) || prefab.GetComponent<DeadlockEntity>() is not { Classname: "point_prefab" } parent ||
				parent.Get( "prefab_associated_relay" ) is not { Length: > 0 } relay ) continue;
			var graph = relays[relay].FirstOrDefault();
			if ( graph?.GetString( "_entname_fixup_prefix" ) is not { Length: > 0 } prefix ||
				!byName.TryGetValue( prefix + "shop_item_trigger", out var trigger ) ||
				trigger.GetComponent<DeadlockEntity>()?.Classname != "trigger_item_shop" || !trigger.Enabled ||
				!byName.TryGetValue( prefix + "shop_prop", out var prop ) ||
				prop.GetComponent<DeadlockEntity>()?.Classname != "citadel_shop_prop_dynamic" ||
				prop.GetComponent<SkinnedModelRenderer>() is not { } skin ) continue;

			if ( zone )
			{
				source.NetworkMode = NetworkMode.Object;
				source.Network.Flags |= NetworkFlags.NoTransformSync;
			}
			var shop = source.Components.Create<DeadlockLaneShop>();
			shop.Defender = defender;
			shop.ItemTrigger = trigger;
			shop.Skin = skin;
			shop.SafeZone = zone;
		}
	}
}

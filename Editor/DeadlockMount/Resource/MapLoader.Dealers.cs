using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private static void BindDealerTemplates( List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		var props = entities.Where( x => x.Entity.Classname == "citadel_prop_dynamic" && x.Entity.Values.ContainsKey( "_template_lump_ent_index" ) )
			.ToLookup( x => x.Entity.TargetName, x => x.GameObject );
		foreach ( var (entity, trigger) in entities )
		{
			if ( entity.Classname != "citadel_trigger_corrupted_item_shop" ) continue;
			var wire = entity.Connections.FirstOrDefault( x => x.Output == "OnItemLimitChanged" && x.Input == "InputOpen" &&
				x.Delay == 0 && x.TimesToFire == -1 && string.IsNullOrEmpty( x.Parameter ) );
			if ( wire?.Target is not { Length: > 0 } target || !byName.TryGetValue( target, out var pulse ) ) continue;
			var graph = pulse.GetComponent<DeadlockEntity>();
			if ( graph?.Get( "graph_def" ) != "pulse/maps/prefabs/gameplay/souls_dealer.vpulse" ||
				graph.Get( "_entname_fixup_prefix" ) is not { Length: > 0 } prefix ||
				!byName.TryGetValue( prefix + "souls_dealer_item_template", out var items ) ||
				!byName.TryGetValue( prefix + "souls_dealer_closed_template", out var closed ) ||
				!byName.TryGetValue( prefix + "souls_dealer_door_closed", out var shutter ) ||
				!byName.TryGetValue( prefix + "souls_dealer_fx", out var glow ) ) continue;

			// Template members carry local transforms, unlike ordinary entity parents.
			void Attach( GameObject anchor, string slot )
			{
				if ( anchor.GetComponent<DeadlockEntity>()?.Get( slot ) is not { Length: > 0 } name ) return;
				foreach ( var prop in props[name] ) prop.SetParent( anchor, false );
			}
			Attach( items, "Template01" );
			Attach( items, "Template02" );
			Attach( closed, "Template01" );
			var shop = trigger.Components.Create<DeadlockDealer>();
			shop.Items = items;
			shop.ClosedSign = closed;
			shop.Shutter = shutter;
			shop.Glow = glow;
			shop.Volume = trigger.GetComponent<ModelCollider>( true );
			// The round controls availability. Start closed in practice.
			items.Enabled = glow.Enabled = false;
		}
	}
}

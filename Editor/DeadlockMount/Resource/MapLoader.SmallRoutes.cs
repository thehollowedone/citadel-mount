using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private static void BuildSmallRoutes( List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		// Each prefab has two grate faces with the same name. byName alone loses the second one.
		var faces = entities.Where( x => x.Entity.Classname == "prop_dynamic" )
			.ToLookup( x => x.Entity.TargetName, x => x.GameObject );
		DeadlockSmallRoute routes = null;
		foreach ( var (entity, trigger) in entities )
		{
			if ( entity.Classname != "citadel_passthrough_fake_wall" ) continue;
			var open = entity.Connections.FirstOrDefault( x => x.Output == "OnOpen" && x.Input == "InputOpen" && x.Delay == 0 );
			if ( open?.Target is not { Length: > 0 } target || !byName.TryGetValue( target, out var pulse ) ||
				!entity.Connections.Any( x => x.Target == target && x.Output == "OnClose" && x.Input == "InputClose" && x.Delay == 0 ) )
				continue;
			var graph = pulse.GetComponent<DeadlockEntity>();
			if ( graph?.Classname != "point_pulse" || graph.Get( "graph_def" ) != "pulse/maps/prefabs/gameplay/small_route.vpulse" ||
				graph.Get( "_entname_fixup_prefix" ) is not { Length: > 0 } prefix ||
				!byName.TryGetValue( prefix + "blocker_brush", out var brush ) ||
				brush.GetComponent<DeadlockEntity>()?.Classname != "func_brush" ) continue;
			var pair = faces[prefix + "blocker_prop"].ToList();
			float radius = entity.GetFloat( "trigger_distance_meters" ) * DeadlockHeroData.UnitsPerMeter;
			if ( pair.Count != 2 || !float.IsFinite( radius ) || radius <= 0 ) continue;

			// small_route.vpulse GraphStart disables the brush and both props permanently lose collision.
			brush.Enabled = false;
			foreach ( var face in pair )
			{
				if ( face.GetComponent<ModelCollider>() is { } collider ) collider.Enabled = false;
				face.Enabled = false;
			}
			routes ??= trigger.Parent.Components.Create<DeadlockSmallRoute>();
			routes.Entrances.Add( new()
			{
				Trigger = trigger, Brush = brush, Faces = pair, Radius = radius,
				AllowAnyone = entity.GetBool( "allow_anyone" ), AllowTiny = entity.GetBool( "allow_tiny_characters" )
			} );
		}
	}
}

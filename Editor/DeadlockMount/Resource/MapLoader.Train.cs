using Deadlock;
using System;
using System.Globalization;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildTrain( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		if ( mapName != "dl_hideout" ) return;
		var path = entities.FirstOrDefault( x => x.Entity.Classname == "path_mover"
			&& x.Entity.TargetName.EndsWith( "path_winter_train_track", StringComparison.OrdinalIgnoreCase ) ).Entity;
		if ( path is null || !path.GetBool( "closed_loop" ) || path.GetString( "hammerUniqueId" ) is not { Length: > 0 } id ) return;
		var movers = entities.Where( x => x.Entity.Classname == "func_mover" && x.Entity.GetString( "path_name" ) == path.TargetName ).ToList();
		var engine = movers.FirstOrDefault( x => string.IsNullOrEmpty( x.Entity.GetString( "follow_other_mover_entity" ) ) ).Entity;
		if ( engine is null || !byName.TryGetValue( engine.TargetName, out var locomotive ) ) return;

		// Every shipped mover is move_type 0 with starts_moving 1, so a map naming either other value runs a
		// route nothing in the game exercises; the mover that carries it is named rather than left to look broken.
		var travel = engine.GetInt( "move_type" ) switch
		{
			1 => DeadlockTrain.Travel.Oscillate,
			2 => DeadlockTrain.Travel.StopAtEnd,
			_ => DeadlockTrain.Travel.Loop,
		};
		var startsMoving = engine.GetBool( "starts_moving", true );
		if ( travel != DeadlockTrain.Travel.Loop )
			Log.Warning( $"{mapName}: train '{engine.TargetName}' names move_type {engine.GetInt( "move_type" )}, so it travels {travel}; no shipped map carries this." );
		if ( !startsMoving )
			Log.Warning( $"{mapName}: train '{engine.TargetName}' names starts_moving 0, so it stands at zero speed until a Start input; no shipped map carries this." );

		var track = new List<DeadlockTrain.Node>();
		foreach ( var (node, point) in entities.Where( x => x.Entity.Classname == "path_node_mover" && x.Entity.GetString( "path_uniqueid" ) == id )
			.OrderBy( x => x.Entity.GetInt( "path_Index" ) ) )
		{
			if ( node.GetInt( "path_Index" ) != track.Count ) return;
			Vector3 Handle( string key )
			{
				var v = node.GetVector( key, 3, [0, 0, 0] );
				return point.LocalRotation * new Vector3( v[0], v[1], v[2] );
			}

			var output = node.Connections.FirstOrDefault( x => x.Output == "OnPassThroughForward" && x.Input == "SetSpeed" && x.Target == engine.TargetName );
			float.TryParse( output?.Parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed );
			track.Add( new DeadlockTrain.Node
			{
				Position = point.LocalPosition, Incoming = Handle( "in_tangent_local" ), Outgoing = Handle( "out_tangent_local" ),
				Roll = node.GetVector( "angles", 3, [0, 0, 0] )[2], SetSpeed = float.IsFinite( speed ) ? speed : 0,
			} );
		}
		if ( track.Count is < 2 or > 256 ) return;

		// Each wagon names its immediate predecessor. Keep the child props, light and trigger
		// parented by BuildEntities, including their original offsets and model-axis corrections.
		var cars = new List<GameObject> { locomotive };
		var carMovers = new List<MapEntity> { engine };
		var leader = engine;
		while ( cars.Count < movers.Count )
		{
			var next = movers.FirstOrDefault( x => x.Entity.GetString( "follow_other_mover_entity" ) == leader.TargetName );
			if ( next.Entity is null || cars.Contains( next.GameObject ) ) break;
			cars.Add( next.GameObject );
			carMovers.Add( next.Entity );
			leader = next.Entity;
		}
		foreach ( var car in cars )
			foreach ( var collider in car.GetComponentsInChildren<Collider>( true ) )
				collider.Static = false;

		var train = root.Components.Create<DeadlockTrain>();
		train.Cars = cars;
		train.Track = track;
		train.InitialSpeed = engine.GetFloat( "speed" );
		train.AccelerateTime = engine.GetFloat( "time_to_reach_max_speed" );
		train.BrakeTime = engine.GetFloat( "time_to_reach_zero_speed" );
		train.StartsMoving = startsMoving;
		train.MoveType = travel;
		var curves = MoverCurves( engine );
		train.StartCurve = curves.Start;
		train.StopCurve = curves.Stop;
		train.CarSounds = carMovers.Select( MoverSounds ).ToList();
		train.Headlight = locomotive.GetComponentInChildren<SpotLight>( true );

		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname == "trigger_multiple" && go.Parent == locomotive )
			{
				train.Crossing = go.GetComponent<ModelCollider>();
				train.StopDelay = entity.Connections.FirstOrDefault( c => c.Target == engine.TargetName && c.Input == "Stop" )?.Delay ?? 0;
				train.RestartDelay = entity.Connections.FirstOrDefault( c => c.Target == engine.TargetName && c.Input == "Start" )?.Delay ?? 0;
			}
			if ( entity.Classname != "logic_auto" ) continue;
			foreach ( var output in entity.Connections )
			{
				if ( output.Output != "OnMapSpawn" || output.Input != "Start" || !byName.TryGetValue( output.Target, out var fx )
					|| fx.Parent != locomotive || fx.GetComponent<DeadlockParticleEffect>() is not { } beam ) continue;
				train.Beam = beam;
				train.BeamDelay = output.Delay;
			}
		}
	}
}

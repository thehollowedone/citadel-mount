using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private readonly Dictionary<GameObject, string> _stormFades = [];

	private void BuildStorms( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_midtown" ) return;
		var start = entities.FirstOrDefault( x => x.Entity.Classname == "logic_relay" &&
			x.Entity.TargetName.EndsWith( "start_storms", StringComparison.OrdinalIgnoreCase ) ).Entity;
		if ( start is null || start.GetBool( "StartDisabled" ) ) return;

		// Only handle the storm prefab's immediate spawn -> trigger connections.
		// Missing names are common in compiled entities. Never match an empty target.
		var named = entities.Where( x => !string.IsNullOrWhiteSpace( x.Entity.TargetName ) )
			.ToLookup( x => x.Entity.TargetName, StringComparer.OrdinalIgnoreCase );
		foreach ( var trigger in start.Connections )
		{
			if ( trigger.Output != "OnSpawn" || trigger.Input != "Trigger" || trigger.Delay != 0 || trigger.TimesToFire == 0 ) continue;
			var relay = named[trigger.Target].FirstOrDefault( x => x.Entity.Classname == "logic_relay" ).Entity;
			if ( relay is null || relay.GetBool( "StartDisabled" ) ) continue;
			var commands = relay.Connections.Where( x => x.Output == "OnTrigger" && x.Delay == 0 && x.TimesToFire != 0 ).ToArray();
			var forward = commands.FirstOrDefault( x => x.Input == "StartForward" );
			if ( forward is null ) continue;
			var (train, mover) = named[forward.Target].FirstOrDefault( x => x.Entity.Classname == "func_tracktrain" );
			if ( train is null || train.GetInt( "velocitytype" ) != 1 || train.GetInt( "orientationtype" ) != 0 ||
				mover.GetComponent<DeadlockStorm>() is not null ) continue;

			var track = new List<DeadlockStorm.Node>();
			var next = train.GetString( "target" );
			// CFuncTrackTrain::UpdateTrainVelocity keeps the speed it arrived with across a node whose speed is 0,
			// and the first node keeps the train's startspeed.
			var speed = train.GetFloat( "startspeed" );
			var noSpeed = false;
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			while ( !string.IsNullOrWhiteSpace( next ) && track.Count < 32 && seen.Add( next ) )
			{
				var (node, point) = named[next].FirstOrDefault( x => x.Entity.Classname == "path_track" );
				if ( node is null ) break;
				var nodeSpeed = node.GetFloat( "speed" );
				if ( float.IsFinite( nodeSpeed ) && nodeSpeed > 0 ) speed = nodeSpeed;
				if ( !float.IsFinite( speed ) || speed <= 0 )
				{
					noSpeed = true;
					break;
				}
				track.Add( new DeadlockStorm.Node { Position = point.LocalPosition, Speed = speed } );
				next = node.GetString( "target" );
			}
			if ( track.Count < 2 || !string.IsNullOrWhiteSpace( next ) )
			{
				var reason = noSpeed ? "no node speed and no startspeed"
					: track.Count < 2 ? $"{track.Count} usable path node(s), two are needed"
					: $"the chain breaks at '{next}' after {track.Count} node(s)";
				Log.Warning( $"Deadlock storms: '{train.TargetName}' is dropped: {reason}." );
				continue;
			}

			var storm = mover.Components.Create<DeadlockStorm>();
			storm.Track = track;
			foreach ( var collider in mover.GetComponentsInChildren<Collider>( true ) )
				collider.Static = false;

			foreach ( var command in commands )
			foreach ( var (entity, target) in named[command.Target] )
			{
				if ( command.Input == "Start" && entity.Classname == "info_particle_system" && target.Parent == mover )
					storm.Glow = target.GetComponent<DeadlockParticleEffect>();
				// Zero-delay OnSpawn disables are immediately countered by OnTrigger enables.
				if ( command.Input == "Enable" && (entity.Classname == "light_barn" || (entity.Classname == "prop_dynamic" && target.Parent == mover)) )
					target.Enabled = true;
				if ( command.Input == "SetStyle" && entity.Classname == "light_barn" && command.Parameter == "storm_cloud_fade_in,on" )
					_stormFades[target] = "storm_cloud_fade_in";
			}

			foreach ( var hide in relay.Connections )
			{
				if ( hide.Output != "OnSpawn" || hide.Input != "Disable" || hide.TimesToFire == 0 ||
					!float.IsFinite( hide.Delay ) || hide.Delay <= 0 ) continue;
				var capture = named[hide.Target].FirstOrDefault( x => x.Entity.Classname == "prop_dynamic" &&
					x.GameObject.Parent != mover && x.Entity.TargetName.EndsWith( "_cubemap capture", StringComparison.OrdinalIgnoreCase ) );
				if ( capture.Entity is null ) continue;
				storm.CaptureCloud = capture.GameObject;
				storm.CaptureDelay = hide.Delay;
			}
		}
	}
}

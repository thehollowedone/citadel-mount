using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildRegions( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_hideout" or "dl_midtown") ) return;
		var regions = root.Components.Create<DeadlockRegions>();
		foreach ( var (entity, go) in entities )
		{
			var kind = entity.Classname switch
			{
				"citadel_trigger_in_map_district" => DeadlockRegions.Kind.District,
				"citadel_trigger_interior" => DeadlockRegions.Kind.Interior,
				"citadel_trigger_shop_tunnel" => DeadlockRegions.Kind.ShopTunnel,
				"trigger_item_shop" => DeadlockRegions.Kind.Shop,
				"trigger_team_base" => DeadlockRegions.Kind.Base,
				"citadel_trigger_no_portals" => DeadlockRegions.Kind.NoPortals,
				"citadel_trigger_ignore_out_of_play_area" => DeadlockRegions.Kind.IgnoreOutOfPlay,
				"citadel_trigger_hideout" => DeadlockRegions.Kind.Hideout,
				"citadel_trigger_suspend_modifier" when entity.GetString( "modifier_name" ) == "modifier_citadel_in_hideout_zone"
					=> DeadlockRegions.Kind.SuspendHideout,
				"citadel_trigger_idol_return" => DeadlockRegions.Kind.IdolReturn,
				"trigger_ping_location" => DeadlockRegions.Kind.PingLocation,
				"trigger_trooper_detector" => DeadlockRegions.Kind.TrooperDetector,
				_ => default
			};
			if ( kind == default || !string.IsNullOrEmpty( entity.GetString( "filtername" ) ) ||
				go.GetComponent<ModelCollider>( true ) is not { IsTrigger: true } brush ) continue;
			regions.Volumes.Add( new DeadlockRegions.Region
			{
				Volume = brush, Type = kind, Team = entity.GetInt( "teamnumber" ),
				Index = kind switch
				{
					DeadlockRegions.Kind.District => entity.GetInt( "district_number" ),
					DeadlockRegions.Kind.Interior => entity.GetInt( "interior_type" ),
					DeadlockRegions.Kind.PingLocation => entity.GetInt( "ping_location" ),
					_ => 0
				}
			} );
		}
	}

	private void BuildInteractions( List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		if ( mapName is "dl_hideout" or "new_player_basics" )
		{
			bool outbound = mapName == "dl_hideout";
			string local = outbound ? "mini_sandbox_teleport_landmark" : "sandbox_teleport_landmark";
			string remote = outbound ? "sandbox_teleport_landmark" : "mini_sandbox_teleport_landmark";
			string map = outbound ? "new_player_basics" : "dl_hideout";
			foreach ( var (entity, brush) in entities )
			{
				if ( entity.Classname != "citadel_trigger_hideout_teleport" ) continue;
				var volume = brush.GetComponent<ModelCollider>( true );
				var prop = entity.GetString( "Prop", "" );
				byName.TryGetValue( prop, out var box );
				byName.TryGetValue( "[PR#]" + local, out var marker );
				var refused =
					entity.GetBool( "StartDisabled" ) ? "it starts disabled" :
					!string.IsNullOrEmpty( entity.GetString( "filtername" ) ) ? "it is filtered" :
					entity.GetString( "Map" ) != map ? $"its Map is '{entity.GetString( "Map" )}', not '{map}'" :
					entity.GetString( "Landmark" ) != remote ? $"its Landmark is '{entity.GetString( "Landmark" )}', not '{remote}'" :
					volume is not { IsTrigger: true } ? "its brush is not a trigger" :
					box is null ? $"there is no '{prop}' booth" :
					box.GetComponent<DeadlockEntity>()?.Classname != "prop_dynamic" ? $"'{prop}' is not a prop_dynamic" :
					marker is null ? $"there is no '[PR#]{local}' arrival landmark" :
					marker.GetComponent<DeadlockEntity>()?.Classname != "info_landmark" ? $"'{marker.Name}' is not an info_landmark" :
					null;
				if ( refused is not null )
				{
					Log.Warning( $"{mapName}: the sandbox booth isn't wired because {refused}." );
					continue;
				}
				var portal = box.Components.Create<DeadlockTrainingPortal>();
				portal.Volume = volume;
				portal.Arrival = marker;
				portal.Map = map;
				portal.ChargeParticle = PadParticle( DeadlockTeleport.ChargeParticle );
				portal.Audio = Pad( box );
			}
		}
		if ( mapName is not ("dl_hideout" or "dl_midtown" or "new_player_basics") ) return;
		if ( mapName == "dl_midtown" ) BuildCourt( entities, byName );
		BuildSmallRoutes( entities, byName );
		foreach ( var (entity, brush) in entities )
		{
			if ( entity.Classname == "logic_relay" && entity.TargetName.EndsWith( "_doorman_hotel_start_relay", System.StringComparison.Ordinal ) &&
				!entity.GetBool( "StartDisabled" ) )
			{
				var cues = entity.Connections.Where( x => x.Output == "OnTrigger" && x.Input == "SetAnimationNotLooping" &&
					x.TimesToFire == -1 ).OrderBy( x => x.Delay ).ToArray();
				if ( cues.Length != 2 || cues[0].Delay != 0 || !(cues[1].Delay is > 0 and <= 30) ||
					cues[0].Target != cues[1].Target || string.IsNullOrEmpty( cues[0].Target ) ||
					!byName.TryGetValue( cues[0].Target, out var door ) ||
					door.GetComponent<SkinnedModelRenderer>() is not { } skin ||
					!skin.Model.TryGetData<DeadlockLegacySequences>( out var sequences ) ||
					!cues.All( cue => sequences.Clips.Any( clip => clip.Name == cue.Parameter ) ) ) continue;
				var relay = door.Components.Create<DeadlockHotelDoor>();
				relay.Skin = skin;
				relay.Closed = cues[0].Parameter;
				relay.Open = cues[1].Parameter;
				relay.Delay = cues[1].Delay;
				var prefix = entity.TargetName[..^"hotel_start_relay".Length];
				if ( byName.TryGetValue( prefix + "victim_start", out var start ) &&
					start.GetComponent<DeadlockEntity>()?.Classname == "info_target_server_only" &&
					byName.TryGetValue( prefix + "victim_exit", out var success ) )
				{
					// The failure brushes have no names. Only associate them with a unique hotel.
					if ( entities.Count( x => x.Entity.Classname == "info_target_server_only" &&
						x.Entity.TargetName.EndsWith( "_doorman_victim_start", System.StringComparison.Ordinal ) ) != 1 ) continue;
					relay.StartMarker = start;
					foreach ( var (exit, obj) in entities )
					{
						if ( exit.Classname != "citadel_trigger_hotel_exit" || exit.GetBool( "StartDisabled" ) ||
							(exit.GetInt( "spawnflags" ) & 1) == 0 || !string.IsNullOrEmpty( exit.GetString( "filtername" ) ) ||
							obj.GetComponent<ModelCollider>() is not { IsTrigger: true } shape ) continue;
						if ( exit.GetBool( "is_success" ) )
						{
							if ( obj == success ) relay.Success = shape;
						}
						else relay.Failures.Add( shape );
					}
				}
				continue;
			}
			if ( entity.Classname is not ("trigger_item_shop" or "trigger_catapult" or "citadel_trigger_teleport" or "trigger_multiple") ) continue;
			if ( brush.GetComponent<ModelCollider>() is not { IsTrigger: true } volume ) continue;
			if ( entity.Classname == "trigger_multiple" )
			{
				var wire = entity.Connections.FirstOrDefault( x => x.Output == "OnStartTouch" && x.Input == "Speak" &&
					x.Delay == 0 && x.TimesToFire == -1 && string.IsNullOrEmpty( x.Parameter ) );
				if ( mapName != "dl_midtown" || wire is null || entity.GetBool( "StartDisabled" ) ||
					!string.IsNullOrEmpty( entity.GetString( "filtername" ) ) || (entity.GetInt( "spawnflags" ) & 1) == 0 ||
					!wire.Target.EndsWith( "_newstand_talker", System.StringComparison.Ordinal ) ||
					!byName.TryGetValue( wire.Target, out var talker ) || talker.GetComponent<DeadlockEntity>()?.Classname != "citadel_point_talker" ) continue;
				var lines = Host.MapSoundEvents.Where( x => x.Key.StartsWith( DeadlockMount.Headline, System.StringComparison.OrdinalIgnoreCase ) &&
					x.Value.GetString( "context_name" ) == "npc_newscaster" )
					.Select( x => FindParticleSound( Host, x.Key ) ).Where( x => x is not null ).ToArray();
				if ( lines.Length == 0 ) continue;
				var news = brush.Components.Create<DeadlockMapTrigger>();
				news.Volume = volume;
				news.Talker = talker;
				news.Headlines = lines;
				news.Wait = entity.GetFloat( "wait", 1 );
				continue;
			}
			if ( entity.Classname == "trigger_item_shop" )
			{
				var shop = brush.Components.Create<DeadlockMapTrigger>();
				shop.Volume = volume;
				shop.IsShop = true;
				// Bind only paired, named effects. Some compiled maps omit the target.
				var start = entity.Connections.FirstOrDefault( x => x.Output == "OnStartTouch" && x.Input == "Start" &&
					x.Delay == 0 && x.TimesToFire == -1 && string.IsNullOrEmpty( x.Parameter ) );
				if ( start?.Target is { Length: > 0 } target && entity.Connections.Any( x =>
					x.Output == "OnEndTouch" && x.Input == "StopPlayEndCap" && x.Target == target &&
					x.Delay == 0 && x.TimesToFire == -1 && string.IsNullOrEmpty( x.Parameter ) ) )
				{
					shop.ShopEffectTarget = target;
					if ( byName.TryGetValue( target, out var effect ) )
						shop.ShopEffect = effect.GetComponent<DeadlockParticleEffect>();
				}
				continue;
			}

			var pad = entity.Classname == "trigger_catapult";
			var name = entity.GetString( pad ? "target" : "ExitPoint" );
			float speed = pad ? entity.GetFloat( "launch_speed" ) : 0;
			float delay = pad ? 0 : entity.GetFloat( "Delay", -1 );
			byName.TryGetValue( name, out var destination );
			var refused =
				string.IsNullOrEmpty( name ) ? "it names no exit point" :
				destination is null ? $"it names '{name}', which isn't in the map" :
				destination.GetComponent<DeadlockEntity>()?.Classname != "info_target_server_only" ? $"'{name}' isn't an info_target_server_only" :
				!float.IsFinite( speed ) || (pad && speed <= 0) ? "its launch_speed is unusable" :
				!float.IsFinite( delay ) || delay < 0 ? "it has no Delay" :
				null;
			if ( refused is not null )
			{
				// Catapults that can't be wired are one of many; a teleporter pad that can't is worth naming.
				if ( entity.Classname == "citadel_trigger_teleport" )
					Log.Warning( $"{mapName}: {entity.Classname} '{entity.TargetName}' doesn't teleport because {refused}." );
				continue;
			}

			var movement = brush.Components.Create<DeadlockMapTrigger>();
			movement.Volume = volume;
			movement.Destination = destination;
			movement.LaunchSpeed = speed;
			movement.Delay = delay;
			if ( !pad && mapName is "dl_midtown" or "new_player_basics" )
			{
				movement.ChargeParticle = PadParticle( DeadlockTeleport.ChargeParticle );
				movement.ArrivalParticle = PadParticle( DeadlockTeleport.ArrivalParticle );
				movement.TeleportAudio = Pad( brush );
			}
		}
	}

	/// <summary>One of the pad's particles, or null when the install does not ship it.</summary>
	private string PadParticle( string path ) => !string.IsNullOrEmpty( path ) && Host.FileExists( path + "_c" ) ? path : null;

	/// <summary>The pad's three sound events, on the object that stands over them. All three share one authored offset.</summary>
	private DeadlockTeleportAudio Pad( GameObject owner )
	{
		var audio = owner.Components.Create<DeadlockTeleportAudio>();
		audio.Enter = FindParticleSound( Host, "Teleport.Enter" );
		audio.Buildup = FindParticleSound( Host, "Teleport.Buildup" );
		audio.Appear = FindParticleSound( Host, "Teleport.Appear" );
		if ( Host.MapSoundEvents.TryGetValue( "Teleport.Enter", out var cue ) &&
			cue.GetFloatArray( "position_offset" ) is [var x, var y, var z] )
			audio.Offset = new Vector3( x, y, z );
		return audio;
	}
}

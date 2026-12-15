using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BedMix = Deadlock.DeadlockBedMix;
using BedStem = Deadlock.DeadlockBedStem;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private const string SoundscapePath = "scripts/soundscapes_citadel.txt";
	private static readonly Regex SoundscapeToken = new( """//[^\r\n]*|"([^"\r\n]*)"|[{}]|[^\s{}"]+""", RegexOptions.CultureInvariant );

	internal static Dictionary<string, KVObject> ReadSoundEvents( DeadlockMount host )
	{
		var events = new Dictionary<string, KVObject>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in host.MapSoundEventFiles() )
		{
			try
			{
				var data = new ResourceFile( host.ReadFile( path, 8 * 1024 * 1024 ) ).ReadKeyValues( "DATA" );
				if ( data is null )
					continue;
				foreach ( var name in data.Keys )
				{
					if ( path == "soundevents/player.vsndevts_c" && name != "Player.Bonk" ) continue;
					if ( path == "soundevents/hero/_shared.vsndevts_c" && name != "Footstep.HideoutSnow.Sweetener" ) continue;
					if ( path == "soundevents/powerups.vsndevts_c" && name is not
						("Powerup.Pickup.Generic" or "Powerup.Pickup.Punch" or "Powerup.BridgeBuff.Spawn" or
						 "Powerup.Gun_Lp" or "Powerup.Survival_Lp" or "Powerup.Casting_Lp" or "Powerup.Movement_Lp") ) continue;
					if ( path.Equals( DeadlockMount.VoiceEvents, StringComparison.OrdinalIgnoreCase ) && !DeadlockMount.IsShopVoice( name )
						&& !name.StartsWith( DeadlockMount.Headline, StringComparison.OrdinalIgnoreCase ) )
						continue;
					if ( data.GetObject( name ) is { } definition )
						events.TryAdd( name, definition );
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"Deadlock audio: couldn't read sound events '{path}': {e.Message}" );
			}
		}

		return events;
	}

	private Dictionary<string, global::Deadlock.DeadlockMapAudioSource> ShopCues()
	{
		var cues = new Dictionary<string, global::Deadlock.DeadlockMapAudioSource>();
		foreach ( var suffix in new[] { "Enter", "Exit", "Item.Destroy", "Mod.Activate",
			"Mod.Activate.Weapon", "Mod.Activate.Vitality", "Mod.Activate.Spirit",
			"Mod.Hover.Weapon", "Mod.Hover.Vitality", "Mod.Hover.Spirit",
			"Mod.Weapon.Click", "Mod.Vitality.Click", "Mod.Magic.Click" } )
		{
			var name = "UI.Shop." + suffix;
			if ( FindParticleSound( Host, name ) is not { } source ) continue;
			source.Spatial = false;
			cues[suffix] = source;
			if ( !Host.MapSoundEvents.TryGetValue( name, out var data ) ||
				data["track_2.track_vsnd_files"] is not object[] layer ) continue;
			var tracks = layer.OfType<string>().Where( p => DeadlockMount.IsMapSound( p + "_c" ) && Host.FileExists( p + "_c" ) )
				.Select( p => $"mount://{Host.Ident}/{p}" ).ToArray();
			if ( tracks.Length > 0 )
				cues[suffix + ".Layer"] = new()
				{
					Tracks = tracks, Spatial = false,
					Volume = source.Volume * MathF.Pow( 10, Math.Clamp( data.GetFloat( "track_2.vsnd_track_vol_offset_db", 0 ), -100, 12 ) / 20 )
				};
		}
		return cues;
	}

	internal static global::Deadlock.DeadlockMapAudioSource FindParticleSound( DeadlockMount host, string name )
	{
		var definition = FindAudioDefinition( host, name );
		if ( definition.Paths.Length == 0 )
			return null;
		return new()
		{
			Tracks = definition.Paths,
			Volume = definition.Volume,
			PitchMin = definition.PitchMin,
			PitchMax = definition.PitchMax,
			MinDistance = definition.MinDistance,
			FalloffEnd = definition.Radius,
			FalloffDb = definition.FalloffDb,
			Radius = definition.Radius > 0 ? definition.Radius : 1500,
			FadeIn = definition.FadeIn,
			FadeOut = definition.FadeOut,
			OcclusionEnabled = definition.OcclusionEnabled,
			ExclusiveEffect = definition.ExclusiveEffect,
			InclusiveEffect = definition.InclusiveEffect,
			Spatial = !definition.ListenerRelative,
		};
	}

	private global::Deadlock.DeadlockMapAudioSource[] ShopVoices( string prefix ) =>
		Host.MapSoundEvents.Where( pair => pair.Key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
			&& pair.Value.GetString( "context_name" ) == "npc_shopkeeper" )
			.Select( pair => FindParticleSound( Host, pair.Key ) ).Where( x => x is not null ).ToArray();

	private Dictionary<string, global::Deadlock.DeadlockMapAudioSource[]> PurchaseVoices()
	{
		var lines = new Dictionary<string, global::Deadlock.DeadlockMapAudioSource[]>();
		foreach ( var (category, bank) in DeadlockMount.ShopPurchases )
		{
			var choices = ShopVoices( DeadlockMount.PurchasePrefix( bank, _holidayCrates ) );
			if ( _holidayCrates && choices.Length == 0 )
				choices = ShopVoices( DeadlockMount.PurchasePrefix( bank, false ) );
			if ( choices.Length > 0 ) lines[category] = choices;
		}
		return lines;
	}

	private void BuildAudio( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( !entities.Any( item => item.Entity.Classname is "env_soundscape" or "citadel_snd_obb" or "snd_event_point" or "trigger_item_shop"
			or "citadel_snd_stack_field_obb" or "citadel_snd_base_music_obb" or "citadel_snd_dsp_obb" ) )
			return;

		var soundscapes = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		try
		{
			if ( Host.FileExists( SoundscapePath ) )
				ReadSoundscapes( Encoding.UTF8.GetString( Host.ReadFile( SoundscapePath, 1024 * 1024 ) ), soundscapes );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException )
		{
			Log.Warning( $"Deadlock audio: couldn't read soundscapes: {e.Message}" );
		}

		var resolved = new Dictionary<string, AudioDefinition>( StringComparer.OrdinalIgnoreCase );
		Dictionary<string, global::Deadlock.DeadlockMapAudioSource> shopCues = null;
		Dictionary<string, global::Deadlock.DeadlockMapAudioSource[]> purchaseLines = null;
		global::Deadlock.DeadlockMapAudioSource[] calls = null, departures = null;
		var sources = new List<global::Deadlock.DeadlockMapAudioSource>();
		var fields = new List<global::Deadlock.DeadlockAudioField>();
		var trainSounds = BuildTrainAudio( entities );
		BuildTowerBell( entities );
		foreach ( var (entity, gameObject) in entities )
		{
			if ( entity.GetBool( "StartDisabled" ) || trainSounds.Contains( gameObject ) )
				continue;

			if ( entity.Classname is "citadel_snd_stack_field_obb" or "citadel_snd_base_music_obb" or "citadel_snd_dsp_obb" )
			{
				var dsp = entity.Classname == "citadel_snd_dsp_obb";
				var variable = entity.GetString( dsp ? "effect_name" : "operator_variable_name", "" );
				var stack = entity.GetString( "stack_name", "" );
				var min = ReadAudioVector( entity, "box_mins" );
				var max = ReadAudioVector( entity, "box_maxs" );
				var distance = entity.GetFloat( "max_distance" );
				if ( string.IsNullOrEmpty( variable ) || (!dsp && (entity.GetString( "operator_name" ) != "opvars" ||
					string.IsNullOrEmpty( stack ))) || !float.IsFinite( distance ) || distance < 0 ||
					!float.IsFinite( (max - min).LengthSquared ) || min.x >= max.x || min.y >= max.y || min.z >= max.z ) continue;
				fields.Add( new()
				{
					Anchor = gameObject, Min = min, Max = max, MaxDistance = distance, Stack = stack,
					Name = variable, IsDsp = dsp, Team = entity.GetInt( "teamnumber" ), MusicState = entity.GetInt( "music_state" )
				} );
				continue;
			}
			if ( entity.Classname == "trigger_item_shop" )
			{
				var shopEvent = entity.GetString( "SoundName", "" );
				var hideout = mapName == "dl_hideout";
				var sound = shopEvent is "Music.Shop" or "Music.Shop.Secret" ? FindParticleSound( Host, shopEvent ) : null;
				if ( (hideout || sound is not null) &&
					gameObject.GetComponent<global::Deadlock.DeadlockMapTrigger>( true ) is { } trigger )
				{
					if ( sound is not null ) sound.Anchor = gameObject;
					trigger.ShopAudio = gameObject.Components.Create<global::Deadlock.DeadlockShopAudio>();
					trigger.ShopAudio.Source = sound;
					trigger.ShopAudio.Cues = shopCues ??= ShopCues();
					if ( hideout && sound == null )
						trigger.ShopAudio.MenuMusic = FindParticleSound( Host, "Music.Shop" );
					trigger.ShopAudio.AudioOffset = ReadAudioVector( entity, "AudioOffset" );
					if ( hideout || mapName == "dl_midtown" )
					{
						// Music.Shop.Secret changes the score. The broker has a different
						// dialogue context and never speaks for a trigger_item_shop.
						trigger.ShopAudio.Calls = calls ??= ShopVoices( DeadlockMount.ShopCall );
						trigger.ShopAudio.Departures = departures ??= ShopVoices( DeadlockMount.ShopClose );
						trigger.ShopAudio.Purchases = purchaseLines ??= PurchaseVoices();
					}
				}
				continue;
			}

			var zone = entity.Classname == "env_soundscape";
			var box = entity.Classname == "citadel_snd_obb";
			if ( !zone && ((!box && entity.Classname != "snd_event_point") || !entity.GetBool( "startOnSpawn" )) )
				continue;

			var names = zone ? soundscapes.GetValueOrDefault( entity.GetString( "soundscape", "" ), [] )
				: [entity.GetString( "soundName", "" )];
			foreach ( var name in names )
			{
				if ( !resolved.TryGetValue( name, out var definition ) )
				{
					definition = FindAudioDefinition( Host, name );
					resolved[name] = definition;
				}
				// A zone authored with the null sample still takes over, so nearby beds fade out.
				if ( definition.Paths.Length == 0 && definition.RandomLayers.Length == 0 && !(zone && definition.Silent) )
					continue;

				var radius = zone ? entity.GetFloat( "radius" ) : definition.Radius;
				var cull = entity.GetFloat( "clientCullRadius", -1 );
				if ( !zone && cull > 0 )
					radius = radius > 0 ? MathF.Min( radius, cull ) : cull;
				sources.Add( new()
				{
					Anchor = gameObject,
					Tracks = definition.Paths,
					Mix = box ? definition.Mix : null,
					RandomLayers = definition.RandomLayers,
					Volume = definition.Volume * (mapName == "dl_hideout" ? MathF.Pow( 10, definition.HideoutOffsetDb / 20 ) : 1),
					PitchMin = definition.PitchMin,
					PitchMax = definition.PitchMax,
					MinDistance = definition.MinDistance,
					FalloffEnd = definition.Radius,
					FalloffDb = definition.FalloffDb,
					Radius = zone ? radius : radius > 0 ? radius : 1500,
					FadeIn = definition.FadeIn,
					FadeOut = definition.FadeOut,
					StartMin = definition.StartMin,
					StartMax = definition.StartMax,
					OcclusionEnabled = definition.OcclusionEnabled,
					ExclusiveEffect = definition.ExclusiveEffect,
					InclusiveEffect = definition.InclusiveEffect,
					AmbientZone = zone,
					ZoneEvent = zone && names.Length == 1 && definition.Paths.Length == 1 && definition.RandomLayers.Length == 0 ? name : null,
					Box = box,
					Spatial = !zone && !definition.ListenerRelative && !entity.GetBool( "toLocalPlayer" ),
					Min = ReadAudioVector( entity, "box_mins" ),
					Max = ReadAudioVector( entity, "box_maxs" ),
				} );
			}
		}

		if ( sources.Count > 0 || fields.Count > 0 )
		{
			var audio = new GameObject( true, "Map ambience" ).Components.Create<global::Deadlock.DeadlockMapAudio>();
			audio.Sources = sources;
			audio.Fields = fields;
		}
		var audible = sources.Count( x => x.Tracks.Length > 0 || x.RandomLayers.Length > 0 );
		Log.Info( $"{mapName}: registered {audible} audible map sound sources ({sources.Count( x => x.Box )} volumes, {sources.Count( x => x.AmbientZone )} soundscape zones including silent zones)." );
	}

	private readonly record struct AudioDefinition( string[] Paths, global::Deadlock.DeadlockRandomAudioLayer[] RandomLayers,
		float Volume, float PitchMin, float PitchMax, float MinDistance, float Radius, float FadeIn, float FadeOut, bool ListenerRelative, bool Silent,
		Vector2[] FalloffDb, BedMix Mix = null, float HideoutOffsetDb = 0,
		float StartMin = 0, float StartMax = 0, bool OcclusionEnabled = true,
		bool ExclusiveEffect = true, bool InclusiveEffect = true );

	private static Vector2[] ReadFalloff( object[] rows, float maxDistance = 1 )
	{
		if ( rows is not { Length: >= 2 and <= 256 } )
			return [];

		var points = new Vector2[rows.Length];
		for ( var i = 0; i < rows.Length; i++ )
		{
			if ( rows[i] is not object[] { Length: >= 2 } row ||
				row[0] is not (IConvertible and not string and not bool) ||
				row[1] is not (IConvertible and not string and not bool) )
				return [];
			var distance = KVValue.ToFloat( row[0] );
			var db = KVValue.ToFloat( row[1] );
			if ( !float.IsFinite( distance ) || distance < 0 || distance > maxDistance || (i > 0 && distance <= points[i - 1].x) ||
				!float.IsFinite( db ) || db is < -144 or > 12 )
				return [];
			points[i] = new Vector2( distance, db );
		}
		return points;
	}

	private static AudioDefinition FindAudioDefinition( DeadlockMount host, string name )
	{
		var events = host.MapSoundEvents;
		var levels = new List<KVObject>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var pending = new Queue<string>();
		pending.Enqueue( name );
		while ( pending.TryDequeue( out var parent ) && seen.Count < 32 )
		{
			if ( string.IsNullOrEmpty( parent ) || !seen.Add( parent ) || !events.TryGetValue( parent, out var values ) )
				continue;
			levels.Add( values );
			if ( values.GetString( "base" ) is { } inherited )
				pending.Enqueue( inherited );
			// Some bases import only the distance substack. Ignore unrelated mixer imports.
			foreach ( var import in values.GetObjects( "base" ).Take( 32 ) )
				if ( import.GetString( "field_name", "" ) is "" or "citadel_distance_falloff" )
					pending.Enqueue( import.GetString( "event_name" ) );
		}

		string[] ReadPaths( string key ) => levels.Select( x => x[key] ).FirstOrDefault( x => x is not null ) switch
		{
			string path => [path],
			object[] paths => paths.OfType<string>().ToArray(),
			_ => [],
		};

		var silent = false;
		string[] Tracks( string key )
		{
			var normalized = ReadPaths( key ).Select( CompiledWorld.NormalizePath ).ToArray();
			silent |= normalized.Any( x => x.Equals( "sounds/common/null.vsnd", StringComparison.OrdinalIgnoreCase ) );
			return normalized
				.Where( x => DeadlockMount.IsMapSound( x + "_c" ) && host.FileExists( x + "_c" ) )
				.Select( x => $"mount://{host.Ident}/{x}" ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
		}
		string[] trackPaths = [];
		string selected = null;
		foreach ( var key in new[] { "vsnd_files_main_exterior", "vsnd_files", "vsnd_files_close", "vsnd_files_mid", "vsnd_files_far" } )
		{
			trackPaths = Tracks( key );
			if ( trackPaths.Length > 0 )
			{
				selected = key;
				break;
			}
		}

		float Number( string key, float fallback ) => levels.FirstOrDefault( x => x[key] is not null )?.GetFloat( key, fallback ) ?? fallback;
		bool Flag( string key ) => levels.FirstOrDefault( x => x[key] is not null )?.GetBool( key ) == true;
		var volume = MathF.Pow( 10, Math.Clamp( Number( "volume", 0 ), -100, 12 ) / 20 );
		if ( volume < 0.0001f )
			return new( [], [], 0, 1, 1, 0, 0, 0, 0, false, silent, [] );

		// The random pitch offsets in a Source 2 sound event are added to its baseline multiplier.
		var pitch = Number( "pitch", 1 );
		var pitchMin = pitch + Number( "pitch_rand_min", 0 );
		var pitchMax = pitch + Number( "pitch_rand_max", 0 );
		if ( !float.IsFinite( pitchMin ) || !float.IsFinite( pitchMax ) || pitchMin <= 0 || pitchMax < pitchMin )
			pitchMin = pitchMax = 1;

		var randomLayers = new List<global::Deadlock.DeadlockRandomAudioLayer>();
		// The OBB stack has four independent slots, each carrying an authored voice container.
		for ( var index = 1; index <= 4; index++ )
		{
			var slot = $"random_{index:D2}";
			var paths = ReadPaths( $"vsnd_files_{slot}" );
			if ( paths.Length == 1 && ReadRandomLayer( host, paths[0], slot, Number( $"{slot}_vol_offset_db", 0 ) ) is { } layer )
				randomLayers.Add( layer );
		}

		Vector2[] Curve( string key, float max = 1 ) =>
			ReadFalloff( levels.Select( x => x.GetArray( key ) ).FirstOrDefault( x => x is not null ), max );
		BedMix mix = null;
		if ( selected == "vsnd_files_close" )
		{
			// citadel_emitter_lod drives concurrent loops with absolute distance in map units.
			// Its default range curves (elevator and curtain) are constant +1 dB.
			var layers = new List<BedStem>();
			foreach ( var slot in new[] { "mid", "far" } )
			{
				var paths = Tracks( $"vsnd_files_{slot}" );
				if ( paths.Length == 0 ) continue;
				var curve = Curve( slot == "mid" ? "layer_med_range_vol_ls" : "layer_far_range_vol_ls", 1e6f );
				layers.Add( new()
				{
					Tracks = paths,
					CurveDb = curve,
					OffsetDb = Number( $"layer_{slot}_vol_offset_db", 0 ) + (curve.Length == 0 ? 1 : 0),
				} );
			}
			if ( layers.Count > 0 )
			{
				var curve = Curve( "layer_close_range_vol_ls", 1e6f );
				mix = new()
				{
					MainCurveDb = curve,
					MainOffsetDb = Number( "layer_close_vol_offset_db", 0 ) + (curve.Length == 0 ? 1 : 0),
					Speed = Number( "layer_distance_filter_speed", 100 ),
					Layers = [.. layers],
				};
			}
		}
		else if ( selected == "vsnd_files_main_exterior" )
		{
			var exterior = Curve( "exterior_high_alt_vol_offset_curve_db" );
			var roof = Curve( "rooftop_layer_high_alt_vol_offset_curve_db" );
			var paths = Tracks( "vsnd_files_rooftop_layer" );
			var hasRoof = roof.Length > 0 && paths.Length > 0;
			if ( exterior.Length > 0 || hasRoof )
			{
				mix = new()
				{
					ByHeight = true,
					MinHeight = Number( "rooftop_min_height", 950 ),
					MaxHeight = Number( "rooftop_max_height", 1030 ),
					Speed = Number( "height_filter_speed", 0.575f ),
					MainCurveDb = exterior,
					Layers = hasRoof ? [new() { Tracks = paths, CurveDb = roof, OffsetDb = Number( "rooftop_layer_vol_offset_db", 0 ) }] : [],
				};
			}
		}

		// A negative event delay starts partway into a loop. Hideout puts the
		// negative endpoint in delay_rand_max, whereas Midtown uses delay_rand_min.
		var delay = Number( "delay", 0 );
		var first = delay + Number( "delay_rand_min", 0 );
		var last = delay + Number( "delay_rand_max", 0 );
		var offset = float.IsFinite( first ) && float.IsFinite( last ) && first <= 0 && last <= 0;
		return new( trackPaths, [.. randomLayers], volume, pitchMin, pitchMax, Number( "volume_falloff_min", 0 ), Number( "volume_falloff_max", 0 ),
			Number( "volume_fade_in", name.StartsWith( "UI.", StringComparison.OrdinalIgnoreCase ) ? 0 : 0.2f ),
			Number( "volume_fade_out", 0.5f ), Flag( "position_force_from_player" ), silent,
			Curve( "volume_falloff_curve_db" ), mix, Number( "volume_hideout_offset_db", 0 ),
			offset ? -MathF.Max( first, last ) : 0, offset ? -MathF.Min( first, last ) : 0, Number( "occlusion_scale", 1 ) != 0,
			Number( "point_effect_exclusive_processing_enabled", 1 ) != 0, Number( "point_effect_inclusive_processing_enabled", 1 ) != 0 );
	}

	private static global::Deadlock.DeadlockRandomAudioLayer ReadRandomLayer( DeadlockMount host, string path, string slot, float level )
	{
		var compiled = CompiledWorld.NormalizePath( path ) + "_c";
		if ( !DeadlockMount.IsMapSound( compiled ) || !host.FileExists( compiled ) )
			return null;

		try
		{
			var control = new ResourceFile( host.ReadFile( compiled, 256 * 1024 ) ).ReadKeyValues( "CTRL" );
			if ( control?.GetString( "_class" ) != "CVoiceContainerLoopTriggerWithRandomPanner" )
				return null;

			var selector = control.GetObject( "m_sound" )?.GetObject( "m_pSound" );
			if ( selector?.GetString( "_class" ) != "CVoiceContainerSelector" || selector.GetString( "m_mode" ) != "RandomNoRepeats"
				|| selector.GetArray( "m_fProbabilityWeights" ) is { Length: > 0 }
				|| selector.GetObject( "m_soundsToPlay" ) is not { } sounds || !sounds.GetBool( "m_bUseReference" ) )
				return null;

			var paths = sounds.GetStringArray( "m_sounds" ).Select( CompiledWorld.NormalizePath )
				.Where( x => DeadlockMount.IsMapSound( x + "_c" ) && host.FileExists( x + "_c" ) )
				.Select( x => $"mount://{host.Ident}/{x}" ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
			var min = control.GetFloat( "m_flRetriggerTimeMin" );
			var max = control.GetFloat( "m_flRetriggerTimeMax" );
			if ( paths.Length == 0 || !float.IsFinite( min ) || !float.IsFinite( max ) || min <= 0 || max < min )
				return null;

			var gainMin = 0f;
			var gainMax = 0f;
			// Keep the authored control routing. A container can name a different output from the slot it plays in.
			if ( control.GetObject( "m_randomPannerControls" ) is { } panner &&
				string.Equals( panner.GetString( "m_volumeControlInputName" ), $"{slot}_volume", StringComparison.OrdinalIgnoreCase ) )
			{
				var low = panner.GetFloat( "m_flMinVolume" );
				var high = panner.GetFloat( "m_flMaxVolume" );
				if ( float.IsFinite( low ) && float.IsFinite( high ) && high >= low )
				{
					gainMin = low;
					gainMax = high;
				}
			}

			return new()
			{
				Tracks = paths,
				IntervalMin = min,
				IntervalMax = max,
				Volume = MathF.Pow( 10, Math.Clamp( level, -100, 12 ) / 20 ),
				GainMinDb = gainMin,
				GainMaxDb = gainMax,
				Fade = control.GetBool( "m_bCrossFade" ) ? Math.Clamp( control.GetFloat( "m_flFadeTime" ), 0, min ) : 0,
			};
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Deadlock audio: couldn't read random layer '{path}': {e.Message}" );
			return null;
		}
	}

	private static Vector3 ReadAudioVector( MapEntity entity, string key )
	{
		var vector = entity.GetVector( key, 3, [0, 0, 0] );
		return new( vector[0], vector[1], vector[2] );
	}

	private static void ReadSoundscapes( string text, Dictionary<string, string[]> result )
	{
		var tokens = SoundscapeToken.Matches( text ).Where( x => !x.Value.StartsWith( "//", StringComparison.Ordinal ) )
			.Select( x => x.Groups[1].Success ? x.Groups[1].Value : x.Value ).ToArray();
		var position = 0;

		string Next()
		{
			if ( position >= tokens.Length )
				throw new InvalidDataException( "Soundscape definition is truncated." );
			return tokens[position++];
		}

		List<string> ReadBlock( int depth, bool isEvent )
		{
			if ( depth >= 12 )
				throw new InvalidDataException( "Soundscape nesting exceeds the supported depth." );
			var sounds = new List<string>();
			for ( var key = Next(); key != "}"; key = Next() )
			{
				var value = Next();
				if ( value == "{" )
					sounds.AddRange( ReadBlock( depth + 1, key.Equals( "playevent", StringComparison.OrdinalIgnoreCase ) ) );
				else if ( isEvent && key.Equals( "event", StringComparison.OrdinalIgnoreCase ) )
					sounds.Add( value );
				else if ( value == "}" )
					throw new InvalidDataException( "Soundscape parameter is missing a value." );
			}
			return sounds;
		}

		while ( position < tokens.Length )
		{
			var name = Next();
			if ( Next() != "{" )
				throw new InvalidDataException( "Soundscape definition must begin with a block." );
			result[name] = ReadBlock( 0, false ).ToArray();
		}
	}
}

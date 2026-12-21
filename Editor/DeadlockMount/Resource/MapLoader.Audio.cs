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
	private const string NullSound = "sounds/common/null.vsnd";
	private static readonly Regex SoundscapeToken = new( """//[^\r\n]*|"([^"\r\n]*)"|[{}]|[^\s{}"]+""", RegexOptions.CultureInvariant );
	// Hero VO and ability cues author their distance once per listener perspective. The mount has one listener and
	// no team relation to an emitter, so it takes the set the game gives a sound owned by neither side.
	private static readonly string[] FalloffPerspectives = ["neutral", "player", "team", "opponent", "other"];

	internal static Dictionary<string, KVObject> ReadSoundEvents( DeadlockMount host )
	{
		var events = new Dictionary<string, KVObject>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in host.MapSoundEventFiles() )
		{
			try
			{
				var bytes = host.ReadFile( path, 8 * 1024 * 1024 );

				var data = new ResourceFile( bytes ).ReadKeyValues( "DATA" );
				if ( data is null )
				{
					Log.Warning( $"Deadlock audio: '{path}' has no DATA block; it carries no events." );
					continue;
				}
				foreach ( var name in data.Keys )
				{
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

	/// <summary>
	/// A decibel offset as a gain. The mount plays a sample list's own track at the level the event authors for it
	/// (track_1.vsnd_track_vol_offset_db, -6 on Abrams' footstep), and a second track in a cue of its own at what it
	/// sits under or over the first.
	/// </summary>
	private static float DbGain( float db ) => MathF.Pow( 10, Math.Clamp( db, -100, 12 ) / 20 );

	/// <summary>
	/// The level of an event, or of the base it builds on, that states <paramref name="key"/>: Abrams' footstep
	/// carries its own track levels and takes its samples from Base.Footsteps.
	/// </summary>
	private static KVObject EventLevel( DeadlockMount host, string name, string key )
	{
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var current = name; !string.IsNullOrEmpty( current ) && seen.Add( current ) && seen.Count <= 32; )
		{
			if ( !host.MapSoundEvents.TryGetValue( current, out var node ) ) break;
			if ( node[key] is not null ) return node;
			current = node.GetString( "base" );
		}
		return null;
	}

	/// <summary>
	/// One of an event's own track levels, through the base chain: an event may state its samples and the base it
	/// builds on the level they play at, as Abrams' footstep does for the generic foley base.
	/// </summary>
	private static float TrackDb( DeadlockMount host, string name, int track )
	{
		var key = $"track_{track}.vsnd_track_vol_offset_db";
		return EventLevel( host, name, key ) is { } level ? level.GetFloat( key, 0 ) : 0f;
	}

	/// <summary>
	/// The event's second track as the mount plays it: the sample list under track_2, if it is shipped, so the
	/// voice can sound at the level track_2's own offset states relative to track_1's.
	/// </summary>
	private static string[] SecondTrack( DeadlockMount host, string name )
	{
		const string key = "track_2.track_vsnd_files";
		var paths = EventLevel( host, name, key )?[key] switch
		{
			string one => new[] { one },
			object[] many => many.OfType<string>().ToArray(),
			_ => Array.Empty<string>(),
		};
		return paths.Select( CompiledWorld.NormalizePath )
			.Where( x => DeadlockMount.IsMapSound( x + "_c" ) && host.FileExists( x + "_c" ) )
			.Select( x => $"mount://{host.Ident}/{x}" ).ToArray();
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
			// Track 2 rides below as its own cue, so the bed takes the first track alone.
			if ( FindParticleSound( Host, name, false ) is not { } source ) continue;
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
					// The layer is track 2 alone: it plays at what it sits under or over the bed the shop cue
					// already plays, not at its own offset on top of a bed that carries none.
					Volume = source.Volume * DbGain( TrackDb( Host, name, 2 ) - TrackDb( Host, name, 1 ) )
				};
		}
		return cues;
	}

	internal static global::Deadlock.DeadlockMapAudioSource FindParticleSound( DeadlockMount host, string name, bool withSecondTrack = true )
	{
		// Callers ask for the cue a VData or a map entity names, which may be blank.
		if ( string.IsNullOrWhiteSpace( name ) )
			return null;
		var definition = FindAudioDefinition( host, name );
		if ( definition.Paths.Length == 0 )
			return null;
		var second = withSecondTrack ? SecondTrack( host, name ) : [];
		return new()
		{
			Tracks = definition.Paths,
			SecondTracks = second,
			// Track 2 states its level against track 1's — Abrams' step is -20 under -6 — so the second voice
			// carries the difference, not the -20 on top of a bed that already has the -6.
			SecondVolume = second.Length > 0 ? DbGain( TrackDb( host, name, 2 ) - TrackDb( host, name, 1 ) ) : 1f,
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
			// A base imports its distance as a substack: citadel_distance_falloff carries the plain keys and
			// citadel_perspective_default the per-listener ones. Reverb and mixer substacks are not distance.
			foreach ( var import in values.GetObjects( "base" ).Take( 32 ) )
			{
				var field = import.GetString( "field_name", "" );
				var target = import.GetString( "event_name" );
				if ( field is "" or "citadel_distance_falloff" ||
					(field == "citadel_perspective_default" && events.TryGetValue( target ?? "", out var layer ) &&
						layer.Keys.Any( key => key.StartsWith( "volume_falloff_", StringComparison.OrdinalIgnoreCase ) )) )
					pending.Enqueue( target );
			}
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
			silent |= normalized.Any( x => x.Equals( NullSound, StringComparison.OrdinalIgnoreCase ) );
			// The null sample is how a soundscape says "nothing here": it's shipped, so it would pass the
			// existence check and become a bed that loops silence instead of marking the zone silent.
			return normalized
				.Where( x => !x.Equals( NullSound, StringComparison.OrdinalIgnoreCase )
					&& DeadlockMount.IsMapSound( x + "_c" ) && host.FileExists( x + "_c" ) )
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
		// The plain key wins over a perspective one on the same layer; the layers keep their own order, so an event
		// overrides what it inherits.
		object Falloff( string stem )
		{
			foreach ( var level in levels )
			{
				if ( level[stem] is { } plain ) return plain;
				foreach ( var perspective in FalloffPerspectives )
					if ( level[$"{stem}_{perspective}"] is { } pick ) return pick;
			}
			return null;
		}
		float FalloffNumber( string stem ) => Falloff( stem ) is { } value ? KVValue.ToFloat( value ) : 0;
		var volume = DbGain( Number( "volume", 0 ) );
		// The sample list the mount plays is the event's track 1, whose own level the event may state on itself or
		// on the base it builds on. An emitter LOD layer carries its level on the mix instead (layer_*_vol_offset_db
		// and the OBB slots' own).
		if ( selected == "vsnd_files" )
			volume *= DbGain( Number( "track_1.vsnd_track_vol_offset_db", 0 ) );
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
		// 383 of the game's 87,351 events author a fade-in and two of those author zero; the engine's own default is
		// none. A ramp invented here holds a 0.3 s footstep back for two thirds of its length.
		return new( trackPaths, [.. randomLayers], volume, pitchMin, pitchMax, FalloffNumber( "volume_falloff_min" ), FalloffNumber( "volume_falloff_max" ),
			Number( "volume_fade_in", 0 ),
			Number( "volume_fade_out", 0.5f ), Flag( "position_force_from_player" ), silent,
			ReadFalloff( Falloff( "volume_falloff_curve_db" ) as object[] ), mix, Number( "volume_hideout_offset_db", 0 ),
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

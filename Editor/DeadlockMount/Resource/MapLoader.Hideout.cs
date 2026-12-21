using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// The hideout's buttons and its score. Each button's <c>hideout_action</c> names what it opens; the map
	/// authors only the prompt, the distance and the action, so the prompt text is the loc string's own name.
	/// </summary>
	private void BuildHideoutStations( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName != "dl_hideout" ) return;
		var holiday = entities.Any( x => x.Entity.Classname == "citadel_hideout_button" &&
			(x.Entity.GetString( "interact_loc_string" ) == "#Citadel_Hideout_HolidayChallenge" ||
			 x.Entity.GetString( "model", "" ).Contains( "wintertree_button", StringComparison.OrdinalIgnoreCase )) );
		var score = BuildHideoutScore( entities, holiday );
		foreach ( var (entity, go) in entities )
		{
			if ( entity.Classname != "citadel_hideout_button" || !go.IsValid() ) continue;
			if ( go.GetComponent<DeadlockHideoutButton>() is not { } button ) continue;
			button.Action = entity.GetInt( "hideout_action" );
			// Play is the game's own door to a game mode, and this mount has one: Midtown, where a round starts.
			if ( button.Action == 1 ) button.TravelTo = "dl_midtown";
			if ( entity.GetFloat( "interact_distance" ) is > 0 and var reach ) button.Distance = reach;
			button.Prompt = Prompt( entity );
			// An earned globe and the gift tree are prop and sign: neither opens anything of its own.
			button.NonInteractive = entity.GetString( "interact_loc_string" ) == "#Citadel_Hideout_XmasGlobeEarned_Temp" ||
				entity.GetInt( "hideout_action" ) == 10;
			button.Score = score;
		}
	}

	private static string Prompt( MapEntity entity ) => entity.GetString( "interact_loc_string" ) switch
	{
		"#Citadel_Hideout_Play" => "Play",
		"#Citadel_Hideout_Watch" => "Watch",
		"#Citadel_Hideout_Learn" => "Learn",
		"#Citadel_Hideout_News_Button" => "News",
		"#Citadel_Hideout_Ranked" => "Ranked",
		"#Citadel_Hideout_VoiceLines" => "Voice lines",
		"#Citadel_Hideout_Fireplace_Viewing" => "View the fireplace",
		_ => "",
	};

	/// <summary>
	/// <c>Music.Hideout</c> as its stack plays it: one 155 bpm loop of four stems from the play button, gated by
	/// the listener's distance to that button and by facing it. The winter event swaps in <c>Music.Hideout.Xmas</c>.
	/// </summary>
	private DeadlockHideoutScore BuildHideoutScore( List<(MapEntity Entity, GameObject GameObject)> entities, bool holiday )
	{
		var play = entities.FirstOrDefault( x => x.Entity.Classname == "citadel_hideout_button" &&
			x.Entity.GetInt( "hideout_action" ) == 1 && x.GameObject.IsValid() );
		if ( play.GameObject is null ) return null;

		var name = holiday && Host.MapSoundEvents.ContainsKey( "Music.Hideout.Xmas" ) ? "Music.Hideout.Xmas" : "Music.Hideout";
		var levels = Inheritance( name );
		if ( levels.Count == 0 )
		{
			Log.Warning( $"{mapName}: the play button names score '{name}', which the sound events don't hold." );
			return null;
		}
		// A stem the chosen event silences, or one with no mounted sample, leaves the source empty and mute.
		DeadlockMapAudioSource Stem( string key )
		{
			var tracks = Tracks( levels, key );
			if ( tracks.Length == 0 ) return null;
			return new() { Tracks = tracks, Spatial = false, Volume = 1, FadeIn = 0 };
		}
		var baseStem = Stem( "vsnd_files_play_base" );
		if ( baseStem is null ) return null;
		baseStem.Volume = MathF.Pow( 10, Number( levels, "volume", 0 ) / 20 );
		baseStem.FadeOut = Number( levels, "volume_fade_out", .5f );

		var score = play.GameObject.Components.Create<DeadlockHideoutScore>();
		score.Base = baseStem;
		score.Fx = Stem( "vsnd_files_play_base_fx" );
		if ( score.Fx is not null )
		{
			score.Fx.Volume = baseStem.Volume;
			score.Fx.FadeOut = baseStem.FadeOut;
		}
		score.MinDistance = Number( levels, "play_button_volume_min_distance", 150 );
		score.MaxDistance = Number( levels, "play_button_volume_max_distance", 550 );
		score.FxOffsetDb = Number( levels, "base_fx_layer_vol_offset_db", -3 );
		score.FxFacingFloor = Number( levels, "base_fx_layer_facing_min_volume_linear", .25f );
		score.FxVelocity = Number( levels, "base_fx_layer_max_velocity", .25f );
		score.BaseVelocity = Number( levels, "distance_attenuation_max_velocity", .5f );
		score.AfkFloor = Math.Clamp( Number( levels, "afk_vol_floor_linear_min_base", .1f ), 0, 1 );

		// The layer's chord table is the arpeggio over the stems, not part of them: it rides on the same play button
		// and starts on the frame the stems do, while the mixer above keeps its distance and facing gates. A build
		// whose table carries no chords starts nothing, which is what the file says.
		var layer = Host.MusicStates().FirstOrDefault( x => x.Name == "EMusicState_Hideout" )?.Layers.FirstOrDefault();
		if ( layer is { Chords.Count: > 0, Arpeggiators.Count: > 0 } )
			play.GameObject.Components.Create<DeadlockMusicArpeggio>().Layer = layer;

		// The two one-shot events the buttons start: the play menu's build and the fireplace's own score.
		var build = FindParticleSound( Host, holiday && Host.MapSoundEvents.ContainsKey( "Music.Hideout.Build.Xmas" )
			? "Music.Hideout.Build.Xmas" : "Music.Hideout.Build" );
		if ( build is not null )
		{
			build.Spatial = false;
			score.Build = build;
		}
		var fireplace = holiday ? FindParticleSound( Host, "Music.Hideout.Fireplace.Xmas" ) : null;
		if ( fireplace is not null )
		{
			fireplace.Spatial = false;
			score.Fireplace = fireplace;
		}

		// The play button's pulse graph turns the fortune teller's apparition on while someone stands on the
		// salt circle; the brush and the effect are authored, only their wiring lives in the graph.
		if ( entities.FirstOrDefault( x => x.Entity.Classname == "trigger_multiple" &&
			x.Entity.TargetName == "[PR#]aoe_fortune_teller" ).GameObject is { } aoe )
			score.Volume = aoe.GetComponent<ModelCollider>( true ) is { IsTrigger: true } trigger ? trigger : null;
		if ( entities.FirstOrDefault( x => x.Entity.TargetName == "[PR#]fortune_teller_fx_on" ).GameObject is { } fx )
			score.Apparition = fx.GetComponent<DeadlockParticleEffect>();
		return score;
	}

	/// <summary>The event and the events it inherits from, nearest first.</summary>
	private List<KVObject> Inheritance( string name )
	{
		var levels = new List<KVObject>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var current = name; current is { Length: > 0 } && seen.Add( current ); )
		{
			if ( !Host.MapSoundEvents.TryGetValue( current, out var values ) ) break;
			levels.Add( values );
			current = values.GetString( "base" );
		}
		return levels;
	}

	private static float Number( List<KVObject> levels, string key, float fallback )
	{
		foreach ( var level in levels )
		{
			if ( level[key] is not { } value || value is object[] or KVObject ) continue;
			var number = KVValue.ToFloat( value );
			if ( float.IsFinite( number ) ) return number;
		}
		return fallback;
	}

	private string[] Tracks( List<KVObject> levels, string key )
	{
		string[] paths = null;
		foreach ( var level in levels )
		{
			paths = level[key] switch
			{
				string path => [path],
				object[] list => list.OfType<string>().ToArray(),
				_ => null,
			};
			if ( paths is not null ) break;
		}
		return (paths ?? []).Select( CompiledWorld.NormalizePath )
			.Where( x => DeadlockMount.IsMapSound( x + "_c" ) && Host.FileExists( x + "_c" ) )
			.Select( x => $"mount://{Host.Ident}/{x}" ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
	}
}

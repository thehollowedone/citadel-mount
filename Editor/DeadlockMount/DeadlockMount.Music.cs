using System;
using global::Deadlock;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	// The three layers a music state can carry: m_MusicStateDefault, m_MusicStateAmber and m_MusicStateSapphire.
	private static readonly (string Key, int Team)[] MusicLayers = [("m_MusicStateDefault", 0), ("m_MusicStateAmber", 2), ("m_MusicStateSapphire", 3)];

	// EMidiNotePitch_<octave><name>, the enum the game lists from 0A to 8C: MIDI 60 is 4C in that naming.
	private static readonly string[] MidiNames = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

	private List<global::Deadlock.DeadlockMusicState> _musicStates;
	private List<global::Deadlock.DeadlockMusicArpeggiator> _musicArpeggiators;

	/// <summary>
	/// The state table from <c>scripts/music_data.vdata_c</c>: every state, and inside it one layer per side. A
	/// layer is its sound event, the three flags that say how the state is left — an exit time, a hard interrupt
	/// and a resume position — the <c>m_bSetToNoneStateWhenFinished</c> flag that holds it when its cue ends, and,
	/// where the file writes one, its own generated score: a <c>m_Chords</c> table played on the arpeggiators the
	/// layer names from the file's <c>m_Arpeggiators</c> definitions. What stays unread is the intro cue's seek
	/// markers (<c>m_SyncTimes</c>, <c>m_flSyncOffset</c>) and <c>m_nDeferState</c>; they are named once.
	/// </summary>
	internal List<global::Deadlock.DeadlockMusicState> MusicStates()
	{
		lock ( _resolvedVData )
		{
			if ( _musicStates is not null ) return _musicStates;
			var states = new List<global::Deadlock.DeadlockMusicState>();
			_musicStates = states;
			var arpeggiators = MusicArpeggiators();

			if ( GetVData( "m_MusicCues" )?.GetObject( "m_MusicStateData" ) is not { } data )
			{
				Log.Warning( "scripts/music_data.vdata_c carries no m_MusicCues.m_MusicStateData, so the round has no score states." );
				return states;
			}

			int silent = 0, layers = 0, chords = 0, referenced = 0;
			var dropped = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var name in data.Keys )
			{
				if ( data[name] is not KVObject entry ) continue;
				var state = new global::Deadlock.DeadlockMusicState { Name = name };
				foreach ( var (key, team) in MusicLayers )
				{
					if ( entry.GetObject( key ) is not { } layer ) continue;
					layers++;
					var score = new global::Deadlock.DeadlockMusicLayer
					{
						Team = team,
						Event = layer.GetString( "m_strSoundEvent" ),
						ExitSeconds = layer.GetFloat( "m_flExitTimeSeconds" ),
						InterruptStop = layer.GetBool( "m_bInterruptStop" ),
						Resume = layer.GetBool( "m_bResume" ),
						HoldsWhenFinished = !layer.GetBool( "m_bSetToNoneStateWhenFinished", true ),
						Bpm = layer.GetFloat( "m_flBpm" ),
						Chords = ReadChords( layer, name, dropped ),
					};
					chords += score.Chords.Count;
					foreach ( var arpeggiator in layer.GetStringArray( "m_Arpeggiators" ) )
					{
						referenced++;
						if ( arpeggiators.FirstOrDefault( x => string.Equals( x.Name, arpeggiator, StringComparison.OrdinalIgnoreCase ) ) is { } found )
							score.Arpeggiators.Add( found );
						else
							dropped.Add( $"state {name} names arpeggiator '{arpeggiator}', which its m_Arpeggiators table does not define." );
					}
					// EMusicState_None is the table's silence: the state exists and names nothing to play.
					if ( score.Event is { Length: > 0 } ) state.Layers.Add( score );
					else silent++;
				}
				if ( state.Layers.Count > 0 )
					states.Add( state );
			}

			foreach ( var line in dropped )
				Log.Warning( $"scripts/music_data.vdata_c: {line}" );

			Log.Info( $"Music data: {data.Count} states, {states.Count} with a cue and {silent} layers without " +
				$"({states.Sum( x => x.Layers.Count )} of {layers} layers). {chords} chords across " +
				$"{states.Sum( x => x.Layers.Count( l => l.Chords.Count > 0 ) )} layers and {referenced} arpeggiator " +
				$"references over {arpeggiators.Count} definitions now generate notes, and " +
				$"{states.Sum( x => x.Layers.Count( l => l.HoldsWhenFinished ) )} layers hold when their cue ends. " +
				"The intro's m_SyncTimes and m_flSyncOffset markers and the two layers' m_nDeferState stay unread." );
			return states;
		}
	}

	/// <summary>
	/// The file's <c>m_Arpeggiators</c> table: each definition names the sampler its notes play on, the span of
	/// recorded notes that sampler covers, the mode a chord without one takes, and the interval an octave moves.
	/// </summary>
	internal List<global::Deadlock.DeadlockMusicArpeggiator> MusicArpeggiators()
	{
		lock ( _resolvedVData )
		{
			if ( _musicArpeggiators is not null ) return _musicArpeggiators;
			var arpeggiators = _musicArpeggiators = new List<global::Deadlock.DeadlockMusicArpeggiator>();

			if ( GetVData( "m_Arpeggiators" ) is not { } table )
			{
				Log.Warning( "scripts/music_data.vdata_c carries no m_Arpeggiators table, so no layer can sound its chords." );
				return arpeggiators;
			}

			foreach ( var name in table.Keys )
			{
				if ( table[name] is not KVObject definition ) continue;
				var sampler = definition.GetString( "m_strSamplerEvent" );
				if ( string.IsNullOrEmpty( sampler ) )
				{
					Log.Warning( $"scripts/music_data.vdata_c: arpeggiator '{name}' names no m_strSamplerEvent, so it has no voice." );
					continue;
				}
				var lowest = MidiNote( definition.GetString( "m_nLowestNote" ) );
				var highest = MidiNote( definition.GetString( "m_nHighestNote" ) );
				if ( lowest < 0 || highest <= lowest )
				{
					Log.Warning( $"scripts/music_data.vdata_c: arpeggiator '{name}' spans " +
						$"'{definition.GetString( "m_nLowestNote" )}'..'{definition.GetString( "m_nHighestNote" )}', which is not a note range." );
					continue;
				}
				arpeggiators.Add( new global::Deadlock.DeadlockMusicArpeggiator
				{
					Name = name,
					SamplerEvent = sampler,
					Lowest = lowest,
					Highest = highest,
					DefaultMode = ArpMode( definition.GetString( "m_nDefaultArpMode" ) ),
					TransposeSteps = definition.GetInt32( "m_nTransposeSteps", 12 ),
				} );
			}
			return arpeggiators;
		}
	}

	// m_Chords: one entry per chord, named for its place in the progression. m_flStartTime is when it takes over,
	// m_ChordVoicing its notes, m_nNumOctaves how far up they repeat, m_ArpeggiatorMode how they are walked and
	// m_strRenderedChordEvent the recording it plays instead of being voiced.
	private List<global::Deadlock.DeadlockMusicChord> ReadChords( KVObject layer, string state, HashSet<string> dropped )
	{
		var chords = new List<global::Deadlock.DeadlockMusicChord>();
		if ( layer.GetObject( "m_Chords" ) is not { } table ) return chords;

		foreach ( var name in table.Keys )
		{
			if ( table[name] is not KVObject chord ) continue;
			var voicing = new List<int>();
			foreach ( var voice in chord.GetArray( "m_ChordVoicing" ) ?? [] )
			{
				var note = voice is string pitch ? MidiNote( pitch ) : -1;
				if ( note >= 0 ) voicing.Add( note );
				else
					dropped.Add( $"chord '{name}' in {state} voices '{voice}', which is not an EMidiNotePitch name, so that note is silent." );
			}
			chords.Add( new global::Deadlock.DeadlockMusicChord
			{
				Name = name,
				StartSeconds = chord.GetFloat( "m_flStartTime" ),
				Voicing = [.. voicing],
				Octaves = Math.Max( 1, chord.GetInt32( "m_nNumOctaves", 1 ) ),
				Mode = ArpMode( chord.GetString( "m_ArpeggiatorMode" ) ),
				Rendered = chord.GetString( "m_strRenderedChordEvent" ),
			} );
		}
		return chords;
	}

	// 0A..8C: the leading digit is the octave, the rest one of the twelve names the enum spells flats with.
	private static int MidiNote( string name )
	{
		const string prefix = "EMidiNotePitch_";
		if ( name is null || !name.StartsWith( prefix, StringComparison.Ordinal ) ) return -1;
		var text = name[prefix.Length..];
		if ( text.Length is < 2 or > 3 || !char.IsAsciiDigit( text[0] ) ) return -1;
		var index = Array.IndexOf( MidiNames, text[1..] );
		return index < 0 ? -1 : (text[0] - '0' + 1) * 12 + index;
	}

	// The five values the game lists for EArpMode_*; a chord that leaves the key out takes the definition's own.
	private static global::Deadlock.DeadlockArpMode ArpMode( string name ) => name switch
	{
		"EArpMode_Up" => global::Deadlock.DeadlockArpMode.Up,
		"EArpMode_Down" => global::Deadlock.DeadlockArpMode.Down,
		"EArpMode_UpDown" => global::Deadlock.DeadlockArpMode.UpDown,
		"EArpMode_Random" => global::Deadlock.DeadlockArpMode.Random,
		_ => global::Deadlock.DeadlockArpMode.Default,
	};
}

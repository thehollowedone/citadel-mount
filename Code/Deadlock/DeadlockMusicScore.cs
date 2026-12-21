using System;

namespace Deadlock;

/// <summary>
/// The five values the game lists for <c>EArpMode_*</c>. <c>Default</c> defers to the arpeggiator
/// definition's own <c>m_nDefaultArpMode</c>, which is also what a chord that leaves <c>m_ArpeggiatorMode</c> out
/// means.
/// </summary>
public enum DeadlockArpMode
{
	Default,
	Up,
	Down,
	UpDown,
	Random,
}

/// <summary>
/// One entry of a layer's <c>m_Chords</c>. <c>m_flStartTime</c> is when the chord takes over, in seconds from the
/// cue's start, and it holds until the next chord's start rather than for a duration of its own: every start time
/// in the shipped table is a whole number of beats at the layer's <c>m_flBpm</c> (hideout's six chords are 16 beats
/// apart at 155 bpm, the brawl draft's are 20, 20, 10, 10, 12, 12 and 8 at 95).
/// </summary>
public sealed class DeadlockMusicChord
{
	[Property] public string Name { get; set; }
	[Property] public float StartSeconds { get; set; }
	/// <summary>m_ChordVoicing: MIDI notes in the file's own order, which is the order the arpeggiator walks.</summary>
	[Property] public int[] Voicing { get; set; } = [];
	/// <summary>m_nNumOctaves: how many times the voicing repeats, each one <see cref="DeadlockMusicArpeggiator.TransposeSteps"/> above the last.</summary>
	[Property] public int Octaves { get; set; } = 1;
	[Property] public DeadlockArpMode Mode { get; set; }
	/// <summary>m_strRenderedChordEvent: the recorded chord played when this entry starts, when the file names one.</summary>
	[Property] public string Rendered { get; set; }
}

/// <summary>
/// One entry of the file's <c>m_Arpeggiators</c>: the sampler a layer's chords sound on, the span of recorded notes
/// that sampler covers, and how its patterns repeat. All three definitions the game ships name the hideout's bell
/// over Bb1..G6, and <c>Music.Arp.Hideout.Bell</c> ships one recorded bell per semitone of that span
/// (<c>track_1.vsnd_selection_type = index</c>, 58 samples for 58 semitones), so a note selects a sample rather
/// than shifting the pitch of one.
/// </summary>
public sealed class DeadlockMusicArpeggiator
{
	[Property] public string Name { get; set; }
	[Property] public string SamplerEvent { get; set; }
	[Property] public int Lowest { get; set; }
	[Property] public int Highest { get; set; }
	[Property] public DeadlockArpMode DefaultMode { get; set; } = DeadlockArpMode.UpDown;
	/// <summary>m_nTransposeSteps: what one octave of a chord's m_nNumOctaves moves, 12 semitones in all three definitions.</summary>
	[Property] public int TransposeSteps { get; set; } = 12;

	/// <summary>
	/// The notes one chord sounds, in the order the arpeggiator plays them: the chord's voicing in its own order,
	/// repeated once per octave, then ordered by the chord's mode — Up keeps the file's order, Down reverses it,
	/// UpDown walks up and back without repeating either turning note, and Random shuffles each pass.
	/// </summary>
	public int[] Sequence( DeadlockMusicChord chord )
	{
		if ( chord?.Voicing is not { Length: > 0 } voicing )
			return [];

		var octaves = Math.Clamp( chord.Octaves, 1, 8 );
		var notes = new int[voicing.Length * octaves];
		for ( var octave = 0; octave < octaves; octave++ )
			for ( var note = 0; note < voicing.Length; note++ )
				notes[octave * voicing.Length + note] = Fold( voicing[note] + octave * TransposeSteps );

		switch ( chord.Mode == DeadlockArpMode.Default ? DefaultMode : chord.Mode )
		{
			case DeadlockArpMode.Down:
				Array.Reverse( notes );
				break;
			case DeadlockArpMode.UpDown when notes.Length > 1:
				var turned = new int[notes.Length * 2 - 2];
				Array.Copy( notes, turned, notes.Length );
				for ( var note = 1; note < notes.Length - 1; note++ )
					turned[notes.Length - 1 + note] = notes[notes.Length - 1 - note];
				notes = turned;
				break;
			case DeadlockArpMode.Random:
				for ( var note = notes.Length - 1; note > 0; note-- )
				{
					var swap = Random.Shared.Next( note + 1 );
					(notes[note], notes[swap]) = (notes[swap], notes[note]);
				}
				break;
		}
		return notes;
	}

	/// <summary>
	/// The note moved by whole octaves into the sampler's span, the range its samples are recorded over. One voicing
	/// in the shipped table needs it: the hideout's <c>4_E_q_i</c> starts on 1E, six semitones under the bell's lowest
	/// Bb1, and folds up onto 2E.
	/// </summary>
	public int Fold( int note )
	{
		if ( Highest - Lowest < 12 )
			return Math.Clamp( note, Lowest, Highest );
		while ( note < Lowest )
			note += 12;
		while ( note > Highest )
			note -= 12;
		return note;
	}

	/// <summary>The sample a note plays: its own recording, indexed from the span's lowest note.</summary>
	public int Sample( int note ) => Fold( note ) - Lowest;
}

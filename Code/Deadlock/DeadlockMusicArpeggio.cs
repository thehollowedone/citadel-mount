using System;

namespace Deadlock;

/// <summary>
/// The notes a state layer generates over its cue. A layer whose table names <c>m_Arpeggiators</c> and
/// <c>m_Chords</c> sounds a chord progression of its own: each <c>m_Chords</c> entry takes over at its
/// <c>m_flStartTime</c> and holds until the next, its <c>m_ChordVoicing</c> is walked once per <c>m_nNumOctaves</c>
/// in the order its <c>m_ArpeggiatorMode</c> names, and every note is played on the arpeggiator's sampler event.
/// An entry that also names <c>m_strRenderedChordEvent</c> plays that recording at its start — the postgame's
/// chords are recorded rather than voiced, and the file's own mapping is kept there even where the entry's name and
/// the event disagree (<c>3_G</c> plays <c>Music.RenderedChord.Postgame.Ebmaj</c>).
/// </summary>
[Hide]
public sealed partial class DeadlockMusicArpeggio : Component
{
	[Property] public List<DeadlockMusicChord> Chords { get; set; } = [];
	[Property] public List<DeadlockMusicArpeggiator> Arpeggiators { get; set; } = [];
	[Property] public float Bpm { get; set; }
	/// <summary>
	/// The game's <c>music_arpeggiator_beat_subdivision</c>: 1 quarter, 2 eighth, 3 triplet, 4 sixteenth. The
	/// shipped music data carries no value for it, and the convar's own default is 4, so the arp steps in
	/// sixteenths.
	/// </summary>
	[Property] public float Subdivision { get; set; } = 4;

	/// <summary>
	/// The layer a scene hands the score at load, played from the frame the scene starts. The director leaves it
	/// empty and starts a state's progression itself.
	/// </summary>
	[Property] public DeadlockMusicLayer Layer { get; set; }

	private sealed class Voice
	{
		public DeadlockMusicArpeggiator Arpeggiator;
		public int[] Notes;
		public int Cursor;
	}

	private static readonly Comparison<DeadlockMusicChord> ByStart =
		( a, b ) => a.StartSeconds.CompareTo( b.StartSeconds );

	private readonly HashSet<string> unresolved = new( StringComparer.OrdinalIgnoreCase );
	private DeadlockMusicChord[] ordered = [];
	private Voice[] voices = [];
	private Vector3 at;
	private float startedAt, step, nextNoteAt;
	private int nextChord;

	/// <summary>Whether the score has chords left to sound, which a layer without a table never does.</summary>
	public bool Playing => ordered.Length > 0 && Active;

	/// <summary>Starts a layer's progression at the moment the cue starts, so chord times are the cue's own.</summary>
	public void Play( DeadlockMusicLayer layer, Vector3 point )
	{
		Chords = layer?.Chords ?? [];
		Arpeggiators = layer?.Arpeggiators ?? [];
		Bpm = layer?.Bpm ?? 0;
		at = point;
		startedAt = Time.Now;
		nextChord = 0;
		nextNoteAt = startedAt;
		voices = [];
		ordered = [.. Chords];
		Array.Sort( ordered, ByStart );
		step = Bpm > 0 ? 60f / Bpm / Math.Clamp( Subdivision, 1, 4 ) : 0;
		Advance();
	}

	/// <summary>Leaves the notes already sounding to their own tails; the next state starts its own clock.</summary>
	public void Stop()
	{
		ordered = [];
		voices = [];
		nextChord = 0;
	}

	protected override void OnStart()
	{
		// A layer attached by a scene starts with that scene's own score, which starts its stems here too.
		if ( Layer is not null && !Application.IsDedicatedServer && !Scene.IsEditor )
			Play( Layer, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( ordered.Length == 0 || Application.IsDedicatedServer || Scene.IsEditor ) return;
		Advance();
	}

	private void Advance()
	{
		var elapsed = Time.Now - startedAt;
		while ( nextChord < ordered.Length && ordered[nextChord].StartSeconds <= elapsed )
			StartChord( ordered[nextChord++] );

		if ( step <= 0 || voices.Length == 0 ) return;
		// A hitch (a load, an alt-tab) is one late note rather than a burst of everything that was missed.
		if ( Time.Now - nextNoteAt > 1 )
			nextNoteAt = Time.Now + step;
		while ( Time.Now >= nextNoteAt )
		{
			foreach ( var voice in voices )
			{
				if ( voice.Notes.Length == 0 ) continue;
				Sample( voice.Arpeggiator, voice.Notes[voice.Cursor % voice.Notes.Length] );
				voice.Cursor++;
			}
			nextNoteAt += step;
		}
	}

	private void StartChord( DeadlockMusicChord chord )
	{
		if ( chord.Rendered is { Length: > 0 } rendered && DeadlockMapAudio.PlayEvent( rendered, at, report: false ) is null &&
			unresolved.Add( rendered ) )
			Log.Warning( $"Deadlock music: chord '{chord.Name}' names '{rendered}', which no mounted sound event resolves." );

		voices = [.. Arpeggiators.Where( x => x is { SamplerEvent.Length: > 0 } ).Select( x => new Voice
		{
			Arpeggiator = x,
			Notes = x.Sequence( chord ),
		} )];
		nextNoteAt = MathF.Max( nextNoteAt, Time.Now );
	}

	// The sampler event selects its sample by index, so the note is the recording that pitch was made at. The cue
	// is resolved the way every other mounted event is and handed to the same Play one track at a time; the arp is
	// authored panner_mode = bypass, which the mount's source carries no field for, so it plays flat rather than
	// panned at the map.
	private void Sample( DeadlockMusicArpeggiator arpeggiator, int note )
	{
		if ( DeadlockMapAudio.ResolveEvent?.Invoke( arpeggiator.SamplerEvent ) is not { Tracks.Length: > 0 } cue )
		{
			if ( unresolved.Add( arpeggiator.SamplerEvent ) )
				Log.Warning( $"Deadlock music: arpeggiator '{arpeggiator.Name}' names '{arpeggiator.SamplerEvent}', which no mounted sound event resolves." );
			return;
		}
		var sample = cue.Tracks[Math.Clamp( arpeggiator.Sample( note ), 0, cue.Tracks.Length - 1 )];
		if ( SoundFile.Load( sample ) is not { IsValid: true } sound ) return;
		if ( DeadlockMapAudio.Play( cue, [sound], at, cue.Volume, cue.FadeIn ) is { } handle )
			handle.SpacialBlend = 0;
	}
}

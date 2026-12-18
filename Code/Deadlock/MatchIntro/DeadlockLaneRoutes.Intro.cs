using System;

namespace Deadlock;

// The Midtown match introduction. StartMatch musters the opening wave at its base
// anchors, holds it there while the local player's patron card shows, then releases
// it lane by lane so the troopers visibly divide to either side. The round clock and
// every timer tests rely on keep running from StartMatch: the intro only holds the
// first wave back and overlays the reveal, it shifts no cadence.
public sealed partial class DeadlockLaneRoutes
{
	[Property] public float IntroSeconds { get; set; } = 5.5f;
	[Sync( SyncFlags.FromHost )] public bool IntroActive { get; private set; }
	[Sync( SyncFlags.FromHost )] public int IntroPhase { get; private set; }

	// A held muster must clear the base well before the 30 second wave could
	// reinforce a slot whose rider is still suspended on a cable.
	private const float MaxIntroSeconds = 15;
	private const float LaneGap = .6f;
	private const float SlotGap = .15f;
	private const float DivideSpread = 2 * LaneGap + 3 * SlotGap;
	private const float MusicFade = 1;
	private float divideAt, introEnds;
	private int introTeam;
	private bool introMusicOn;
	private SoundHandle introVoice;
	private DeadlockMapAudioSource introCue;

	private void BeginIntro()
	{
		float total = Math.Clamp( IntroSeconds, 0, MaxIntroSeconds );
		if ( total <= 0 ) return;
		float reveal = total - DivideSpread;
		foreach ( var source in Departures )
		{
			var track = Tracks[source.TrackIndex];
			float delay = reveal + Array.IndexOf( MatchLanes, track.Lane ) * LaneGap + track.Slot * SlotGap;
			Deploy( source.Team, track.Lane, track.Slot, track.Slot == 3, true, delay );
		}
		// The muster is wave one. Held releases replace the immediate departure
		// the wave clock would have issued on the first tick after StartMatch.
		Wave = 1;
		divideAt = Time.Now + reveal;
		introEnds = Time.Now + total;
		IntroPhase = 1;
		IntroActive = true;
	}

	private void TickIntro()
	{
		if ( !IntroActive ) return;
		if ( !RoundLive || Winner != 0 ) { StopIntro(); return; }
		if ( IntroPhase == 1 && Time.Now >= divideAt ) IntroPhase = 2;
		if ( Time.Now >= introEnds ) StopIntro();
	}

	// The host's hold-to-stop shortcut doubles as the skip while the intro runs.
	private void SkipIntro()
	{
		foreach ( var d in deployed )
		{
			if ( d.Elapsed < 0 ) d.Elapsed = 0;
			d.HoldUntil = 0;
		}
		StopIntro();
	}

	private void StopIntro()
	{
		IntroActive = false;
		IntroPhase = 0;
		divideAt = introEnds = 0;
		introTeam = 0;
	}

	// Every client follows the replicated intro state so a hosted round opens
	// with the same cue everywhere, without the host relaying sound calls.
	private void UpdateIntroAudio()
	{
		if ( Application.IsDedicatedServer || IntroActive == introMusicOn ) return;
		introMusicOn = IntroActive;
		if ( !IntroActive )
		{
			introVoice?.Stop( MusicFade );
			introVoice = null;
			return;
		}
		if ( IntroCue is not { Tracks.Length: > 0 } ) return;
		var files = IntroCue.Tracks.Select( SoundFile.Load ).Where( f => f is { IsValid: true } ).ToList();
		introVoice = files.Count > 0 ? DeadlockMapAudio.Play( IntroCue, files, WorldPosition, IntroCue.Volume, 0 ) : null;
	}

	private void DropIntroAudio()
	{
		introVoice?.Stop();
		introVoice = null;
		introMusicOn = false;
	}

	// Music.MatchIntro.MatchStart.King from music.vsndevts_c, which the mount already
	// reads whole. Its file lives under sounds/music/, so the existing sound
	// registration serves it and no allowlist changes are involved.
	private DeadlockMapAudioSource IntroCue => introCue ??= new DeadlockMapAudioSource
	{
		Tracks = [DeadlockMounts.Path( "sounds/music/match_intro/music_match_start_king_160bpm.vsnd" )],
		Spatial = false,
		FadeOut = MusicFade
	};

	private void ResolveIntroTeam()
	{
		// The reveal card names the listener's side; spectators get no card.
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.IsProxy ) { introTeam = hero.SpawnTeam; return; }
	}
}

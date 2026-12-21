using System;

namespace Deadlock;

// The Midtown match introduction. StartMatch musters the opening wave at its base
// anchors, holds it there until citadel_trooper_spawn_initial (16 s, the game's own
// first-wave time) while the local player's patron card shows, then releases it lane
// by lane so the troopers visibly divide to either side. The round clock and every
// timer tests rely on keep running from StartMatch: the intro holds the first wave to
// the game's first-wave time and shifts no later wave.
public sealed partial class DeadlockLaneRoutes
{
	[Property] public float IntroSeconds { get; set; } = 5.5f;
	[Sync( SyncFlags.FromHost )] public bool IntroActive { get; private set; }
	[Sync( SyncFlags.FromHost )] public int IntroPhase { get; private set; }

	// The card never runs longer than this; the muster still waits WaveInitial, so the hold ends
	// well before the 30 second interval could reinforce a slot whose rider was on a cable.
	private const float MaxIntroSeconds = 15;
	private const float LaneGap = .6f;
	private const float SlotGap = .15f;
	private const float DivideSpread = 2 * LaneGap + 3 * SlotGap;
	private float divideAt, introEnds;
	private int introTeam;

	private void BeginIntro()
	{
		float card = Math.Clamp( IntroSeconds, 0, MaxIntroSeconds );
		// No card means no muster: the wave clock then deploys wave one on its own at WaveInitial.
		if ( card <= 0 ) return;
		// The muster is wave one and leaves when the game's first wave would, so the card covers
		// that wait whenever it is the longer of the two.
		float muster = MathF.Max( card, WaveInitial );
		float reveal = muster - DivideSpread;
		foreach ( var source in Departures )
		{
			var track = Tracks[source.TrackIndex];
			float delay = reveal + Array.IndexOf( MatchLanes, track.Lane ) * LaneGap + track.Slot * SlotGap;
			Deploy( source.Team, track.Lane, track.Slot, track.Slot == 3, true, delay, true );
		}
		// The muster is wave one. Held releases replace the departure the wave clock would have
		// issued at the first-wave time.
		Wave = 1;
		divideAt = Time.Now + reveal;
		introEnds = Time.Now + muster;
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

	private void ResolveIntroTeam()
	{
		// The reveal card names the listener's side, from the same resolver the match end plate and
		// the round's music read, so the three never disagree about which side is theirs.
		introTeam = ListenerTeam();
	}
}

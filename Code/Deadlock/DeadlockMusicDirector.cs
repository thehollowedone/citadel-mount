using System;

namespace Deadlock;

/// <summary>
/// One layer of a music state: the variant a side hears. <c>scripts/music_data.vdata_c</c> gives every state an
/// <c>m_MusicStateDefault</c> and, for the states that name a side, an <c>m_MusicStateAmber</c> and an
/// <c>m_MusicStateSapphire</c> beside it.
/// </summary>
public sealed class DeadlockMusicLayer
{
	/// <summary>0 for the default layer, 2 for Amber, 3 for Sapphire.</summary>
	[Property] public int Team { get; set; }
	[Property] public string Event { get; set; }
	/// <summary>m_flExitTimeSeconds: how far into the cue the state leaves, or 0 when it is held by its condition.</summary>
	[Property] public float ExitSeconds { get; set; }
	/// <summary>m_bInterruptStop: an interrupted cue is cut rather than faded on the event's own volume_fade_out.</summary>
	[Property] public bool InterruptStop { get; set; }
	/// <summary>m_bResume: re-entering the state picks the cue up where it stopped.</summary>
	[Property] public bool Resume { get; set; }
	/// <summary>
	/// m_bSetToNoneStateWhenFinished: the file writes False on Title, Won and Lost, which holds those states after
	/// their cue instead of falling to EMusicState_None. Every other layer omits the key, and that fall is the default.
	/// </summary>
	[Property] public bool HoldsWhenFinished { get; set; }
	/// <summary>m_flBpm: the tempo the layer's chord table is written at, or -1 where the layer has none.</summary>
	[Property] public float Bpm { get; set; }
	/// <summary>m_Chords: the progression the layer's arpeggiators play over its cue.</summary>
	[Property] public List<DeadlockMusicChord> Chords { get; set; } = [];
	/// <summary>m_Arpeggiators: the definitions from the file's own arpeggiator table that this layer starts.</summary>
	[Property] public List<DeadlockMusicArpeggiator> Arpeggiators { get; set; } = [];
}

public sealed class DeadlockMusicState
{
	[Property] public string Name { get; set; }
	[Property] public List<DeadlockMusicLayer> Layers { get; set; } = [];
}

/// <summary>
/// The round's score, from the state table in <c>scripts/music_data.vdata_c</c>. One state is current at a time:
/// the first live condition below wins, and the state the table gives no event — <c>EMusicState_None</c> — is
/// silence, which is what a Deadlock round plays between cues. A state is left on the cue's own
/// <c>volume_fade_out</c>, cut outright when its layer sets <c>m_bInterruptStop</c>, and picked up where it
/// stopped when its layer sets <c>m_bResume</c>. Volumes and fades are the events' own; the table carries none.
/// A layer that writes a chord table sounds its progression over the cue through <see cref="DeadlockMusicArpeggio"/>,
/// the postgame's rendered chords included.
/// </summary>
[Hide]
public sealed partial class DeadlockMusicDirector : Component
{
	public const string MatchStart = "EMusicState_MatchStart_Main";
	public const string BaseUnderAttack = "EMusicState_BaseUnderAttack";
	public const string Shop = "EMusicState_Shop";
	public const string Zipline = "EMusicState_Zipline";
	public const string IdolCarry = "EMusicState_Idol_Carry";
	public const string Won = "EMusicState_Won";
	public const string Lost = "EMusicState_Lost";
	public const string PostGame = "EMusicState_PostGame";
	public const string None = "EMusicState_None";

	// The three states a finished match passes through, in order: the result stinger, the postgame's bed, silence.
	private enum ResultStage { Stinger, Bed, Done }

	[Property] public List<DeadlockMusicState> States { get; set; } = [];
	[Property] public DeadlockLaneRoutes Round { get; set; }
	/// <summary>Music.Base.Attack's own volume_fade_out: how long after the last hit the calm takes to arrive.</summary>
	[Property] public float CalmSeconds { get; set; } = 3;

	private readonly Dictionary<string, float> positions = new( StringComparer.OrdinalIgnoreCase );
	private readonly HashSet<string> unresolved = new( StringComparer.OrdinalIgnoreCase );
	private string current;
	private DeadlockSoundVoice voice;
	private DeadlockMusicArpeggio generated;
	private ResultStage resultStage;
	private float attackUntil, attackFrom;
	private float sampledAt;

	/// <summary>The state the score is in, for a HUD or a test to read.</summary>
	public string State => current;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor || !Round.IsValid() ) return;
		if ( Time.Now - sampledAt < .1f ) return;
		sampledAt = Time.Now;
		int mine = Round.ListenerTeam();
		SampleAttack( mine );
		if ( Round.Winner is not (2 or 3) ) resultStage = ResultStage.Stinger;
		AdvanceResult( mine );
		var desired = Desired( mine );
		if ( !string.Equals( desired, current, StringComparison.OrdinalIgnoreCase ) )
			Enter( desired, mine );
	}

	// EMusicState_PostGame is reached only through the match's end: the file names no entrance for it, so the
	// stinger chain is the whole of it.
	private string Desired( int mine )
	{
		// The table has no state for a team whose side nothing resolved; both of its end states name a side.
		if ( Round.Winner is 2 or 3 && mine is 2 or 3 )
			return resultStage switch
			{
				ResultStage.Bed => PostGame,
				ResultStage.Done => None,
				_ => Round.Winner == mine ? Won : Lost,
			};
		// Music.Shop.Silence: an open shop takes the score away rather than playing over it.
		if ( ShopOpen() ) return Shop;
		// Music.Idol.Pickup.Lp: the idol's loop belongs to the team carrying it.
		if ( mine is 2 or 3 && IdolCarried( mine ) ) return IdolCarry;
		if ( Time.Now < attackUntil ) return BaseUnderAttack;
		// Music.Zipline.Lp: the cable silences the score for the length of the ride.
		if ( OnCable() ) return Zipline;
		if ( MatchStartLive( mine ) ) return MatchStart;
		return None;
	}

	// m_flExitTimeSeconds: the match-start cue leaves 24.2 s (King) or 25 s (Mother) into the round. The
	// table's default layer declares no exit, and that variant holds until its cue has played out.
	private bool MatchStartLive( int mine )
	{
		if ( !Round.RoundLive || Layer( MatchStart, mine ) is not { } layer ) return false;
		if ( layer.ExitSeconds > 0 ) return Round.RoundSeconds < layer.ExitSeconds;
		return current != MatchStart || voice is { IsPlaying: true };
	}

	// Both result layers hold their state when the cue ends (m_bSetToNoneStateWhenFinished = False), so a finished
	// match's next state is the postgame's own bed, the music side of EGameState_PostGame. That layer carries no
	// such flag, so its cue is where the score ends in silence.
	private void AdvanceResult( int mine )
	{
		if ( current is not (Won or Lost or PostGame) ) return;
		if ( voice is { IsPlaying: true } ) return;
		if ( current == PostGame )
		{
			resultStage = ResultStage.Done;
			return;
		}
		resultStage = Layer( current, mine ) is { HoldsWhenFinished: true } && Layer( PostGame, mine ) is not null
			? ResultStage.Bed
			: ResultStage.Done;
	}

	private void Enter( string state, int mine )
	{
		var leaving = current is { Length: > 0 } ? Layer( current, mine ) : null;
		if ( voice is not null )
		{
			if ( leaving is { Resume: true } ) positions[current] = voice.Time;
			if ( leaving is { InterruptStop: true } ) voice.Stop( 0 );
			else voice.Stop();
		}
		voice = null;
		current = state;
		generated?.Stop();

		// EMusicState_None carries no event: the state it left fades out and the round is silent.
		if ( Layer( state, mine ) is not { } layer || string.IsNullOrEmpty( layer.Event ) ) return;
		voice = DeadlockMapAudio.PlayEventLoop( layer.Event, WorldPosition, report: false );
		if ( voice is null )
		{
			// A state whose cue the mount cannot play is one dropped cue, and it gets its one line.
			if ( unresolved.Add( layer.Event ) )
				Log.Warning( $"Deadlock music: state {state} names '{layer.Event}', which no mounted sound event resolves." );
			return;
		}
		if ( layer.Resume && positions.TryGetValue( state, out var at ) )
			voice.Time = at;
		// A layer with a chord table sounds its progression over the cue, its clock on the cue's start.
		if ( layer.Chords.Count > 0 && layer.Arpeggiators.Count > 0 )
		{
			generated ??= GameObject.GetComponent<DeadlockMusicArpeggio>( true ) ??
				GameObject.Components.Create<DeadlockMusicArpeggio>();
			generated.Play( layer, WorldPosition );
		}
	}

	// The listener's side hears its own layer; a side nothing resolved hears the default one.
	private DeadlockMusicLayer Layer( string state, int mine )
	{
		foreach ( var entry in States )
		{
			if ( !string.Equals( entry.Name, state, StringComparison.OrdinalIgnoreCase ) ) continue;
			return entry.Layers.FirstOrDefault( x => mine is 2 or 3 && x.Team == mine ) ??
				entry.Layers.FirstOrDefault( x => x.Team == 0 );
		}
		return null;
	}

	// The base score follows the two structures behind a team's base guardians: a hit on either raises it, and
	// the cue's fade-out bounds the calm that brings it back down. The round keeps the instant the base last fell,
	// so a hit between two of these samples still counts, and a side change reads a different base's instant
	// rather than the fall from one base's health to the other's.
	private void SampleAttack( int mine )
	{
		if ( mine is not (2 or 3) )
		{
			attackFrom = attackUntil = 0;
			return;
		}
		float hit = Round.BaseReading( mine ).LastHit;
		if ( hit == attackFrom ) return;
		attackFrom = hit;
		// A base that has taken nothing since it was re-based carries no instant, and no attack with it.
		attackUntil = hit > 0 ? hit + CalmSeconds : 0;
	}

	private bool ShopOpen()
	{
		foreach ( var store in Scene.GetAllComponents<DeadlockStore>() )
			if ( store.Active && store.CoversHud ) return true;
		return false;
	}

	private bool IdolCarried( int mine )
	{
		foreach ( var urn in Scene.GetAllComponents<DeadlockUrn>() )
			if ( urn.Active && urn.State == DeadlockUrn.Stage.Carried && urn.CarrierTeam == mine ) return true;
		return false;
	}

	private bool OnCable()
	{
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && hero.IsLocalPlayerPawn && hero.MoveState == DeadlockHero.HeroMoveState.ZipLine ) return true;
		return false;
	}

	protected override void OnDisabled()
	{
		voice?.Stop();
		voice = null;
		generated?.Stop();
		current = null;
		positions.Clear();
		unresolved.Clear();
		attackUntil = attackFrom = sampledAt = 0;
	}
}

using System;

namespace Deadlock;

internal sealed class DeadlockOccupants
{
	private readonly List<Collider> contacts = [];
	private readonly HashSet<GameObject> visitors = [];

	internal (int Team, int Count, bool Contested) Scan( ModelCollider zone, Func<GameObject, int> teamOf )
	{
		zone.GetTouching( contacts );
		foreach ( var shape in contacts )
			if ( shape.IsValid() && !shape.IsTrigger &&
				shape.GetComponentInParent<PlayerController>() is { Active: true } pc &&
				DeadlockSouls.Eligible( pc ) && pc.GetComponent<DeadlockHero>() is null )
				visitors.Add( pc.GameObject );
		contacts.Clear();
		foreach ( var hero in zone.Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.TouchesVolume( zone ) ) visitors.Add( hero.GameObject );

		int first = 0, count = 0;
		bool opposed = false;
		foreach ( var pawn in visitors )
		{
			var team = teamOf?.Invoke( pawn ) ?? 2;
			if ( team <= 0 ) continue;
			if ( first != 0 && first != team ) { opposed = true; break; }
			first = team;
			count++;
		}
		visitors.Clear();
		return opposed ? (0, 0, true) : (first, count, false);
	}
}

[Hide]
public sealed partial class DeadlockCapturePoint : Component
{
	public enum State { Waiting, Arriving, Open, Captured }
	[Property] public ModelCollider Volume { get; set; }
	[Property] public DeadlockEncounters Encounters { get; set; }
	[Property] public Vector2 Initial { get; set; }
	[Property] public Vector2 Respawn { get; set; }
	[Property] public Vector2 Players { get; set; }
	[Property] public Vector2 Seconds { get; set; }
	[Property] public float Warning { get; set; }
	[Property] public float Decay { get; set; }
	[Property] public string Arriving { get; set; }
	[Property] public string Available { get; set; }
	[Property] public string EnabledBurst { get; set; }
	[Property] public string CapturedBurst { get; set; }
	[Property] public DeadlockMapAudioSource FriendlyLoop { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Capturing { get; private set; }
	public Func<int, bool> FriendlyToListener { get; set; }
	private SoundHandle sound;
	private float nextSound;
	[Property] public string EnabledTarget { get; set; }
	[Property] public string CapturedTarget { get; set; }
	[Sync( SyncFlags.FromHost )] public State Phase { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Team { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Contested { get; private set; }

	// Practice defaults to co-op. An explicit mode resolver takes precedence.
	private DeadlockLaneRoutes matchClock;
	internal bool HoldsCamp => matchClock is { RoundLive: true } && Active && Phase == State.Open && Volume is { Active: true, IsTrigger: true };
	public Func<GameObject, int> TeamOf { get; set; }
	private Func<GameObject, int> Teams => TeamOf ?? (Scene.GetSystem<DeadlockSoulLedger>() is { InRound: true } ledger ? ledger.TeamOf : null);

	// Who the point answers to changes when a team takes it, not on every frame it is being captured.
	private bool friendlyShown;
	private float friendlyAt = float.NegativeInfinity;

	private bool Friendly()
	{
		if ( Time.Now - friendlyAt < .25f ) return friendlyShown;
		friendlyAt = Time.Now;
		friendlyShown = ResolveFriendly();
		return friendlyShown;
	}

	private bool ResolveFriendly()
	{
		if ( FriendlyToListener != null ) return FriendlyToListener( Team );
		if ( TeamOf != null ) return false;
		if ( Teams is not { } resolve ) return true;
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.IsProxy ) return resolve( hero.GameObject ) == Team;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && !pc.IsProxy ) return resolve( pc.GameObject ) == Team;
		return false;
	}
	public event Action<string, bool> SetDisabled;
	private readonly DeadlockOccupants occupants = new();
	private float wait, elapsed, burstTime;
	private State shown;
	private GameObject ambient, burst;

	protected override void OnStart()
	{
		started = Time.Now;
		if ( Networking.IsHost && Encounters is { UseCampStartTimes: true } )
			wait = MathX.Lerp( Initial.x, Initial.y, Random.Shared.NextSingle() );
	}

	internal void RestartClock( bool match )
	{
		if ( !Networking.IsHost ) return;
		matchClock = match ? GetComponentInParent<DeadlockLaneRoutes>() : null;
		Retire();
		started = Time.Now;
		wait = match || Encounters is { UseCampStartTimes: true }
			? MathX.Lerp( Initial.x, Initial.y, Random.Shared.NextSingle() ) : 0;
		Team = 0;
		Progress = elapsed = 0;
		delivered = false;
		Capturing = Contested = false;
		Phase = State.Waiting;
		if ( !string.IsNullOrEmpty( EnabledTarget ) ) SetDisabled?.Invoke( EnabledTarget, false );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( Networking.IsHost && matchClock.IsValid() && !matchClock.RoundLive )
		{
			if ( EscortTeam != 0 ) Retire();
			Capturing = Contested = false;
			Phase = State.Waiting;
			if ( shown != State.Waiting ) ClearEffects();
			return;
		}
		if ( Networking.IsHost && EscortTeam != 0 )
		{
			if ( Escort.IsValid() ) TickEscort();
			else Retire();
		}
		if ( Networking.IsHost && Phase == State.Captured ) TryDeliver();
		if ( !Volume.IsValid() || !Volume.Active || !Volume.IsTrigger )
		{
			if ( shown != State.Waiting ) ClearEffects();
			return;
		}
		if ( Networking.IsHost ) Advance();
		if ( !Active || Application.IsDedicatedServer ) return;
		if ( Capturing && Friendly() )
		{
			if ( sound is not { IsPlaying: true } && Time.Now >= nextSound )
			{
				sound = DeadlockMapAudio.PlayAt( FriendlyLoop, WorldPosition );
				nextSound = Time.Now + .5f;
			}
		}
		else if ( sound is not null )
		{
			sound.Stop();
			sound = null;
		}
		if ( burst.IsValid() && (burstTime -= Time.Delta) <= 0 ) burst.Destroy();
		if ( shown == Phase ) return;
		shown = Phase;
		if ( ambient.IsValid() ) ambient.Destroy();
		if ( burst.IsValid() ) burst.Destroy();
		if ( Phase == State.Arriving ) ambient = Play( Arriving );
		if ( Phase == State.Open ) ambient = Play( Available );
		if ( Phase is State.Open or State.Captured )
		{
			burst = Play( Phase == State.Open ? EnabledBurst : CapturedBurst );
			burstTime = 3;
		}
	}

	private void Advance()
	{
		if ( Phase != State.Open )
		{
			wait -= Time.Delta;
			if ( wait > 0 )
			{
				if ( wait <= Warning ) Phase = State.Arriving;
				return;
			}
			Team = 0;
			Progress = elapsed = 0;
			Phase = State.Open;
			if ( !string.IsNullOrEmpty( EnabledTarget ) ) SetDisabled?.Invoke( EnabledTarget, true );
			return;
		}

		elapsed += Time.Delta;
		if ( elapsed < .1f ) return;
		var dt = Math.Min( elapsed, .25f );
		elapsed = 0;
		var scan = occupants.Scan( Volume, Teams );
		Contested = scan.Contested;
		Capturing = scan.Count > 0 && (Team == 0 || Team == scan.Team);
		if ( Contested ) return;
		if ( scan.Count == 0 )
		{
			Progress = Math.Max( 0, Progress - dt * Decay );
			if ( Progress == 0 ) Team = 0;
			return;
		}
		float strength = Math.Clamp( (scan.Count - Players.x) / (Players.y - Players.x), 0, 1 );
		float change = dt / MathX.Lerp( Seconds.x, Seconds.y, strength );
		if ( Team > 0 && Team != scan.Team )
		{
			Progress = Math.Max( 0, Progress - change );
			if ( Progress == 0 ) Team = 0;
			return;
		}
		Team = scan.Team;
		Progress = Math.Min( 1, Progress + change );
		if ( Progress < 1 ) return;
		Phase = State.Captured;
		Capturing = false;
		wait = MathX.Lerp( Respawn.x, Respawn.y, Random.Shared.NextSingle() );
		// Ownership changes even if the new escort has nowhere to spawn.
		if ( EscortTeam != 0 && EscortTeam != Team ) Retire();
		delivered = false;
		Deploy();
		if ( !string.IsNullOrEmpty( CapturedTarget ) ) SetDisabled?.Invoke( CapturedTarget, false );
	}

	private GameObject Play( string path )
	{
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } particle ) return null;
		var go = new GameObject( GameObject, false, "Capture point effect" );
		go.NetworkMode = NetworkMode.Never;
		go.Components.Create<DeadlockParticleEffect>().Particle = particle;
		go.Enabled = true;
		return go;
	}

	private void ClearEffects()
	{
		sound?.Stop();
		sound = null;
		nextSound = 0;
		if ( ambient.IsValid() ) ambient.Destroy();
		if ( burst.IsValid() ) burst.Destroy();
		shown = State.Waiting;
	}

	protected override void OnDisabled()
	{
		ClearEffects();
		Retire();
	}
}

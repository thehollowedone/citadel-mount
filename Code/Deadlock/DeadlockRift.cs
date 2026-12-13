using System;

namespace Deadlock;

/// <summary>One shared, rotating contest for the authored Midtown rift locations.</summary>
[Hide]
public sealed partial class DeadlockRift : Component
{
	public enum Phase { Dormant, Warning, Countdown, Open, Won, Expired }
	[Property] public DeadlockLaneRoutes Routes { get; set; }
	[Property] public List<GameObject> Locations { get; set; } = [];
	// Mode defaults. These intervals can be overridden independently of the escort clock.
	[Property] public int First { get; set; } = 600;
	[Property] public int Interval { get; set; } = 300;
	[Property] public int Warning { get; set; } = 30;
	[Property] public int Countdown { get; set; } = 10;
	[Property] public float Radius { get; set; }
	[Property] public float Height { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float GiveUp { get; set; }
	[Property] public float Warn { get; set; }
	[Property] public float Decay { get; set; }
	[Property] public string WarningFx { get; set; }
	[Property] public string TimerFx { get; set; }
	[Property] public string SpawnFx { get; set; }
	[Property] public string ZoneFx { get; set; }
	[Property] public string BuffFx { get; set; }
	[Property] public float[] Health { get; set; } = [];
	[Property] public float[] Damage { get; set; } = [];
	[Property] public DeadlockMapAudioSource Arrival { get; set; }
	[Property] public DeadlockMapAudioSource Contest { get; set; }
	[Property] public DeadlockMapAudioSource Success { get; set; }
	[Property] public DeadlockMapAudioSource Loss { get; set; }
	[Property] public DeadlockMapAudioSource Timeout { get; set; }
	[Sync( SyncFlags.FromHost )] public Phase State { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Location { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Next { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Team { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Contested { get; private set; }
	[Sync( SyncFlags.FromHost )] public int EmpoweredTeam { get; private set; }
	private float elapsed, openTime, burstUntil;
	private int outcomeUntil, rank;
	private bool shownContest;
	private Phase shown;
	private GameObject ambient, burst;
	private SoundHandle cue;

	public string Status => State switch
	{
		Phase.Warning or Phase.Countdown => $"Rift {Location + 1} opens in {Math.Max( 0, Next - Routes.RoundSeconds )}s",
		Phase.Open => $"Rift {Location + 1}   {(Contested ? "Contested" : TeamName( Team ))}   {Progress:P0}" +
			(Routes.RoundSeconds - Next >= Warn ? "   Closing soon" : ""),
		Phase.Won => $"{TeamName( Team )} captured the rift",
		Phase.Expired => "Rift closed",
		_ => ""
	};

	private static string TeamName( int team ) => team == 2 ? "Amber" : team == 3 ? "Sapphire" : "Unclaimed";

	internal void Restart( bool match )
	{
		Clear();
		if ( !Networking.IsHost ) return;
		Next = match ? Math.Max( 0, First ) : 0;
		Location = match && Locations.Count > 0 ? Random.Shared.Next( Locations.Count ) : 0;
		State = Phase.Dormant;
		Team = EmpoweredTeam = outcomeUntil = rank = 0;
		Contested = false;
		Progress = openTime = elapsed = 0;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Routes.IsValid() || !Routes.RoundLive || Location < 0 ||
			Location >= Locations.Count || !Locations[Location].IsValid() )
		{
			if ( shown != Phase.Dormant ) Clear();
			return;
		}
		if ( Networking.IsHost ) Advance();
		if ( Application.IsDedicatedServer ) return;
		if ( burst.IsValid() && Time.Now >= burstUntil ) burst.Destroy();
		if ( shown != State )
		{
			Clear();
			shown = State;
			if ( State == Phase.Warning ) ambient = Play( Locations[Location], WarningFx );
			if ( State == Phase.Countdown ) ambient = Play( Locations[Location], TimerFx );
			if ( State == Phase.Open )
			{
				ambient = Play( Locations[Location], ZoneFx );
				burst = Play( Locations[Location], SpawnFx );
				burstUntil = Time.Now + 3;
				cue = DeadlockMapAudio.PlayAt( Arrival, Locations[Location].WorldPosition );
			}
			if ( State is Phase.Won or Phase.Expired )
			{
				var result = State == Phase.Expired ? Timeout : Team == 2 ? Success : Loss;
				cue = DeadlockMapAudio.PlayAt( result, Locations[Location].WorldPosition );
			}
		}
		if ( Contested && !shownContest ) DeadlockMapAudio.PlayAt( Contest, Locations[Location].WorldPosition );
		shownContest = Contested;
	}

	private void Advance()
	{
		int now = Routes.RoundSeconds;
		if ( State is Phase.Won or Phase.Expired )
		{
			if ( now < outcomeUntil ) return;
			State = Phase.Dormant;
			Location = (Location + 1) % Locations.Count;
			Team = 0;
			Progress = 0;
		}
		if ( now < Next )
		{
			State = Next - now <= Countdown ? Phase.Countdown : Next - now <= Warning ? Phase.Warning : Phase.Dormant;
			return;
		}
		State = Phase.Open;
		openTime = now - Next;
		if ( openTime >= GiveUp ) { Finish( false ); return; }
		elapsed += Time.Delta;
		if ( elapsed < .1f ) return;
		float step = Math.Min( elapsed, .25f );
		elapsed = 0;
		var center = Locations[Location].WorldPosition;
		int present = 0;
		void Check( Component pawn )
		{
			if ( !DeadlockSouls.Eligible( pawn ) ) return;
			var delta = pawn.WorldPosition - center;
			if ( !(MathF.Abs( delta.z ) <= Height * .5f && delta.WithZ( 0 ).LengthSquared <= Radius * Radius) ) return;
			int side = DeadlockLaneRoutes.TeamFor( pawn.GameObject );
			if ( side is 2 or 3 ) present |= 1 << side;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Check( pc );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Check( hero );
		Contested = present == 12;
		if ( Contested ) return;
		int team = present == 4 ? 2 : present == 8 ? 3 : 0;
		if ( team == 0 || (Team != 0 && Team != team) )
		{
			Progress = Math.Max( 0, Progress - step * (team == 0 ? Decay : 1 / Duration) );
			if ( Progress <= 0 ) Team = 0;
			return;
		}
		Team = team;
		Progress = Math.Min( 1, Progress + step / Duration );
		if ( Progress >= 1 ) Finish( true );
	}

	private void Finish( bool won )
	{
		State = won ? Phase.Won : Phase.Expired;
		Contested = false;
		outcomeUntil = Routes.RoundSeconds + 5;
		Next = Routes.RoundSeconds + Math.Max( 6, Interval );
		if ( won )
		{
			rank = EmpoweredTeam == Team ? Math.Min( 3, rank + 1 ) : 1;
			EmpoweredTeam = Team;
		}
		else Team = 0;
	}

	internal void Empower( MountedLaneTrooper unit, int team )
	{
		if ( !Networking.IsHost || !Active || team != EmpoweredTeam || rank <= 0 ||
			rank >= Health.Length || rank >= Damage.Length || Health[rank] is not (>= 100 and <= 300) ||
			Damage[rank] is not (>= 100 and <= 300) ) return;
		unit.Health = unit.MaxHealth *= Health[rank] * .01f;
		unit.RiftDamage = Damage[rank] * .01f;
		unit.LaneDps *= unit.RiftDamage;
		unit.ContactDamage *= unit.RiftDamage;
		Play( unit.GameObject, BuffFx );
	}

	private static GameObject Play( GameObject parent, string path )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } fx ) return null;
		var go = new GameObject( parent, false, "Rift effect" ) { NetworkMode = NetworkMode.Never };
		go.LocalPosition = Vector3.Zero;
		go.Components.Create<DeadlockParticleEffect>().Particle = fx;
		go.Enabled = true;
		return go;
	}

	private void Clear()
	{
		cue?.Stop();
		cue = null;
		if ( ambient.IsValid() ) ambient.Destroy();
		if ( burst.IsValid() ) burst.Destroy();
		ambient = burst = null;
		shown = Phase.Dormant;
		shownContest = false;
	}

	protected override void OnDisabled() => Clear();
}

using System;

namespace Deadlock;

public sealed partial class DeadlockPracticeTarget
{
	internal DeadlockLaneRoutes Match { get; private set; }

	internal void ResetObjective( DeadlockLaneRoutes match )
	{
		Match = match;
		DamageTaken = remaining = nextPulse = flash = 0;
		PhaseTwoReached = false;
		PhaseTwoBegins = 0;
		transitionStage = 0;
		if ( effigyHomeTaken && ObjectiveAmbient.IsValid() )
		{
			ObjectiveAmbient.LocalPosition = effigyHome;
			if ( PhaseTwoHealth > 0 ) ObjectiveAmbient.Enabled = true;
		}
		protectionRemaining = restRemaining = healElapsed = presenceRemaining = 0;
		displayed = -1;
		// The health growth modifier reads the health the objective enters the round with, so a
		// round re-bases it instead of growing from whatever the component loaded in free play.
		if ( match is not null ) capacityBasis = phaseTwoBasis = 0;
	}
}

public sealed partial class DeadlockLaneRoutes
{
	private enum Stage { Guardian, Walker, BaseGuardian, Shrine, Patron }
	private sealed record Objective( DeadlockPracticeTarget Target, int Team, int Lane, Stage Stage, Approach Goal )
	{
		public bool Alive => Target.IsValid() && Target.DamageTaken < Target.TotalHealth;
	}

	private readonly Dictionary<DeadlockPracticeTarget, Objective> objectives = [];
	private DeadlockOrbStation station;
	private DeadlockSoulLedger wallet;
	private Func<GameObject, int> previousTeam;
	private float hold;
	private bool latched;
	[Sync( SyncFlags.FromHost )] public bool RoundLive { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Winner { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Wave { get; private set; }
	[Sync( SyncFlags.FromHost )] public int RoundSeconds { get; private set; }
	// The team's unlocked flex slots, as the bitmask the game keeps in m_nFlexSlotsUnlocked
	// (EFlexSlot_Slot01..Slot04 = bits 1, 2, 4, 8). The round owns it because the game unlocks them
	// from objective kills, not from the clock.
	[Sync( SyncFlags.FromHost )] public int AmberFlex { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SapphireFlex { get; private set; }
	internal int FlexCount( int team ) => team == 2 ? PopCount( AmberFlex ) : team == 3 ? PopCount( SapphireFlex ) : 0;
	private static int PopCount( int mask ) => System.Numerics.BitOperations.PopCount( (uint)mask );

	// The tiers the round fields, named with the kill feed's tokens. The map's two npc_barrack_boss per
	// lane are the game's Base Guardians (targetnames rebels_watcher_*, model t3_watcher, feed token
	// Citadel_Hud_KillFeedBarracksBoss, reward key m_nBaseGuardiansGoldKill), and they stand between
	// the walkers and the shrines: the destroyable_building entry's m_BarrackBossProtection shields a
	// shrine until the guardians in front of it fall.
	private static string TokenName( Stage stage ) => stage switch
	{
		Stage.Guardian => "Guardian",
		Stage.Walker => "Walker",
		Stage.BaseGuardian => "Base Guardians",
		Stage.Shrine => "Shrine",
		Stage.Patron => "Patron",
		_ => null,
	};

	// The map's own lane names, from the cable and minimap art: Yellow is the left lane, Blue the
	// middle, Purple the right.
	internal static string LaneName( int lane ) => lane == 1 ? "Yellow" : lane == 4 ? "Blue" : lane == 6 ? "Purple" : $"lane {lane}";

	internal static string TeamName( int team ) => team == 2 ? "Amber" : team == 3 ? "Sapphire" : $"team {team}";

	/// <summary>The side a pawn with no team of its own plays on: every sandbox player's pawn.</summary>
	public const int SandboxTeam = 2;

	// The game grants a flex slot per enemy tier-2 kill, and which slot it is comes from the victim
	// team's remaining live objectives: 2 left opens Slot02, 1 opens Slot03 and none opens Slot04.
	// Slot01 is never written by any server path outside the debug command, so the mount opens it with
	// the round, and the count above then walks 2, 3, 4 as three lanes fall.
	private void FlexSlotDown( Objective walker )
	{
		int mine = 5 - walker.Team;
		int remaining = objectives.Values.Count( o => o.Team == walker.Team && o.Stage == Stage.Walker && o.Alive );
		int slot = 4 - Math.Clamp( remaining, 0, 3 );
		if ( slot is < 2 or > 4 ) return;
		int bit = 1 << (slot - 1);
		if ( mine == 2 ) AmberFlex |= bit;
		else if ( mine == 3 ) SapphireFlex |= bit;
		else return;
		// Citadel_FlexSlot_Title: the team's own slot opening is announced, the enemy's is not.
		if ( mine == ListenerTeam() ) Announce( Banner.FlexSlot, (slot << 4) | mine );
	}
	private double elapsedRound;
	[Sync( SyncFlags.FromHost )] public string RoundStatus { get; private set; }
	// Objective-down music stingers: the high byte is a serial (a change means a fresh kill),
	// then the taking team and the Stage that fell, so clients resolve their own side's cue.
	[Sync( SyncFlags.FromHost )] public int Stinger { get; private set; }
	// CitadelHudGameAnnouncements draws one centre banner per event; the round publishes a serial so
	// every client resolves the same event once and writes its own text. The detail byte carries the
	// event's team in its low two bits (and the flex slot in bits 4-7).
	public enum Banner { None, Midboss, Rejuvenation, FlexSlot, UrnCarried, UrnDelivered }
	[Sync( SyncFlags.FromHost )] public int Announcement { get; private set; }
	private int bannerSerial;

	internal void Announce( Banner kind, int detail = 0 )
	{
		if ( !Networking.IsHost || kind == Banner.None ) return;
		Announcement = ((++bannerSerial) << 16) | ((detail & 0xFF) << 8) | ((int)kind & 0xFF);
	}

	// The scoreboard's sheet, one line per hero: the columns the game's top bar shows. Souls, net
	// worth and the item list live only on the host, so the round publishes them with the counters.
	[Sync( SyncFlags.FromHost )] public NetList<string> HudSheet { get; private set; } = new();

	// The keys of the game's own player stat table (stats/tracked_stats_player), in its id order. The sheet
	// publishes the ones the mount can source under these names, so the scoreboard reads the table's
	// vocabulary rather than a list written beside it.
	[Property] public string[] TrackedStats { get; set; } = [];
	private float nextSheet;
	private string sheetKey;

	private float refresh;
	private static readonly int[] MatchLanes = [1, 4, 6];

	// citadel_trooper_laning_gold_rules_end_time = 8 minutes: the round's lane phase ends here, and the
	// HUD's phase label reads it. Nothing behind it moves a trooper's pay. The pair of convars that name
	// a laning ratio and a post-laning one, citadel_trooper_instant_gold_ratio_laning and
	// …_postlaning, both register 0.5, and the deny convars
	// (citadel_deny_denier_percentage = 1, citadel_deny_denied_percentage = 0, citadel_deny_orb_scale = 1)
	// carry no clock at all. So one ratio stands for both halves of the round and no switch selects
	// between two equal numbers.
	private const int LaningGoldRulesEndSeconds = 8 * 60;
	// The share of a trooper's reward paid at the kill, with the rest left in the orb for the lane to
	// secure or deny.
	private const float InstantGoldRatio = .5f;
	internal bool LaningGoldRules => RoundSeconds < LaningGoldRulesEndSeconds;
	[Property] public int GuardianSouls { get; set; }
	[Property] public int TrooperSouls { get; set; } = 1;
	// citadel_trooper_gold_reward_bonus_per_minute: percent of the reward added per whole minute.
	[Property] public float TrooperSoulsGrowth { get; set; }
	/// <summary>A trooper's reward at the round clock's current minute.</summary>
	internal int TrooperReward
	{
		get
		{
			float growth = Math.Clamp( TrooperSoulsGrowth, 0, 100 );
			return (int)Math.Clamp( MathF.Round( TrooperSouls * (1 + RoundSeconds / 60 * growth * .01f) ), 1f, 10000f );
		}
	}
	[Property] public int WalkerSouls { get; set; }
	// m_nBaseGuardiansGoldKill: what the game pays for one base guardian, 1000 souls.
	[Property] public int WatcherSouls { get; set; }
	[Property] public int ShrineSouls { get; set; }
	[Property] public int NearShare { get; set; }
	[Property] public float SiegeStart { get; set; }
	[Property] public float SiegeEnd { get; set; }
	[Property] public float SiegeBonus { get; set; }
	internal float SiegeMultiplier => SiegeEnd > SiegeStart && SiegeBonus is > 0 and <= 100
		? 1 + Math.Clamp( (RoundSeconds - SiegeStart) / (SiegeEnd - SiegeStart), 0, 1 ) * SiegeBonus * .01f : 1;
	// npc_units declares no health growth for any trooper (m_flDPSPctGrowthPerMinute is damage, and each
	// trooper reads its own), so health stays flat until the game's late health step, which is a convar
	// with no data behind it. The knob below exists for tuning and defaults to what the data says.
	[Property] public float TrooperHealthGrowth { get; set; }
	internal float WaveHealth => TrooperHealthGrowth is > 0 and <= 100
		? 1 + MathF.Min( 100, RoundSeconds / 60f * TrooperHealthGrowth ) * .01f : 1;

	// The game's wave cadence, from the citadel_trooper_spawn_* convars: the wait before the first
	// wave, the early interval, then 25 s from the late gate and 20 s from the very-late gate (both
	// in minutes). The spread is the gap between troopers inside one wave.
	[Property] public float WaveInitial { get; set; } = 16;
	[Property] public float WaveIntervalEarly { get; set; } = 30;
	[Property] public float WaveIntervalLate { get; set; } = 25;
	[Property] public float WaveIntervalVeryLate { get; set; } = 20;
	[Property] public float WaveLateMinute { get; set; } = 20;
	[Property] public float WaveVeryLateMinute { get; set; } = 35;
	[Property] public float WaveSpread { get; set; } = .4f;
	internal WaveCadence Cadence => new( WaveInitial, WaveIntervalEarly, WaveLateMinute * 60,
		WaveIntervalLate, WaveVeryLateMinute * 60, WaveIntervalVeryLate );

	// Every wave is placed on the round clock instead of being counted up tick by tick, so the
	// number the clock yields is the same on every machine and at any frame rate.
	internal readonly record struct WaveCadence( float Initial, float Early, float LateGate, float Late, float VeryLateGate, float VeryLate )
	{
		// A missing or nonsense interval keeps the mount's own 30 s cadence, and a missing
		// first-wave wait keeps the game's 16 s one.
		private static float Step( float value ) => value is > 0 and <= 600 ? value : 30;
		private static float Wait( float value ) => value is >= 0 and <= 600 ? value : 16;

		// Departures at from + k*step that land strictly before the gate.
		private static int Waves( float from, float gate, float step ) =>
			gate > from ? (int)MathF.Ceiling( (gate - from) / step - .001f ) : 0;

		private static int Index( float from, float seconds, float step ) =>
			(int)MathF.Floor( (seconds - from) / step + .001f );

		public int At( float seconds )
		{
			// Wave one is the round's opening muster, and citadel_trooper_spawn_initial (16 s) is the
			// wait before it: the game's own clock takes its first wave that far into the match, so
			// the muster holds at its base anchors until then and every later wave counts from it.
			if ( !(seconds >= 0) ) return 0;
			float initial = Wait( Initial );
			if ( seconds < initial ) return 0;
			float early = Step( Early ), late = Step( Late ), veryLate = Step( VeryLate );
			float lateGate = MathF.Max( initial, LateGate ), veryLateGate = MathF.Max( lateGate, VeryLateGate );
			int earlyWaves = Waves( initial, lateGate, early );
			float lateStart = initial + earlyWaves * early;
			int lateWaves = Waves( lateStart, veryLateGate, late );
			float veryLateStart = lateStart + lateWaves * late;
			if ( seconds < lateStart ) return 1 + Index( initial, seconds, early );
			if ( seconds < veryLateStart ) return earlyWaves + 1 + Index( lateStart, seconds, late );
			return earlyWaves + lateWaves + 1 + Index( veryLateStart, seconds, veryLate );
		}
	}

	// Every refusal names the gate it missed and what the gate expected against what the map holds,
	// in one log line and in the same line on the round HUD's status text: a host that holds the
	// match keys and gets nothing reads the reason instead of guessing at a silent false.
	private bool Refuse( string reason )
	{
		string line = $"Match start refused: {reason}.";
		// The status text is host-owned state; the log carries the reason on every machine.
		if ( Networking.IsHost ) RoundStatus = line;
		Log.Warning( line );
		return false;
	}

	public bool StartMatch()
	{
		if ( !Networking.IsHost ) return Refuse( "the match starts on the host, and this machine is a client" );
		if ( Scene.IsEditor ) return Refuse( "the match runs in play, not in the editor" );
		if ( !Active ) return Refuse( "this route network is disabled" );
		if ( RoundLive ) return Refuse( "the round is already live" );
		if ( Tracks.Count != 12 ) return Refuse( $"12 tracks (three lanes, four slots), and the network holds {Tracks.Count}" );
		if ( Departures.Count != 24 ) return Refuse( $"24 departures (12 slots, two teams), and the list holds {Departures.Count}" );
		var found = new List<Objective>();
		foreach ( var target in GetComponentsInChildren<DeadlockPracticeTarget>( true ) )
		{
			var e = target.GetComponent<DeadlockEntity>();
			Stage? stage = e.IsValid() ? e.Classname switch
			{
				"info_super_trooper_spawn" => Stage.Guardian,
				"npc_boss_tier2" => Stage.Walker,
				"npc_barrack_boss" => Stage.BaseGuardian,
				"destroyable_building" => Stage.Shrine,
				"npc_boss_tier3" => Stage.Patron,
				_ => null
			} : null;
			if ( stage is null ) continue;
			string name = $"{TokenName( stage.Value )} '{e.TargetName ?? e.Classname}'";
			if ( !int.TryParse( e.Get( "teamnumber" ), out int team ) || team is not (2 or 3) )
				return Refuse( $"{name} carries teamnumber '{e.Get( "teamnumber" )}', and an objective is 2 or 3" );
			if ( !int.TryParse( e.Get( "LaneNum" ), out int lane ) )
				return Refuse( $"{name} carries LaneNum '{e.Get( "LaneNum" )}', and a round objective is on a lane" );
			if ( !target.Active ) return Refuse( $"{name} is disabled" );
			if ( !target.Body.IsValid() || !target.Hull.IsValid() )
				return Refuse( $"{name} has no body or hull collider, so nothing can hit it" );
			if ( target.Capacity <= 0 )
				return Refuse( $"{name} has a health capacity of {target.Capacity}, so it enters the round already down" );
			var goal = stage == Stage.Shrine ? Approaches.FirstOrDefault( p => p.Target == target ) :
				new Approach { Target = target, Team = team, Points = [WorldTransform.PointToLocal( target.WorldPosition )] };
			if ( goal is null )
				return Refuse( $"{name} has no matching approach, so no trooper can walk to it" );
			if ( stage == Stage.Patron && !target.Shield.IsValid() )
				return Refuse( $"{name} has no shield, so it never opens the second phase" );
			if ( stage == Stage.Patron && target.PhaseTwoHealth <= 0 )
				return Refuse( $"{name} has phase-two health {target.PhaseTwoHealth}, so the second phase has no pool" );
			found.Add( new( target, team, lane, stage.Value, goal ) );
		}
		foreach ( int team in new[]{ 2, 3 } )
		{
			int patrons = found.Count( o => o.Team == team && o.Stage == Stage.Patron );
			if ( patrons != 1 ) return Refuse( $"team {TeamName( team )} fields {patrons} patrons, and a round has one" );
			foreach ( int lane in MatchLanes )
			{
				int Count( Stage stage ) => found.Count( o => o.Team == team && o.Lane == lane && o.Stage == stage );
				int shrines = lane == 4 ? 0 : 1;
				int guardian = Count( Stage.Guardian ), walker = Count( Stage.Walker ), baseGuardian = Count( Stage.BaseGuardian );
				if ( guardian != 1 || walker != 1 || baseGuardian != 2 || Count( Stage.Shrine ) != shrines )
					return Refuse( $"team {TeamName( team )} {LaneName( lane )} fields {guardian} guardians, {walker} walkers, " +
						$"{baseGuardian} base guardians and {Count( Stage.Shrine )} shrines, and the lane shape is 1, 1, 2, {shrines}" );
			}
		}
		if ( found.Count != 30 ) return Refuse( $"the map fields {found.Count} round objectives, and a round has 30" );
		var orb = GetComponentsInChildren<DeadlockOrbStation>().FirstOrDefault( s => s.Active );
		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		if ( !orb.IsValid() ) return Refuse( "no live orb station under this network, so kills would leave no souls" );
		if ( ledger == null ) return Refuse( "the scene has no soul ledger to keep the round's souls in" );
		if ( ledger.InRound && wallet != ledger ) return Refuse( "the soul ledger is already keeping another round" );
		EndMatch();
		ClearUnits();
		ReportTrackedStats();
		foreach ( var o in found )
		{
			objectives.Add( o.Target, o );
			o.Target.ResetObjective( this );
		}
		baseObjectives = objectives.Values.Where( o => o.Stage is Stage.Shrine or Stage.Patron ).ToArray();
		baseStructures = new DeadlockBaseStructure[baseObjectives.Length];
		baseHealth.Reset();
		station = orb;
		wallet = ledger;
		wallet.BeginRound();
		previousTeam = wallet.TeamOf;
		wallet.TeamOf = TeamFor;
		wallet.FlexSlotsFor = player => FlexCount( TeamFor( player ) );
		AmberFlex = SapphireFlex = 1;
		RoundLive = true;
		elapsedRound = 0;
		ResetTimers( true );
		refresh = 0;
		BeginIntro();
		return true;
	}

	internal static int TeamFor( GameObject actor )
	{
		if ( !actor.IsValid() ) return 0;
		// includeDisabled: the muster hold and cable ride disable every trooper component, and
		// damage sourced while suspended still carries its map team.
		if ( actor.GetComponentInParent<MountedLaneTrooper>( true ) is { } unit )
			return unit.MapTeam;
		if ( actor.GetComponentInParent<DeadlockHero>() is { } hero ) return hero.SpawnTeam;
		return actor.GetComponentInParent<PlayerController>().IsValid() ? SandboxTeam : 0;
	}

	/// <summary>
	/// Whether <paramref name="target"/> stands against the side <paramref name="caster"/> is on. A body the map does
	/// not place reads no team and answers as an enemy of any side, which is what keeps the hideout's practice target
	/// a target; a caster with no team of its own has no side to oppose and no enemies. Both arguments go through
	/// <see cref="TeamFor"/>, so the answer holds in free play where no round has installed teams on the ledger.
	/// </summary>
	internal static bool Hostile( GameObject caster, GameObject target )
	{
		int mine = TeamFor( caster );
		if ( mine is not (2 or 3) ) return false;
		int theirs = TeamFor( target );
		return theirs is not (2 or 3) || theirs != mine;
	}

	private bool Open( Objective o )
	{
		bool Up( Stage stage, int lane )
		{
			foreach ( var x in objectives.Values )
				if ( x.Team == o.Team && x.Stage == stage && x.Lane == lane && x.Alive ) return true;
			return false;
		}
		return o.Stage switch
		{
			Stage.Guardian => true,
			Stage.Walker => !Up( Stage.Guardian, o.Lane ),
			Stage.BaseGuardian => !Up( Stage.Walker, o.Lane ),
			Stage.Shrine => !Up( Stage.BaseGuardian, o.Lane ) || !Up( Stage.BaseGuardian, 4 ),
			Stage.Patron => !Up( Stage.Shrine, 1 ) && !Up( Stage.Shrine, 6 ),
			_ => false
		};
	}

	internal bool AllowsHit( DeadlockPracticeTarget target, GameObject actor ) =>
		RoundLive && objectives.TryGetValue( target, out var o ) && TeamFor( actor ) == 5 - o.Team && Open( o );

	// trooper_base.m_ShrinesDownBuffModifier: a team that has lost one of its shrines fields
	// super troopers.
	internal bool ShrineDown( int team ) =>
		objectives.Values.Any( o => o.Team == team && o.Stage == Stage.Shrine && !o.Alive );

	// npc_boss_tier2's m_EmpoweredModifierLevel1/2: the walkers of a team grow a level for each of the
	// opposing team's shrines that has fallen, two levels at most.
	internal int EmpoweredLevel( int team )
	{
		int level = 0;
		foreach ( var o in objectives.Values )
			if ( o.Team == 5 - team && o.Stage == Stage.Shrine && !o.Alive ) level++;
		return Math.Min( level, 2 );
	}

	internal void ObjectiveDown( DeadlockPracticeTarget target )
	{
		refresh = 0;
		if ( !Networking.IsHost || !RoundLive || !objectives.TryGetValue( target, out var o ) || o.Alive ) return;
		// Every objective the round fields reaches the feed, named with the game's kill feed token for
		// its tier (Citadel_Hud_KillFeedGuardian/Walker/BarracksBoss/ShieldName/Titan).
		DeadlockHudFeed.ObjectiveDown( TokenName( o.Stage ), o.Team, o.Lane, Time.Now );
		if ( o.Stage != Stage.Patron )
		{
			// The music file names a stinger for tier and shrine kills only; Base Guardians get the
			// zipline announcement instead. The patron kill is the round end, which has its own music.
			if ( StingerEvents[(int)o.Stage] is { Length: > 0 } )
				Stinger = ((++stingerSerial) << 8) | ((5 - o.Team) << 3) | (int)o.Stage;
			if ( o.Stage is Stage.Guardian or Stage.Walker or Stage.BaseGuardian && GetComponent<DeadlockZiplines>() is { } rails )
			{
				// The cable node's guard_boss_name is the map's own name for the boss holding it, and every
				// guarded objective carries that name in BossName, so read the key the cable reads. A targetname
				// is the map's placement name, prefixed with [PR#] and not guaranteed to match a node's guard.
				static string GuardName( Objective objective )
				{
					var entity = objective.Target.GetComponent<DeadlockEntity>();
					if ( entity.Get( "BossName" ) is { Length: > 0 } guard ) return guard;
					var name = entity.TargetName;
					return name?.StartsWith( "[PR#]", StringComparison.Ordinal ) == true ? name[5..] : name;
				}
				rails.GuardDown( o.Lane, o.Team, GuardName( o ), name => objectives.Values.Any( x =>
					x.Lane == o.Lane && x.Team == o.Team && x.Alive && GuardName( x ) == name ) );
			}
			var reward = o.Stage switch
			{
				Stage.Guardian => GuardianSouls,
				Stage.Walker => WalkerSouls,
				Stage.BaseGuardian => WatcherSouls,
				Stage.Shrine => ShrineSouls,
				_ => 0
			};
			wallet.AwardObjective( 5 - o.Team, reward, target.WorldPosition, NearShare );
			if ( o.Stage == Stage.Walker ) FlexSlotDown( o );
			// The losing team's troopers grow into super troopers, the ones in the field too.
			if ( o.Stage == Stage.Shrine ) PromoteSuperTroopers( o.Team );
			return;
		}
		Winner = 5 - o.Team;
		RoundLive = false;
		foreach ( var bridge in GetComponentsInChildren<DeadlockBridge>() ) bridge.RestartClock( finished: true );
		GetComponent<DeadlockEncounters>()?.RefreshCampRewards( this, reset: true );
		// The round is over. Return the cables to free practice instead of the round's owned stretches.
		GetComponent<DeadlockZiplines>()?.ResetControl( false );
		RoundStatus = Winner == 2 ? "Amber wins" : "Sapphire wins";
	}

	internal Approach RoundGoal( MountedLaneTrooper unit )
	{
		if ( !RoundLive || unit.LaneIndex < 0 || unit.LaneIndex >= Tracks.Count ) return null;
		var track = Tracks[unit.LaneIndex];
		int side = track.Lane == 4 ? (track.Slot < 2 ? 1 : 6) : track.Lane;
		Approach best = null;
		float nearest = float.MaxValue;
		foreach ( var o in objectives.Values )
		{
			if ( o.Team == unit.LaneTeam ) continue;
			if ( o.Stage == Stage.Shrine ? o.Lane != side : o.Stage != Stage.Patron && o.Lane != track.Lane ) continue;
			if ( !o.Alive || !o.Target.Active ) continue;
			float d = unit.WorldPosition.DistanceSquared( o.Target.WorldPosition );
			if ( d >= nearest || d > (o.Stage == Stage.Patron ? 2700 * 2700 : 1250 * 1250) || !Open( o ) ) continue;
			if ( o.Stage == Stage.Shrine && FindShrine( unit ) != o.Goal ) continue;
			nearest = d;
			best = o.Goal;
		}
		return best;
	}

	internal bool CanAttackFrom( MountedLaneTrooper unit, Approach path, Vector3 position )
	{
		if ( !path.Target.IsValid() || !objectives.TryGetValue( path.Target, out var o ) ||
			o.Goal != path || !o.Alive || !AllowsHit( o.Target, unit.GameObject ) ) return false;
		if ( o.Stage == Stage.Shrine ) return FindShrineAt( unit, position ) == path;
		if ( o.Target.ShieldActive && o.Target.Shield.FindClosestPoint( position ).DistanceSquared( position ) >= .01f ) return false;
		float range = unit.Against( o.Target )?.Range ?? unit.ShrineRange;
		return position.DistanceSquared( o.Target.WorldPosition ) <= range * range;
	}

	internal void DropWaveSoul( MountedLaneTrooper unit, GameObject attacker )
	{
		int team = 5 - unit.LaneTeam;
		var owner = TeamFor( attacker ) == team && !attacker.GetComponentInParent<MountedLaneTrooper>( true ).IsValid() ? attacker : null;
		// The last hitter's instant share cannot be denied; the rest is what the lane fights over, so a
		// trooper nobody last-hits drops its whole reward as an orb.
		int souls = TrooperReward;
		int instant = owner.IsValid() ? (int)MathF.Round( souls * InstantGoldRatio ) : 0;
		if ( instant > 0 ) wallet.Award( owner, team, instant );
		if ( souls - instant > 0 )
			DeadlockSouls.LaunchLane( station, unit.WorldPosition, unit.WorldRotation.Right, team, souls - instant, owner );
	}

	public void EndMatch()
	{
		if ( !Networking.IsHost || objectives.Count == 0 ) return;
		RoundLive = false;
		foreach ( var o in objectives.Values ) if ( o.Target.IsValid() ) o.Target.ResetObjective( null );
		objectives.Clear();
		wallet.EndRound();
		if ( wallet.TeamOf == TeamFor ) wallet.TeamOf = previousTeam;
		wallet.FlexSlotsFor = null;
		previousTeam = null;
		wallet = null;
		station = null;
		ClearUnits();
		Wave = Winner = RoundSeconds = AmberFlex = SapphireFlex = 0;
		ResetTimers( false );
		RoundStatus = null;
	}

	private DeadlockMidboss pit;
	private DeadlockUrn urn;
	private float nextPitLookup;

	private bool pitWaiting;
	private int pitAmber, pitSapphire;
	private DeadlockUrn.Stage urnStage;

	// The centre banners the round's own clock fires: the midboss waking, the rejuv its corpse leaves
	// with the team that claimed it (Citadel_HUD_RejuvCaptured) and the urn's two moments.
	private void WatchEvents()
	{
		if ( pit.IsValid() )
		{
			if ( pit.Waiting != pitWaiting )
			{
				if ( !pit.Waiting ) Announce( Banner.Midboss );
				pitWaiting = pit.Waiting;
			}
			if ( pit.AmberStacks > pitAmber )
			{
				DeadlockHudFeed.NeutralDown( "MidBoss", 2, Time.Now );
				Announce( Banner.Rejuvenation, 2 );
			}
			if ( pit.SapphireStacks > pitSapphire )
			{
				DeadlockHudFeed.NeutralDown( "MidBoss", 3, Time.Now );
				Announce( Banner.Rejuvenation, 3 );
			}
			pitAmber = pit.AmberStacks;
			pitSapphire = pit.SapphireStacks;
		}
		if ( urn.IsValid() && urn.State != urnStage )
		{
			if ( urn.State == DeadlockUrn.Stage.Carried ) Announce( Banner.UrnCarried, urn.CarrierTeam );
			else if ( urn.State == DeadlockUrn.Stage.Delivered ) Announce( Banner.UrnDelivered, urn.CarrierTeam );
			urnStage = urn.State;
		}
	}

	// The scoreboard sheet: the host's wallet and item rows, one line per hero, refreshed when a
	// number moves. Kills, deaths and assists ride DeadlockHudFeedSync; souls, the stat pairs and the
	// item list exist only here. The pairs are the tracked-stat keys the mount can measure — net worth
	// and objective damage are two of the game's player stats — so the scoreboard's columns come from
	// stats/tracked_stats_player's own names.
	private void PublishSheet()
	{
		if ( !Networking.IsHost || Time.Now < nextSheet ) return;
		nextSheet = Time.Now + .5f;
		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		var store = Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active );
		var lines = new List<string>();
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.IsValid() || !hero.Active || hero.Data is null ) continue;
			int souls = ledger is not null ? ledger.Balance( hero.GameObject ) : 0;
			var stats = new List<string>();
			foreach ( var stat in TrackedStats )
			{
				if ( TrackedValue( hero, stat, souls, store ) is not { } value ) continue;
				stats.Add( $"{stat}={value}" );
			}
			string items = store.IsValid() ? string.Join( ',', store.Items( hero.GameObject ) ) : "";
			lines.Add( $"{hero.GameObject.Id}|{TeamFor( hero.GameObject )}|{souls}|{hero.Level}|{items}|{string.Join( ',', stats )}" );
		}
		string key = string.Join( '\n', lines );
		if ( key == sheetKey ) return;
		sheetKey = key;
		HudSheet.Clear();
		foreach ( var line in lines ) HudSheet.Add( line );
	}

	// A tracked player stat the mount has a source for, or null where the game fills the figure in the
	// Deadlock Network's post-game instead. The kill counters are the feed's, which reach every machine.
	private int? TrackedValue( DeadlockHero hero, string key, int souls, DeadlockStore store )
	{
		if ( !KnownTrackedStats.Contains( key ) ) return null;
		var (kills, deaths, assists) = DeadlockHudFeed.Score( hero.GameObject );
		return key switch
		{
			"kills" => kills,
			"deaths" => deaths,
			"assists" => assists,
			"net_worth" => souls + (store.IsValid() ? store.ItemValue( hero.GameObject ) : 0),
			"objective_damage" => (int)DeadlockHudFeed.ObjectiveDamage( hero.GameObject ),
			_ => null
		};
	}

	private static readonly HashSet<string> KnownTrackedStats = new( StringComparer.OrdinalIgnoreCase )
	{
		"kills", "deaths", "assists", "net_worth", "objective_damage"
	};

	// One line for the table's keys the mount has no figure for: the post-game scoreboard reads them from
	// the Deadlock Network's match details, which no mount can serve.
	private void ReportTrackedStats()
	{
		if ( TrackedStats.Length == 0 ) return;
		var missing = TrackedStats.Where( k => !KnownTrackedStats.Contains( k ) ).ToArray();
		Log.Info( missing.Length == 0
			? $"Tracked stats: all {TrackedStats.Length} player keys have a source."
			: $"Tracked stats: the player table names {TrackedStats.Length} keys; no source in the mount for {string.Join( ", ", missing )} (the post-game scoreboard reads them from the Deadlock Network)." );
	}

	private void ResetTimers( bool match )
	{
		pitWaiting = false;
		pitAmber = pitSapphire = 0;
		urnStage = DeadlockUrn.Stage.Waiting;
		GetComponent<DeadlockZiplines>()?.ResetControl( match );
		GetComponent<DeadlockEncounters>()?.RefreshCampRewards( this, reset: true );
		GetComponent<DeadlockRift>()?.Restart( match );
		pit = GetComponentsInChildren<DeadlockMidboss>().FirstOrDefault();
		if ( pit.IsValid() ) pit.Restart( match ? this : null );
		urn = GetComponentsInChildren<DeadlockUrn>( true ).FirstOrDefault();
		if ( !urn.IsValid() && match && Networking.IsHost ) urn = GameObject.Components.Create<DeadlockUrn>();
		if ( urn.IsValid() ) urn.Restart( this, match );
		foreach ( var bridge in GetComponentsInChildren<DeadlockBridge>() ) bridge.RestartClock();
		foreach ( var point in GetComponentsInChildren<DeadlockCapturePoint>() ) point.RestartClock( match );
	}

	private string lastStatus;
	private string[] teamLines = [];
	private int lastSecond = -1;
	private string clockText;

	// citadel_hud_top_bar's .TimeLow/.TimeCritical swap the clock's pulse keyframes on, but the
	// thresholds themselves are set by the game's scripts, which ship outside the VPK. 0 keeps the
	// pulse off; when set, the clock pulses once the round clock passes the second count.
	[Property] public float TimeLowSeconds { get; set; }
	[Property] public float TimeCriticalSeconds { get; set; }

	// The score rows' team crests, from the top bar's .team1/.team2 .TeamIcon; two fixed textures,
	// cached for the process because their paths are constants.
	static Texture teamIcon1, teamIcon2;

	Texture TeamIcon( int team )
	{
		if ( team != 2 && team != 3 ) return null;
		if ( teamIcon1 is null )
			teamIcon1 = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/core/icon_team1_psd.vtex" ), false );
		if ( teamIcon2 is null )
			teamIcon2 = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/core/icon_team2_psd.vtex" ), false );
		var icon = team == 2 ? teamIcon1 : teamIcon2;
		return icon is { IsValid: true, IsError: false } ? icon : null;
	}

	private float DrawRoundHud( CameraComponent camera, Vector2 viewport, string details )
	{
		if ( viewport.x <= 0 || viewport.y <= 0 ) return 0;
		var style = GetComponent<DeadlockEncounters>();
		// .connectedToHideout .GameClock/.TeamNetworth: the top bar collapses in the hideout.
		if ( style is { Training: true } ) return 0;
		// The stack is height-bound: the clock, the score rows, the intro card and the detail lines all scale
		// with it. A 360-tall viewport at the old .9 floor drew a 202-tall panel; the floor has to let a short
		// window shrink the bar instead of holding it at a size only a >=810-tall window can carry.
		float scale = Math.Min( viewport.x / 540f, Math.Clamp( viewport.y / 900f, .5f, 2f ) );
		float mid = viewport.x / 2, top = (style?.ClockTop ?? 8) * scale;
		float padding = (style?.ClockPadding ?? 5) * scale;
		float font = (style?.ClockFont ?? 14) * scale;
		var corners = new Vector4( (style?.ClockRadius ?? 5) * scale );
		// citadel_hud_top_bar: the clock and the score panels sit on .GameClock's #00000090, and
		// .GameTime's text is offWhite at 90/255. The intro card and details keep their own fill.
		var paper = new Color( .953f, .941f, .906f );
		var clockTextColor = DeadlockHudStyle.OffWhite.WithAlpha( 144f / 255f );
		var background = style?.HintBackground ?? new Color( 0, 0, 0, .8f );
		var plate = style?.ClockBackground ?? DeadlockHudStyle.ClockBackground;
		TextRendering.Scope Fit( string text, float size, Color? tint = null )
		{
			var color = tint ?? paper;
			var scope = new TextRendering.Scope( text, color, size, "Inter", 600 );
			float width = scope.Measure().x;
			float available = viewport.x - 8 * padding;
			return width > available && available > 0
				? new TextRendering.Scope( text, color, size * available / width, "Inter", 600 ) : scope;
		}
		void Panel( TextRendering.Scope label, Vector2 center, Vector2 size, Color fill )
		{
			var canvas = camera.Hud;
			canvas.DrawRect( new Rect( center - size * .5f, size ), fill, corners );
			canvas.DrawText( label, center, TextFlag.Center );
		}
		if ( !RoundLive )
		{
			if ( string.IsNullOrEmpty( RoundStatus ) ) return 0;
			var winner = Fit( RoundStatus, font * 1.35f, clockTextColor );
			var size = winner.Measure() + new Vector2( 6, 2 ) * padding;
			Panel( winner, new Vector2( mid, top + size.y / 2 ), size, plate );
			return top + size.y;
		}
		if ( lastSecond != RoundSeconds )
		{
			lastSecond = RoundSeconds;
			clockText = $"{lastSecond / 60:00}:{lastSecond % 60:00}";
		}
		var clock = Fit( clockText, font, clockTextColor );
		// .GameTime adds its own padding 2px 10px and margin-top 1px inside the clock's padding 5.
		float w = Math.Max( clock.Measure().x, (style?.ClockWidth ?? 80) * scale ) + 2 * padding + 20 * scale;
		float h = Math.Max( clock.Measure().y, (style?.ClockHeight ?? 20) * scale ) + 2 * padding + 5 * scale;
		float row = top + h / 2;
		// The authored TimeLow/TimeCritical pulses: 1.5s between #00000090 and #ebc93490, 1s between
		// #6b0b0b90 and #ff0f0f90 with the panel scaling to 1.2 at the peak.
		float lowWave = TimeLowSeconds > 0 && RoundSeconds >= TimeLowSeconds ? TriangleWave( Time.Now / 1.5f ) : 0;
		float criticalWave = TimeCriticalSeconds > 0 && RoundSeconds >= TimeCriticalSeconds ? TriangleWave( Time.Now / 1f ) : 0;
		var clockFill = criticalWave > lowWave
			? Color.Lerp( DeadlockHudStyle.TimeCriticalFrom, DeadlockHudStyle.TimeCriticalPulse, criticalWave )
			: lowWave > 0 ? Color.Lerp( DeadlockHudStyle.ClockBackground, DeadlockHudStyle.TimeLowPulse, lowWave )
			: style?.ClockBackground ?? DeadlockHudStyle.ClockBackground;
		if ( criticalWave > 0 )
		{
			float grow = 1 + .2f * criticalWave;
			w *= grow;
			h *= grow;
		}
		Panel( clock, new Vector2( mid, row ), new Vector2( w, h ), clockFill );
		top += h + padding;
		if ( lastStatus != RoundStatus )
		{
			lastStatus = RoundStatus;
			teamLines = RoundStatus?.Split( '\n' ) ?? [];
		}
		if ( teamLines.Length == 2 )
		{
			// The game's score rows carry each team's crest (.TeamIcon 30x26) and its wash
			// (unit_status_v2's Team1Color/Team2Color); the mount's rows carry lane state text.
			var tints = new[] { DeadlockHudStyle.Team1, DeadlockHudStyle.Team2 };
			var icons = new[] { TeamIcon( 2 ), TeamIcon( 3 ) };
			float plateWidth = 0, plateHeight = 0;
			for ( int side = 0; side < 2; side++ )
			{
				var line = Fit( teamLines[side], font );
				plateWidth = MathF.Max( plateWidth, line.Measure().x + 4 * padding + (icons[side] is not null ? 34 * scale : 0) );
				plateHeight = MathF.Max( plateHeight, line.Measure().y + 2 * padding );
			}
			if ( 2 * plateWidth + w + 4 * padding <= viewport.x )
			{
				float shift = (w + plateWidth) / 2 + padding;
				for ( int side = 0; side < 2; side++ )
				{
					var center = new Vector2( mid + (side == 0 ? -shift : shift), row );
					Panel( Fit( teamLines[side], font, tints[side] ), center, new Vector2( plateWidth, plateHeight ), plate );
					if ( icons[side] is not null )
					{
						var canvas = camera.Hud;
						canvas.DrawTexture( icons[side], new Rect( center.x - plateWidth * .5f + 4 * scale,
							row - 13 * scale, 30 * scale, 26 * scale ), tints[side] );
					}
				}
			}
			else
			{
				var stacked = Fit( RoundStatus, font, clockTextColor );
				float height = stacked.Measure().y + 2 * padding;
				Panel( stacked, new Vector2( mid, top + height / 2 ), new Vector2( plateWidth, height ), plate );
				top += height + padding;
			}
		}
		if ( IntroActive )
		{
			if ( introTeam is not (2 or 3) ) ResolveIntroTeam();
			if ( introTeam is 2 or 3 )
			{
				// The reveal card focuses the opening on the listener's own patron,
				// tinted like the lane contact markers for that side.
				var tint = introTeam == 2 ? new Color( 1f, .65f, .25f ) : new Color( .3f, .8f, 1f );
				var heading = new TextRendering.Scope( introTeam == 2 ? "Amber Patron" : "Sapphire Patron", tint, font * 1.6f, "Inter", 600 );
				var sub = Fit( IntroPhase == 2 ? "Dividing into the lanes" : "Muster at your base", font );
				float width = Math.Max( heading.Measure().x, sub.Measure().x ) + 6 * padding;
				float height = heading.Measure().y + sub.Measure().y + 3 * padding;
				var canvas = camera.Hud;
				canvas.DrawRect( new Rect( new Vector2( mid - width * .5f, top ), new Vector2( width, height ) ), background, corners );
				canvas.DrawText( heading, new Vector2( mid, top + padding + heading.Measure().y * .5f ), TextFlag.Center );
				canvas.DrawText( sub, new Vector2( mid, top + 2 * padding + heading.Measure().y + sub.Measure().y * .5f ), TextFlag.Center );
				top += height + padding;
			}
		}
		if ( string.IsNullOrEmpty( details ) ) return top;
		var info = Fit( details, font );
		var box = info.Measure() + new Vector2( 4, 2 ) * padding;
		Panel( info, new Vector2( mid, top + box.y / 2 ), box, background );
		return top + box.y;
	}

	// citadel_hud_match_end's patron crests, cached for the process: #patron_logo's team1/team2 art.
	static Texture patron1, patron2;

	Texture PatronLogo( int team )
	{
		if ( team is not (2 or 3) ) return null;
		if ( patron1 is null )
		{
			patron1 = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/objectives/team1_patron_logo_psd.vtex" ), false );
			patron2 = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/objectives/team2_patron_logo_psd.vtex" ), false );
		}
		var logo = team == 2 ? patron1 : patron2;
		return logo is { IsValid: true, IsError: false } ? logo : null;
	}

	// The match end plate: .MatchComplete washes the whole screen white at half opacity in the
	// winner's colour, and #912422 when the local side lost. .OutcomeLabel sets the word at 200px
	// white on a 20px shadow, .TeamName letter-spaced beneath it and #patron_logo at 570x170 and
	// half opacity.
	private float DrawMatchEnd( CameraComponent camera, Vector2 viewport )
	{
		float k = MathF.Min( viewport.x / 1920f, viewport.y / 1080f );
		if ( k <= 0 ) return 0;
		var hud = camera.Hud;
		int mine = ListenerTeam();
		bool known = mine is 2 or 3;
		var wash = !known || mine == Winner
			? Winner == 2 ? DeadlockHudStyle.Team1 : DeadlockHudStyle.Team2
			: new Color( 145f / 255f, 36f / 255f, 34f / 255f );
		hud.DrawRect( new Rect( 0, 0, viewport.x, viewport.y ), wash.WithAlpha( .5f ) );
		hud.DrawRect( new Rect( 0, 0, viewport.x, viewport.y ), DeadlockHudStyle.OffBlack.WithAlpha( .45f ) );

		float mid = viewport.x * .5f;
		// Citadel_GameOver_Victory / Citadel_GameOver_Defeat are the plate's two words. A listener whose
		// side nothing resolves is told the match is over rather than handed one of them: the winner is
		// still named beneath, but which side this player fought for is not something to guess.
		string outcome = !known ? "Match over" : mine != Winner ? "Defeat" : "Victory";
		var label = new TextRendering.Scope( outcome, DeadlockHudStyle.OffWhite, 200 * k, "Inter", 800 );
		float labelWidth = label.Measure().x;
		float y = viewport.y * .5f - 170 * k;
		hud.DrawText( label, new Rect( mid - labelWidth * .5f, y, labelWidth, 210 * k ), TextFlag.Left );

		// Citadel_Team1_Name / Citadel_Team2_Name: the patrons the sides fight for.
		var team = new TextRendering.Scope( Winner == 2 ? "The Hidden King" : "The Archmother",
			Winner == 2 ? DeadlockHudStyle.Team1 : DeadlockHudStyle.Team2, 34 * k, "Inter", 700 );
		float teamWidth = team.Measure().x;
		hud.DrawText( team, new Rect( mid - teamWidth * .5f, y + 200 * k, teamWidth, 44 * k ), TextFlag.Left );

		if ( PatronLogo( Winner ) is { } logo )
			hud.DrawTexture( logo, new Rect( mid - 285 * k, y + 250 * k, 570 * k, 170 * k ), DeadlockHudStyle.OffWhite.WithAlpha( .5f ) );
		return y + 250 * k + 170 * k;
	}

	// The pulse keyframes' 0->peak->0 loop, as a 0..1 triangle.
	private static float TriangleWave( float t )
	{
		t -= MathF.Truncate( t );
		return t < .5f ? t * 2 : (1 - t) * 2;
	}

	private void UpdateMatch()
	{
		// The shape gates belong to StartMatch, which names the one that failed. Returning here on a
		// wrong departure count would swallow the host's hold before it ever reached them.
		if ( Scene.IsEditor ) return;
		UpdateRoundAudio();
		SampleBaseHealth( Time.Now );
		bool drawing = !Application.IsDedicatedServer && Scene.Camera.IsValid();
		// The store covers the HUD, not the result: a win that lands with the shop open still ends the round on
		// screen, the way the game draws its match-end plate over an open shop.
		bool plate = !RoundLive && Winner != 0;
		if ( drawing && plate ) DrawMatchEnd( Scene.Camera, new Vector2( Screen.Width, Screen.Height ) );
		if ( drawing && GetComponent<DeadlockStore>()?.CoversHud != true )
		{
			bool pressed = Networking.IsHost && Input.Down( "Use" ) && Input.Down( "Reload" );
			if ( !pressed ) { latched = false; hold = 0; }
			else if ( !latched && (hold += Time.Delta) >= 2 )
			{
				latched = true;
				// A held muster turns the stop shortcut into a skip; the next
				// hold still stops the round it just revealed.
				if ( IntroActive ) SkipIntro();
				else if ( RoundLive ) EndMatch();
				else StartMatch();
			}
			// Only the host resets timers. Late joiners also need the replicated pit and urn state.
			if ( RoundLive && !Networking.IsHost && Time.Now >= nextPitLookup )
			{
				if ( !pit.IsValid() ) pit = GetComponentsInChildren<DeadlockMidboss>().FirstOrDefault();
				// The urn is only assigned by the host's timer reset, so a client finds it here to draw what it syncs.
				if ( !urn.IsValid() ) urn = GetComponentsInChildren<DeadlockUrn>().FirstOrDefault();
				nextPitLookup = Time.Now + 1;
			}
			string text = RoundLive ? $"{(LaningGoldRules ? "Laning" : "Mid game")}    Wave {Wave}" : null;
			if ( RoundLive && pit.IsValid() )
			{
				if ( pit.Waiting ) text += $"    Midboss in {Math.Max( 0, pit.SpawnAt - RoundSeconds )}s";
				if ( pit.AmberStacks + pit.SapphireStacks > 0 )
					text += $"\nPit bonus   Amber ×{pit.AmberStacks}   Sapphire ×{pit.SapphireStacks}";
			}
			if ( RoundLive && GetComponent<DeadlockRift>() is { Active: true, Status: { Length: > 0 } status } )
				text += "\n" + status;
			// A waiting urn is normally quiet: the countdown runs to a drop that needs no explanation. A held
			// one is not, because the round can spend its whole length there, so its line says why.
			if ( RoundLive && urn.IsValid() && (urn.State is not DeadlockUrn.Stage.Waiting || urn.HeldGate > 0) )
				text += "\n" + urn.Status;
			// The plate owns the screen once the round is decided; the status lines would land on top of it.
			float bottom = plate ? 0 : RoundLive || !string.IsNullOrEmpty( RoundStatus )
				? DrawRoundHud( Scene.Camera, new Vector2( Screen.Width, Screen.Height ), text ) : 0;
			// The hold is the only way into a round, so its prompt stands for as long as one can be
			// started instead of waiting for the keys to be held: a player who has never seen the bar
			// has no reason to hold anything. A network the map fields something wrong for still shows
			// it, and the hold answers with the gate that failed rather than nothing.
			bool startable = Networking.IsHost && Active;
			if ( startable && (pressed || !RoundLive) )
			{
				float y = Math.Max( RoundLive ? .26f : .12f, bottom / Math.Max( 1, Screen.Height ) + .04f );
				DeadlockHud.Prompt( this, IntroActive ? "Hold to skip intro" : RoundLive ? "Hold to stop match" : "Hold to start match",
					DeadlockHud.Chord( HeroBinds.Use, HeroBinds.Reload ), y );
			}
		}
		else
		{
			// A partially held match shortcut must not resume after browsing.
			latched = false;
			hold = 0;
		}
		if ( !Networking.IsHost ) return;
		PublishSheet();
		if ( !RoundLive )
		{
			if ( IntroActive ) StopIntro();
			if ( Winner != 0 && (deployed.Count > 0 || fallen.Count > 0) ) ClearUnits();
			return;
		}
		TickIntro();
		WatchEvents();
		int previousMinute = RoundSeconds / 60;
		// StartMatch may run between scene ticks. Count only time simulated by this round.
		elapsedRound += Time.Delta;
		RoundSeconds = (int)elapsedRound;
		if ( previousMinute != RoundSeconds / 60 )
			GetComponent<DeadlockEncounters>()?.RefreshCampRewards( this, reset: false );
		wallet.AdvanceComeback( RoundSeconds );
		int scheduledWave = Cadence.At( RoundSeconds );
		if ( Wave < scheduledWave )
		{
			RetireDefeated();
			Wave = scheduledWave;
			// citadel_trooper_spawn_wave_spread: a squad leaves the base one trooper at a time,
			// so it strings out along the cable instead of stacking on one landing.
			float spread = WaveSpread is >= 0 and <= 2 ? WaveSpread : .4f;
			// Wave one rides at the first wave's own speed when no intro muster claimed it.
			bool firstWave = scheduledWave == 1;
			foreach ( var source in Departures )
			{
				if ( source.TrackIndex < 0 || source.TrackIndex >= Tracks.Count ) continue;
				var track = Tracks[source.TrackIndex];
				Deploy( source.Team, track.Lane, track.Slot, track.Slot == 3, true, track.Slot * spread, firstWave );
			}
		}
		if ( Time.Now < refresh ) return;
		refresh = Time.Now + .5f;
		string Status( int team )
		{
			var goals = objectives.Values.Where( o => o.Team == team && o.Alive && Open( o ) ).ToArray();
			var core = goals.FirstOrDefault( o => o.Stage == Stage.Patron );
			if ( core != null ) return $"{(core.Target.PhaseTwo && !core.Target.Transforming ? "Core" : "Patron")} {MathF.Ceiling( core.Target.TotalHealth - core.Target.DamageTaken )}";
			string Lane( int lane )
			{
				var goal = goals.FirstOrDefault( o => o.Lane == lane );
				if ( goal == null ) return $"{LaneName( lane )} clear";
				float percent = 100 * (1 - goal.Target.DamageTaken / goal.Target.TotalHealth);
				return $"{LaneName( lane )} {goal.Stage} {MathF.Ceiling( percent )}%";
			}
			return string.Join( "  ", MatchLanes.Select( Lane ) );
		}
		RoundStatus = $"Amber   {Status( 2 )}\nSapphire   {Status( 3 )}";
	}

	// music.vsndevts_c names a stinger per objective tier and the patron shields, but not for the Base Guardians.
	private static readonly string[] StingerEvents =
		["Stinger.Tier1.Killed.Friendly", "Stinger.Tier2.Killed.Friendly", null, "Stinger.TitanShield1.Killed.Friendly", null];
	private int stingerSerial;
	private int heardStinger = -1;

	// The base is the structures behind a team's base guardians. One place answers what they have left and
	// whether it just fell — DeadlockBaseHealth — and everything that reads a base reads it here, so the score's
	// under-attack state and the plate can't disagree about a team on the same frame. Health only the host
	// keeps: clients read the synced figure.
	private readonly DeadlockBaseHealth baseHealth = new();
	private Objective[] baseObjectives = [];
	private DeadlockBaseStructure[] baseStructures = [];

	/// <summary>
	/// What team <paramref name="team"/>'s shrines and patron have left, and whether they took damage on this
	/// frame. Every caller on a frame gets the same reading: the first one builds it and the rest read that copy.
	/// </summary>
	internal DeadlockBaseHealth.Reading BaseReading( int team )
	{
		SampleBaseHealth( Time.Now );
		return baseHealth.Latched( team );
	}

	/// <summary>What team <paramref name="team"/>'s shrines and patron hold between them, in health.</summary>
	internal float BaseHealth( int team ) => BaseReading( team ).Remaining;

	// Sampled every frame from the round's own update, so a hit between two readers is never lost.
	private void SampleBaseHealth( float now )
	{
		if ( baseHealth.Sampled( now ) ) return;
		for ( int i = 0; i < baseObjectives.Length; i++ )
		{
			var target = baseObjectives[i].Target;
			// A structure the map took away has nothing left to give, which is what a dead one reads too.
			baseStructures[i] = target.IsValid()
				? new( baseObjectives[i].Team, target.DamageTaken, target.Capacity, target.PhaseTwoHealth )
				: default;
		}
		baseHealth.Sample( now, baseStructures );
	}

	// Every client follows the replicated round state (the winner, objective-down stingers), so a
	// hosted round sounds the same everywhere, without the host relaying sound calls. The score itself,
	// the round's own states and its result cue included, is DeadlockMusicDirector's.
	private void UpdateRoundAudio()
	{
		if ( Application.IsDedicatedServer ) return;

		if ( heardStinger < 0 )
			heardStinger = Stinger >> 8;
		else if ( (Stinger >> 8) != heardStinger )
		{
			heardStinger = Stinger >> 8;
			var stage = Stinger & 7;
			if ( stage < StingerEvents.Length && StingerEvents[stage] is { Length: > 0 } stinger && (Stinger >> 3 & 3) == ListenerTeam() )
				DeadlockMapAudio.PlayEvent( stinger, WorldPosition );
		}
	}

	/// <summary>
	/// The side the player this machine looks through is on, or 0 when nothing resolves it. The plate, the
	/// objective stingers and the music director read it, so the three never disagree about whose side is whose.
	/// </summary>
	internal int ListenerTeam()
	{
		// The player this machine looks through. A hero carries the team it was spawned for, and the
		// possession names whose pawn is playing it; without a hero the pawn itself stands on the side
		// the mount gives a sandbox pawn. Nothing resolving means the side is unknown, which the plate
		// and the round's music both have to answer for.
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.SpawnTeam is not (2 or 3) ) continue;
			if ( hero.GetComponent<HeroPossession>() is { IsPossessed: true } possession )
			{
				if ( LocalPawn( possession.Possessor ) ) return hero.SpawnTeam;
				continue;
			}
			if ( hero.IsLocalPlayerPawn ) return hero.SpawnTeam;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && !pc.IsProxy && TeamFor( pc.GameObject ) is (2 or 3) and var team ) return team;
		return 0;
	}

	/// <summary>Whether this machine's connection drives the pawn.</summary>
	internal static bool LocalPawn( GameObject pawn ) =>
		pawn.IsValid() && (pawn.Network.Owner ?? Connection.Local) == Connection.Local;
}

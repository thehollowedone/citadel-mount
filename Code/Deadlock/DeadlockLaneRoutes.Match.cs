using System;

namespace Deadlock;

public sealed partial class DeadlockPracticeTarget
{
	internal DeadlockLaneRoutes Match { get; private set; }

	internal void ResetObjective( DeadlockLaneRoutes match )
	{
		Match = match;
		DamageTaken = remaining = nextPulse = flash = 0;
		protectionRemaining = restRemaining = healElapsed = presenceRemaining = 0;
		displayed = -1;
	}
}

public sealed partial class DeadlockLaneRoutes
{
	private enum Stage { Guardian, Walker, Watcher, Shrine, Patron }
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
	private double elapsedRound;
	[Sync( SyncFlags.FromHost )] public string RoundStatus { get; private set; }
	// Objective-down music stingers: the high byte is a serial (a change means a fresh kill),
	// then the taking team and the Stage that fell, so clients resolve their own side's cue.
	[Sync( SyncFlags.FromHost )] public int Stinger { get; private set; }
	private float refresh;
	private static readonly int[] MatchLanes = [1, 4, 6];
	[Property] public int GuardianSouls { get; set; }
	[Property] public int TrooperSouls { get; set; } = 1;
	[Property] public int WalkerSouls { get; set; }
	[Property] public int WatcherSouls { get; set; }
	[Property] public int ShrineSouls { get; set; }
	[Property] public int NearShare { get; set; }
	[Property] public float SiegeStart { get; set; }
	[Property] public float SiegeEnd { get; set; }
	[Property] public float SiegeBonus { get; set; }
	internal float SiegeMultiplier => SiegeEnd > SiegeStart && SiegeBonus is > 0 and <= 100
		? 1 + Math.Clamp( (RoundSeconds - SiegeStart) / (SiegeEnd - SiegeStart), 0, 1 ) * SiegeBonus * .01f : 1;
	// Deadlock upgrades troopers as a round runs. The mounted map carries no upgrade
	// fields the loader can read, so growth per minute is an approximation to tune here.
	[Property] public float TrooperHealthGrowth { get; set; } = 2.5f;
	[Property] public float TrooperDamageGrowth { get; set; } = 2f;
	internal float WaveHealth => TrooperHealthGrowth is > 0 and <= 100
		? 1 + MathF.Min( 100, RoundSeconds / 60f * TrooperHealthGrowth ) * .01f : 1;
	internal float WaveDamage => TrooperDamageGrowth is > 0 and <= 100
		? 1 + MathF.Min( 100, RoundSeconds / 60f * TrooperDamageGrowth ) * .01f : 1;

	public bool StartMatch()
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Active || RoundLive || Tracks.Count != 12 || Departures.Count != 24 ) return false;
		var found = new List<Objective>();
		foreach ( var target in GetComponentsInChildren<DeadlockPracticeTarget>( true ) )
		{
			var e = target.GetComponent<DeadlockEntity>();
			if ( !e.IsValid() || !int.TryParse( e.Get( "teamnumber" ), out int team ) || team is not (2 or 3) ||
				!int.TryParse( e.Get( "LaneNum" ), out int lane ) ) continue;
			Stage? stage = e.Classname switch
			{
				"info_super_trooper_spawn" => Stage.Guardian,
				"npc_boss_tier2" => Stage.Walker,
				"npc_barrack_boss" => Stage.Watcher,
				"destroyable_building" => Stage.Shrine,
				"npc_boss_tier3" => Stage.Patron,
				_ => null
			};
			if ( stage is null ) continue;
			if ( !target.Active || !target.Body.IsValid() || !target.Hull.IsValid() || target.Capacity <= 0 ) return false;
			var goal = stage == Stage.Shrine ? Approaches.FirstOrDefault( p => p.Target == target ) :
				new Approach { Target = target, Team = team, Points = [WorldTransform.PointToLocal( target.WorldPosition )] };
			if ( goal is null || (stage == Stage.Patron && (!target.Shield.IsValid() || target.PhaseTwoHealth <= 0)) ) return false;
			found.Add( new( target, team, lane, stage.Value, goal ) );
		}
		foreach ( int team in new[]{ 2, 3 } )
		{
			if ( found.Count( o => o.Team == team && o.Stage == Stage.Patron ) != 1 ) return false;
			foreach ( int lane in MatchLanes )
			{
				int Count( Stage stage ) => found.Count( o => o.Team == team && o.Lane == lane && o.Stage == stage );
				if ( Count( Stage.Guardian ) != 1 || Count( Stage.Walker ) != 1 || Count( Stage.Watcher ) != 2 ||
					Count( Stage.Shrine ) != (lane == 4 ? 0 : 1) ) return false;
			}
		}
		if ( found.Count != 30 ) return false;
		var orb = GetComponentsInChildren<DeadlockOrbStation>().FirstOrDefault( s => s.Active );
		var ledger = Scene.GetSystem<DeadlockSoulLedger>();
		if ( !orb.IsValid() || ledger == null || (ledger.InRound && wallet != ledger) ) return false;
		EndMatch();
		ClearUnits();
		foreach ( var o in found )
		{
			objectives.Add( o.Target, o );
			o.Target.ResetObjective( this );
		}
		station = orb;
		wallet = ledger;
		wallet.BeginRound();
		previousTeam = wallet.TeamOf;
		wallet.TeamOf = TeamFor;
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
		return actor.GetComponentInParent<PlayerController>().IsValid() ? 2 : 0;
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
			Stage.Watcher => !Up( Stage.Walker, o.Lane ),
			Stage.Shrine => !Up( Stage.Watcher, o.Lane ) || !Up( Stage.Watcher, 4 ),
			Stage.Patron => !Up( Stage.Shrine, 1 ) && !Up( Stage.Shrine, 6 ),
			_ => false
		};
	}

	internal bool AllowsHit( DeadlockPracticeTarget target, GameObject actor ) =>
		RoundLive && objectives.TryGetValue( target, out var o ) && TeamFor( actor ) == 5 - o.Team && Open( o );

	internal void ObjectiveDown( DeadlockPracticeTarget target )
	{
		refresh = 0;
		if ( !Networking.IsHost || !RoundLive || !objectives.TryGetValue( target, out var o ) || o.Alive ) return;
		if ( o.Stage != Stage.Patron )
		{
			// The music file names a stinger for tier and shrine kills only; Watchers get the
			// zipline announcement instead. The patron kill is the round end, which has its own music.
			if ( StingerEvents[(int)o.Stage] is { Length: > 0 } )
				Stinger = ((++stingerSerial) << 8) | ((5 - o.Team) << 3) | (int)o.Stage;
			if ( o.Stage is Stage.Guardian or Stage.Walker or Stage.Watcher && GetComponent<DeadlockZiplines>() is { } rails )
			{
				static string GuardName( Objective objective )
				{
					var entity = objective.Target.GetComponent<DeadlockEntity>();
					if ( objective.Stage == Stage.Guardian ) return entity.Get( "BossName" );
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
				Stage.Watcher => WatcherSouls,
				Stage.Shrine => ShrineSouls,
				_ => 0
			};
			wallet.AwardObjective( 5 - o.Team, reward, target.WorldPosition, NearShare );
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
		DeadlockSouls.LaunchLane( station, unit.WorldPosition, unit.WorldRotation.Right, team, TrooperSouls, owner );
	}

	public void EndMatch()
	{
		if ( !Networking.IsHost || objectives.Count == 0 ) return;
		RoundLive = false;
		foreach ( var o in objectives.Values ) if ( o.Target.IsValid() ) o.Target.ResetObjective( null );
		objectives.Clear();
		wallet.EndRound();
		if ( wallet.TeamOf == TeamFor ) wallet.TeamOf = previousTeam;
		previousTeam = null;
		wallet = null;
		station = null;
		ClearUnits();
		Wave = Winner = RoundSeconds = 0;
		ResetTimers( false );
		RoundStatus = null;
	}

	private DeadlockMidboss pit;
	private float nextPitLookup;
	private void ResetTimers( bool match )
	{
		GetComponent<DeadlockZiplines>()?.ResetControl( match );
		GetComponent<DeadlockEncounters>()?.RefreshCampRewards( this, reset: true );
		GetComponent<DeadlockRift>()?.Restart( match );
		pit = GetComponentsInChildren<DeadlockMidboss>().FirstOrDefault();
		if ( pit.IsValid() ) pit.Restart( match ? this : null );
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
		float scale = Math.Min( viewport.x / 540f, Math.Clamp( viewport.y / 900f, .9f, 2f ) );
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

	// The pulse keyframes' 0->peak->0 loop, as a 0..1 triangle.
	private static float TriangleWave( float t )
	{
		t -= MathF.Truncate( t );
		return t < .5f ? t * 2 : (1 - t) * 2;
	}

	private void UpdateMatch()
	{
		if ( Scene.IsEditor || Departures.Count != 24 ) return;
		UpdateIntroAudio();
		UpdateRoundAudio();
		if ( !Application.IsDedicatedServer && Scene.Camera.IsValid() && GetComponent<DeadlockStore>()?.CoversHud != true )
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
			// Only the host resets timers. Late joiners also need the replicated pit state.
			if ( RoundLive && !Networking.IsHost && !pit.IsValid() && Time.Now >= nextPitLookup )
			{
				pit = GetComponentsInChildren<DeadlockMidboss>().FirstOrDefault();
				nextPitLookup = Time.Now + 1;
			}
			string text = RoundLive ? $"Wave {Wave}" : null;
			if ( RoundLive && pit.IsValid() )
			{
				if ( pit.Waiting ) text += $"    Midboss in {Math.Max( 0, pit.SpawnAt - RoundSeconds )}s";
				if ( pit.AmberStacks + pit.SapphireStacks > 0 )
					text += $"\nPit bonus   Amber ×{pit.AmberStacks}   Sapphire ×{pit.SapphireStacks}";
			}
			if ( RoundLive && GetComponent<DeadlockRift>() is { Active: true, Status: { Length: > 0 } status } )
				text += "\n" + status;
			float bottom = RoundLive || Winner != 0
				? DrawRoundHud( Scene.Camera, new Vector2( Screen.Width, Screen.Height ), text ) : 0;
			if ( Networking.IsHost && (pressed || (!RoundLive && Input.Down( "Reload" )) || Winner != 0) )
			{
				var keys = $"{Input.GetButtonOrigin( "Use" ) ?? "Use"} + {Input.GetButtonOrigin( "Reload" ) ?? "Reload"}";
				float y = Math.Max( RoundLive ? .26f : .12f, bottom / Math.Max( 1, Screen.Height ) + .04f );
				DeadlockHud.Prompt( this, IntroActive ? "Hold to skip intro" : RoundLive ? "Hold to stop match" : "Hold to start match", keys, y );
			}
		}
		else
		{
			// A partially held match shortcut must not resume after browsing.
			latched = false;
			hold = 0;
		}
		if ( !Networking.IsHost ) return;
		if ( !RoundLive )
		{
			if ( IntroActive ) StopIntro();
			if ( Winner != 0 && (deployed.Count > 0 || fallen.Count > 0) ) ClearUnits();
			return;
		}
		TickIntro();
		int previousMinute = RoundSeconds / 60;
		// StartMatch may run between scene ticks. Count only time simulated by this round.
		elapsedRound += Time.Delta;
		RoundSeconds = (int)elapsedRound;
		if ( previousMinute != RoundSeconds / 60 )
			GetComponent<DeadlockEncounters>()?.RefreshCampRewards( this, reset: false );
		int scheduledWave = 1 + RoundSeconds / 30;
		if ( Wave < scheduledWave )
		{
			RetireDefeated();
			Wave = scheduledWave;
			foreach ( var source in Departures )
			{
				var track = Tracks[source.TrackIndex];
				Deploy( source.Team, track.Lane, track.Slot, track.Slot == 3, true );
			}
		}
		if ( Time.Now < refresh ) return;
		refresh = Time.Now + .5f;
		string Status( int team )
		{
			var goals = objectives.Values.Where( o => o.Team == team && o.Alive && Open( o ) ).ToArray();
			var core = goals.FirstOrDefault( o => o.Stage == Stage.Patron );
			if ( core != null ) return $"{(core.Target.PhaseTwo ? "Core" : "Patron")} {MathF.Ceiling( core.Target.TotalHealth - core.Target.DamageTaken )}";
			string Lane( int lane )
			{
				string name = lane == 1 ? "Yellow" : lane == 4 ? "Blue" : "Purple";
				var goal = goals.FirstOrDefault( o => o.Lane == lane );
				if ( goal == null ) return $"{name} clear";
				float percent = 100 * (1 - goal.Target.DamageTaken / goal.Target.TotalHealth);
				return $"{name} {goal.Stage} {MathF.Ceiling( percent )}%";
			}
			return string.Join( "  ", MatchLanes.Select( Lane ) );
		}
		RoundStatus = $"Amber   {Status( 2 )}\nSapphire   {Status( 3 )}";
	}

	// music.vsndevts_c names a stinger per objective tier and the patron shields, but not for the Watchers.
	private static readonly string[] StingerEvents =
		["Stinger.Tier1.Killed.Friendly", "Stinger.Tier2.Killed.Friendly", null, "Stinger.TitanShield1.Killed.Friendly", null];
	private int stingerSerial;
	private int heardStinger = -1;
	private SoundHandle resultVoice;
	private bool resultMusicOn;

	// Every client follows the replicated round state (the winner, objective-down stingers), so a
	// hosted round sounds the same everywhere, without the host relaying sound calls.
	private void UpdateRoundAudio()
	{
		if ( Application.IsDedicatedServer ) return;

		if ( resultMusicOn != (Winner != 0) )
		{
			resultMusicOn = Winner != 0;
			resultVoice?.Stop( MusicFade );
			resultVoice = null;
			if ( resultMusicOn )
				resultVoice = DeadlockMapAudio.PlayEvent( Winner == ListenerTeam() ? "Music.Match.Win" : "Music.Match.Lose", WorldPosition );
		}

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

	private int ListenerTeam()
	{
		// The same hero scan the intro reveal uses: the reveal card and the round's music
		// must agree on which side the listener is on.
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && !hero.IsProxy ) return hero.SpawnTeam;
		return 0;
	}
}

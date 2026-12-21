using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// What the HUD's chrome reads about the fight: the feed's recent entries, each hero's kill, death and
/// assist counters, and what every attacker has done to every victim. Host-side damage and death paths
/// report here statically; the HUD layer resets it per scene and the round publishes a copy to clients.
/// </summary>
internal static class DeadlockHudFeed
{
	internal enum Kind { Hero, Trooper, Neutral, Objective }

	/// <summary>
	/// The weapon family that landed a hit, as the kill feed and the damage report split it: the report
	/// draws a weapon bar and an ability bar (hud_damage_report.vcss_c's weaponDamageBarColor and
	/// abilityDamageBarColor) and the feed badges a killing blow.
	/// </summary>
	internal enum Blow { None, Weapon, Ability, Melee, Status }

	internal sealed record Entry( Kind Kind, string Killer, int KillerTeam, string Victim, int VictimTeam,
		Blow Blow, string Assists, string Lane, float At );

	internal sealed record Tally( string Name, int Team, Blow Killing, float Weapon, float Ability, float Melee, float Status )
	{
		public float Total => Weapon + Ability + Melee + Status;
	}

	private sealed class Row
	{
		public int Kills, Deaths, Assists;
	}

	private sealed class Hits
	{
		public GameObject Source;
		public float Weapon, Ability, Melee, Status, At;
	}

	private sealed class Victim
	{
		public readonly Dictionary<Guid, Hits> Attackers = [];
		public GameObject Killer;
		public Blow Last;
	}

	// The assist window the game pays assists over (DeadlockHero.Health.cs AssistWindow).
	private const float AssistWindow = 10f;
	private const int FeedLength = 6;

	private static readonly List<Entry> entries = [];
	private static readonly Dictionary<Guid, Row> rows = [];
	private static readonly Dictionary<Guid, Victim> damage = [];
	// tracked_stats_player's objective_damage, per hero: the damage a hero's hits took off an objective.
	private static readonly Dictionary<Guid, float> objective = [];

	/// <summary>
	/// Bumped whenever the feed or the counters change, so the round only republishes what moved.
	/// </summary>
	internal static int Serial { get; private set; }

	internal static IReadOnlyList<Entry> Recent => entries;

	internal static void Reset()
	{
		entries.Clear();
		rows.Clear();
		damage.Clear();
		objective.Clear();
		Serial++;
	}

	/// <summary>A hero's kill, death and assist counts, by the pawn the scene still knows.</summary>
	internal static (int Kills, int Deaths, int Assists) Score( GameObject hero )
		=> hero.IsValid() && rows.TryGetValue( hero.Id, out var row ) ? (row.Kills, row.Deaths, row.Assists) : (0, 0, 0);

	/// <summary>
	/// A hero's damage to an objective, which tracked_stats_player calls <c>objective_damage</c> and the
	/// scoreboard shows beside the kill counts. A trooper's hits do not count.
	/// </summary>
	internal static void ObjectiveHit( GameObject attacker, float amount )
	{
		if ( !Networking.IsHost || !(amount > 0) || !float.IsFinite( amount ) || !attacker.IsValid() ) return;
		if ( attacker.GetComponentInParent<DeadlockHero>() is not { } hero || !hero.IsValid() ) return;
		objective[hero.GameObject.Id] = objective.GetValueOrDefault( hero.GameObject.Id ) + amount;
	}

	internal static float ObjectiveDamage( GameObject hero )
		=> hero.IsValid() ? objective.GetValueOrDefault( hero.Id ) : 0;

	/// <summary>
	/// A hero died: always fed, and scored for both sides when a hero pawn was involved. The assists are
	/// the other heroes whose hits landed inside the game's assist window.
	/// </summary>
	internal static void HeroDeath( GameObject victim, GameObject killer, float at )
	{
		if ( !Networking.IsHost || !victim.IsValid() ) return;
		Counters( victim ).Deaths++;
		bool credited = killer.IsValid() && killer != victim && killer.GetComponentInParent<DeadlockHero>().IsValid();
		string assists = credited ? Assists( victim, killer ) : null;
		if ( credited ) Counters( killer ).Kills++;
		Push( Kind.Hero, credited ? Name( killer ) : null, Team( killer ), Name( victim ), Team( victim ),
			damage.TryGetValue( victim.Id, out var tally ) ? tally.Last : Blow.None, assists, null, at );
	}

	/// <summary>
	/// A unit died to a hero: a lane trooper, or a teamless unit the feed calls neutral.
	/// </summary>
	internal static void TrooperDeath( GameObject victim, GameObject killer, float at )
	{
		if ( !Networking.IsHost || !killer.IsValid() || !victim.IsValid() ) return;
		if ( !killer.GetComponentInParent<DeadlockHero>().IsValid() && !killer.GetComponentInParent<PlayerController>().IsValid() ) return;
		int team = Team( victim );
		Push( team == 0 ? Kind.Neutral : Kind.Trooper, Name( killer ), Team( killer ), Name( victim ), team,
			damage.TryGetValue( victim.Id, out var tally ) ? tally.Last : Blow.None, null, null, at );
	}

	/// <summary>
	/// A neutral camp creature died to a hero. The camps are BaseNpc units rather than lane troopers, so
	/// their deaths arrive from the scene's own death events; the game names the row with
	/// Citadel_Hud_KillFeedNeutral.
	/// </summary>
	internal static void CreatureDeath( GameObject victim, GameObject killer, float at )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !killer.IsValid() ) return;
		if ( !killer.GetComponentInParent<DeadlockHero>().IsValid() && !killer.GetComponentInParent<PlayerController>().IsValid() ) return;
		Push( Kind.Neutral, Name( killer ), Team( killer ), victim.Name, 0, Blow.None, null, null, at );
	}

	/// <summary>An objective fell: the feed names it with the game's kill feed token, no killer shown.</summary>
	internal static void ObjectiveDown( string name, int losingTeam, int lane, float at )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( name ) ) return;
		Push( Kind.Objective, null, 5 - losingTeam, name, losingTeam, Blow.None, null, LaneName( lane ), at );
	}

	/// <summary>A neutral boss fell to a team. Its killer is a team rather than a hero, so no name is drawn.</summary>
	internal static void NeutralDown( string name, int team, float at )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( name ) ) return;
		Push( Kind.Neutral, null, team, name, 0, Blow.None, null, null, at );
	}

	/// <summary>
	/// One accepted hit, from the scene's damage events: the damage report's per-attacker bars and the
	/// killing blow the feed badges both come from here.
	/// </summary>
	internal static void NoteHit( GameObject victim, GameObject attacker, float amount, bool melee, bool ability, bool status )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !attacker.IsValid() || attacker == victim || !(amount > 0) ) return;
		if ( !damage.TryGetValue( victim.Id, out var tally ) ) damage[victim.Id] = tally = new Victim();
		if ( !tally.Attackers.TryGetValue( attacker.Id, out var hits ) ) tally.Attackers[attacker.Id] = hits = new Hits { Source = attacker };
		if ( melee ) hits.Melee += amount;
		else if ( status ) hits.Status += amount;
		else if ( ability ) hits.Ability += amount;
		else hits.Weapon += amount;
		hits.At = Time.Now;
		tally.Killer = attacker;
		tally.Last = melee ? Blow.Melee : status ? Blow.Status : ability ? Blow.Ability : Blow.Weapon;
		// The report only ever shows the last life, so nothing ancient has to be kept alive.
		foreach ( var (id, entry) in tally.Attackers )
			if ( Time.Now - entry.At > ReportWindow ) tally.Attackers.Remove( id );
		Serial++;
	}

	/// <summary>How long a death's damage report stays readable after the victim respawns.</summary>
	private const float ReportWindow = 60f;

	/// <summary>The attackers that hurt a victim, heaviest first: the damage report's rows.</summary>
	internal static List<Tally> Taken( GameObject victim )
	{
		var result = new List<Tally>();
		if ( !victim.IsValid() || !damage.TryGetValue( victim.Id, out var tally ) ) return result;
		foreach ( var hits in tally.Attackers.Values )
		{
			if ( !hits.Source.IsValid() ) continue;
			float total = hits.Weapon + hits.Ability + hits.Melee + hits.Status;
			if ( total <= 0 ) continue;
			bool killing = hits.Source == tally.Killer;
			result.Add( new Tally( Name( hits.Source ), Team( hits.Source ),
				killing ? tally.Last : Blow.None, hits.Weapon, hits.Ability, hits.Melee, hits.Status ) );
		}
		result.Sort( static ( a, b ) => b.Total.CompareTo( a.Total ) );
		return result;
	}

	/// <summary>The victim's history, cleared once the damage report's window has passed.</summary>
	internal static void Forgive( GameObject victim )
	{
		if ( victim.IsValid() ) damage.Remove( victim.Id );
	}

	private static string Assists( GameObject victim, GameObject killer )
	{
		if ( !damage.TryGetValue( victim.Id, out var tally ) ) return null;
		List<string> names = null;
		foreach ( var hits in tally.Attackers.Values )
		{
			if ( !hits.Source.IsValid() || hits.Source == killer || Time.Now - hits.At > AssistWindow ) continue;
			if ( !hits.Source.GetComponentInParent<DeadlockHero>().IsValid() ) continue;
			if ( Team( hits.Source ) != Team( killer ) ) continue;
			( names ??= [] ).Add( Name( hits.Source ) );
			Counters( hits.Source ).Assists++;
		}
		return names is null ? null : string.Join( ", ", names );
	}

	private static Row Counters( GameObject pawn )
	{
		if ( !rows.TryGetValue( pawn.Id, out var row ) ) rows[pawn.Id] = row = new Row();
		return row;
	}

	private static void Push( Kind kind, string killer, int killerTeam, string victim, int victimTeam,
		Blow blow, string assists, string lane, float at )
	{
		if ( string.IsNullOrEmpty( victim ) ) return;
		entries.Add( new Entry( kind, killer, killerTeam, victim, victimTeam, blow, assists, lane, at ) );
		if ( entries.Count > FeedLength ) entries.RemoveAt( 0 );
		Serial++;
	}

	/// <summary>
	/// The lane a fallen objective stood in, named the way the mount's round status names the lanes.
	/// </summary>
	internal static string LaneName( int lane ) => lane switch
	{
		1 => "Yellow",
		4 => "Blue",
		6 => "Purple",
		_ => null,
	};

	private static string Name( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return null;
		if ( pawn.GetComponentInParent<DeadlockHero>() is { Data: { } data } )
		{
			var name = data.Name;
			if ( string.IsNullOrEmpty( name ) ) return "Hero";
			if ( name.StartsWith( "hero_", StringComparison.OrdinalIgnoreCase ) ) name = name[5..];
			return char.ToUpperInvariant( name[0] ) + name[1..];
		}
		if ( pawn.GetComponentInParent<MountedLaneTrooper>( true ) is { } trooper && !string.IsNullOrWhiteSpace( trooper.DisplayName ) )
			return trooper.DisplayName;
		return null;
	}

	private static int Team( GameObject pawn ) => DeadlockLaneRoutes.TeamFor( pawn );
}

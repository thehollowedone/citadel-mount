using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// What the HUD's chrome reads about kills: the feed's recent entries and the scoreboard's per-hero
/// kill and death counts. Host-side death paths report here statically; the scene's HUD layer resets
/// the state when a scene loads and draws it. Only hero-involved kills are logged - lane fights would
/// drown everything else.
/// </summary>
internal static class DeadlockHudFeed
{
	public sealed record Entry( string Killer, int KillerTeam, string Victim, int VictimTeam, float At );

	private sealed class Row
	{
		public int Kills, Deaths;
	}

	private static readonly List<Entry> entries = [];
	private static readonly Dictionary<Guid, Row> rows = [];

	/// <summary>A new scene starts with an empty feed and a clean sheet.</summary>
	public static void Reset()
	{
		entries.Clear();
		rows.Clear();
	}

	public static IReadOnlyList<Entry> Recent => entries;

	/// <summary>A hero's kill and death counts, by the pawn the scene still knows.</summary>
	public static (int Kills, int Deaths) Score( GameObject hero )
		=> hero.IsValid() && rows.TryGetValue( hero.Id, out var row ) ? (row.Kills, row.Deaths) : (0, 0);


	/// <summary>A hero died: always fed, and scored for both sides when a hero pawn was involved.</summary>
	public static void HeroDeath( GameObject victim, GameObject killer, float at )
	{
		if ( !Networking.IsHost || !victim.IsValid() ) return;
		Score( victim, death: true );
		if ( killer.IsValid() && killer.GetComponentInParent<DeadlockHero>().IsValid() )
			Score( killer, death: false );
		Push( Name( killer ), Team( killer ), Name( victim ), Team( victim ), at );
	}

	/// <summary>A trooper died to a hero pawn: the only NPC death the feed carries.</summary>
	public static void TrooperDeath( GameObject victim, GameObject killer, float at )
	{
		if ( !Networking.IsHost || !killer.IsValid() ) return;
		if ( killer.GetComponentInParent<DeadlockHero>().IsValid() || killer.GetComponentInParent<PlayerController>().IsValid() )
			Push( Name( killer ), Team( killer ), Name( victim ), Team( victim ), at );
	}

	private static void Score( GameObject pawn, bool death )
	{
		var row = rows.TryGetValue( pawn.Id, out var found ) ? found : rows[pawn.Id] = new Row();
		if ( death ) row.Deaths++;
		else row.Kills++;
	}

	private static void Push( string killer, int killerTeam, string victim, int victimTeam, float at )
	{
		if ( killer is null || victim is null ) return;
		entries.Add( new Entry( killer, killerTeam, victim, victimTeam, at ) );
		if ( entries.Count > 6 )
			entries.RemoveAt( 0 );
	}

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
		if ( pawn.GetComponentInParent<MountedLaneTrooper>() is { } trooper && !string.IsNullOrWhiteSpace( trooper.DisplayName ) )
			return trooper.DisplayName;
		return "Trooper";
	}

	private static int Team( GameObject pawn ) => DeadlockLaneRoutes.TeamFor( pawn );
}

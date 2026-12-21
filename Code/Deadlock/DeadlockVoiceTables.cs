using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The lines the game ships for each hero's voice, indexed by the moment they are for. A hero's table keys one line
/// per variant — <c>inferno_kill_astro_01_hero_3d</c>, <c>inferno_kill_astro_02_hero_3d</c>, and on — and every
/// event in it names the hero it belongs to in its own <c>context_name</c> (<c>hero_inferno</c>), which is the join
/// the mount indexes by. The moment is the key with the hero's name, the variant number and the playback kind taken
/// off, so <c>kill_astro</c> is the family the two above belong to.
/// </summary>
/// <remarks>
/// The mount builds this from the sound events it already parses; nothing here reads the VPK. Until the first bark
/// asks for a line, it is empty.
/// </remarks>
public static class DeadlockVoiceTables
{
	/// <summary>
	/// The hero's own death bark, by VData key: <c>hero_inferno</c> to <c>Generated.Inferno.Hero.Death.VO</c>, which is
	/// what <c>scripts/heroes.vdata</c>'s <c>m_strDeathVOSound</c> names for it.
	/// </summary>
	private static Dictionary<string, string> deaths = new( StringComparer.OrdinalIgnoreCase );

	// Hero code name ("inferno") to moment ("kill_astro") to the lines the game ships for it.
	private static Dictionary<string, Dictionary<string, string[]>> lines = new( StringComparer.OrdinalIgnoreCase );

	// Item ability key ("upgrade_glitch") to the moments its press speaks ("use_curse").
	private static Dictionary<string, string[]> itemMoments = new( StringComparer.OrdinalIgnoreCase );

	// One log line per hero and moment the game ships no line for.
	private static readonly HashSet<string> reported = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Set by the mount while it is loaded: reads the hero tables. Called on the first bark.</summary>
	internal static Action Loader;

	/// <summary>How many heroes the game ships voice lines for, and how many moments they cover between them.</summary>
	internal static (int Heroes, int Moments, int Lines) Count
	{
		get
		{
			var moments = 0;
			var count = 0;
			foreach ( var hero in lines.Values )
			{
				moments += hero.Count;
				foreach ( var family in hero.Values )
					count += family.Length;
			}
			return (lines.Count, moments, count);
		}
	}

	/// <summary>Replaces the tables the mount read.</summary>
	internal static void Set( Dictionary<string, string> deathEvents,
		Dictionary<string, Dictionary<string, string[]>> heroLines, Dictionary<string, string[]> itemLines )
	{
		deaths = deathEvents;
		lines = heroLines;
		itemMoments = itemLines;
		reported.Clear();
	}

	/// <summary>Reads the tables once, the first time a hero has something to say.</summary>
	internal static void EnsureLoaded()
	{
		if ( lines.Count > 0 || Loader is not { } load )
			return;

		// One attempt per mount: a table that fails to read must not be reread on every bark.
		Loader = null;
		load();
	}

	/// <summary>The event a hero's VData names as its death bark, or null when it names none.</summary>
	internal static string DeathLine( string heroKey )
		=> heroKey is { Length: > 0 } && deaths.TryGetValue( heroKey, out var line ) && !string.IsNullOrWhiteSpace( line ) ? line : null;

	/// <summary>
	/// The moments an item's activation speaks, joined from the game's own talker rules when the mount indexes the
	/// lines: a rule fires <c>ConceptAbilityCast</c> on the item's ability entry with a criterion that names that entry
	/// (<c>IsAbilityColossus</c> is <c>ability_name = upgrade_colossus</c>) and answers it with a family that does not
	/// always spell the key — Glitch says the curse lines, Rupture says decay, Target Stun says knockdown, the smoke
	/// bomb says smoke, the power shard says echo shard. A key the rules name and the data does not ship has no entry
	/// to press, so it speaks nothing and the mount names it once in the log.
	/// </summary>
	/// <remarks>
	/// Empty until the mount reads the tables, like the hero lines beside it.
	/// </remarks>
	internal static string[] ItemMoments( string abilityKey )
		=> abilityKey is { Length: > 0 } && itemMoments.TryGetValue( abilityKey, out var named ) ? named : [];

	/// <summary>
	/// The lines a hero has for one moment: the events themselves, each a variant the game can pick from. A hero whose
	/// lines are keyed under another name still has them — the Magician's two personas say <c>henry_use_power1</c> and
	/// <c>savannah_use_power1</c> — so a moment the hero's own name does not key falls back to the families that end
	/// in it.
	/// </summary>
	internal static string[] Lines( string codename, string moment )
	{
		if ( !lines.TryGetValue( codename, out var hero ) )
			return [];

		if ( hero.TryGetValue( moment, out var exact ) )
			return exact;

		List<string> pooled = null;
		foreach ( var (family, takes) in hero.OrderBy( x => x.Key, StringComparer.Ordinal ) )
		{
			if ( !family.EndsWith( "_" + moment, StringComparison.OrdinalIgnoreCase ) )
				continue;

			pooled ??= [];
			pooled.AddRange( takes );
		}

		return pooled is null ? [] : [.. pooled];
	}

	/// <summary>
	/// Names a moment the hero's table has no line for, once, so a hero with a silent moment is visible in the log
	/// instead of being quietly silent.
	/// </summary>
	internal static void ReportMissing( string codename, string[] moments )
	{
		if ( reported.Add( $"{codename}|{moments[^1]}" ) )
			Log.Warning( $"Deadlock voice: {codename} has no voice line for '{string.Join( "' or '", moments )}' in the game's sound events." );
	}
}

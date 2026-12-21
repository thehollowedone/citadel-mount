using System;
using System.Collections.Generic;
using System.Linq;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// The talker files a hero's voice lines come from. <c>scripts/talker/response_rules_criterion.vrr_c</c> names every
/// criterion and the concept expression it matches, and the criterion that fires on a cast matches an ability entry's
/// own key. <c>scripts/talker/generated_response_rules_hero_*.vrr_c</c> answer those criteria with lines. A rule
/// inherits the requirements of the groups above it, so an item press names only its own criterion while
/// <see cref="CastConcept"/> sits on an ancestor.
/// </summary>
internal static class TalkerRules
{
	/// <summary>The criterion the game fires when a hero casts; an item's rule names this above the item's own.</summary>
	public const string CastConcept = "ConceptAbilityCast";

	// The shipped rules nest six groups deep. A file past this is one that would recurse without end.
	private const int MaxDepth = 32;

	/// <summary>
	/// The key each criterion matches, for the criteria that match an ability name: <c>IsAbilityGlitch</c> is
	/// <c>ability_name = upgrade_glitch</c>. A criterion matching on anything else (<c>lane</c>, <c>ultimate</c>,
	/// <c>upgrade_type</c>) names no ability.
	/// </summary>
	public static Dictionary<string, string> ReadCriteria( KVObject data )
	{
		var keys = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( data?["m_Requirements"] is not object[] rows )
			return keys;

		foreach ( var row in rows )
		{
			if ( row is not KVObject criterion || criterion.GetString( "m_matchKey" ) != "ability_name" )
				continue;

			if ( criterion.GetString( "m_name" ) is { Length: > 0 } name &&
				criterion.GetString( "m_matchExpr" ) is { Length: > 0 } key )
				keys.TryAdd( name, key );
		}

		return keys;
	}

	/// <summary>
	/// Every event the rules answer with, by the criterion that fires it, for the rules <paramref name="concept"/> is
	/// in scope for. Only a <c>SPEAK</c> response names an event.
	/// </summary>
	public static void ReadResponses( KVObject data, string concept, Dictionary<string, string> criteria,
		Dictionary<string, List<string>> into )
	{
		if ( data is not null )
			Walk( data, concept, criteria, [], into, false, 0 );
	}

	/// <summary>
	/// The moments an item's press speaks: the criterion names the item key, the rules answer it with events, and the
	/// index says which moment each event belongs to. Only a key <paramref name="items"/> holds is an item — a
	/// criterion that names a hero's own ability is not a press. <c>Missing</c> names the keys the rules fire on that
	/// no <paramref name="entries"/> row carries: a rename the rules did not follow, which would otherwise be silent.
	/// </summary>
	public static (Dictionary<string, string[]> Moments, string[] Missing) ItemMoments(
		Dictionary<string, string> criteria, Dictionary<string, List<string>> responses,
		HashSet<string> items, HashSet<string> entries, Dictionary<string, string> momentOf )
	{
		var moments = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		var missing = new SortedSet<string>( StringComparer.Ordinal );

		foreach ( var (criterion, item) in criteria.OrderBy( x => x.Value, StringComparer.Ordinal ) )
		{
			if ( !responses.TryGetValue( criterion, out var events ) )
				continue;

			// A key no entry carries cannot be pressed, so its line has nothing to hang on.
			if ( entries.Count > 0 && !entries.Contains( item ) )
			{
				missing.Add( item );
				continue;
			}

			// A set the caller could not read leaves the join on the rules alone rather than mute.
			if ( items.Count > 0 && !items.Contains( item ) )
				continue;

			foreach ( var name in events )
			{
				if ( !momentOf.TryGetValue( name, out var moment ) )
					continue;

				if ( !moments.TryGetValue( item, out var named ) )
					moments[item] = named = [];
				if ( !named.Contains( moment ) )
					named.Add( moment );
			}
		}

		return (moments.ToDictionary( x => x.Key, x => x.Value.ToArray(), StringComparer.OrdinalIgnoreCase ), [.. missing]);
	}

	private static void Walk( KVObject node, string concept, Dictionary<string, string> criteria, List<string> scope,
		Dictionary<string, List<string>> into, bool casting, int depth )
	{
		if ( depth > MaxDepth )
			return;

		var start = scope.Count;
		AddScope( node, criteria, scope );
		if ( node["m_pEmbeddedRule"] is KVObject embedded )
			AddScope( embedded, criteria, scope );

		if ( !casting )
			for ( var i = start; i < scope.Count && !casting; i++ )
				casting = scope[i].Equals( concept, StringComparison.OrdinalIgnoreCase );

		if ( casting && node["m_responses"] is object[] responses )
		{
			var events = responses.OfType<KVObject>()
				.Where( row => row.GetString( "m_type" ) == "SPEAK" )
				.Select( row => row.GetString( "m_value" ) )
				.Where( name => !string.IsNullOrEmpty( name ) )
				.Distinct( StringComparer.OrdinalIgnoreCase ).ToList();

			if ( events.Count > 0 )
				foreach ( var criterion in scope.Distinct( StringComparer.OrdinalIgnoreCase ) )
				{
					if ( !into.TryGetValue( criterion, out var answered ) )
						into[criterion] = answered = [];
					foreach ( var name in events )
						if ( !answered.Contains( name ) )
							answered.Add( name );
				}
		}

		foreach ( var key in node.Keys )
		{
			if ( node[key] is KVObject child )
				Walk( child, concept, criteria, scope, into, casting, depth + 1 );
			else if ( key is not ( "m_responses" or "m_Requirements" ) && node[key] is object[] children )
				foreach ( var row in children )
					if ( row is KVObject item )
						Walk( item, concept, criteria, scope, into, casting, depth + 1 );
		}

		scope.RemoveRange( start, scope.Count - start );
	}

	// The requirements a group carries apply to every rule under it. A name that is neither a criterion nor the cast
	// concept scopes nothing the join asks about, so it is not kept.
	private static void AddScope( KVObject node, Dictionary<string, string> criteria, List<string> scope )
	{
		if ( node["m_Requirements"] is not object[] rows )
			return;

		foreach ( var row in rows )
		{
			var name = row as string ?? (row as KVObject)?.GetString( "m_name" );
			if ( string.IsNullOrEmpty( name ) || (!criteria.ContainsKey( name ) && !name.Equals( CastConcept, StringComparison.OrdinalIgnoreCase )) )
				continue;
			scope.Add( name );
		}
	}
}

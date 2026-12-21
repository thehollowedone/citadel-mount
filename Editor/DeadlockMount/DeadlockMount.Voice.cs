using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	// The number or "alt" a voice line is numbered with before its playback kind: 01, 02, 03-imported, alt.
	private static readonly Regex VoiceVariant = new( @"^(?:\d+(?:-\w+)?|alt\d*)$", RegexOptions.CultureInvariant );

	/// <summary>
	/// Hands the hero voice lines to <see cref="global::Deadlock.DeadlockVoice"/>, which asks for one on the first
	/// bark: a hero only pays for the index if someone in the round talks.
	/// </summary>
	private void RegisterVoice()
	{
		global::Deadlock.DeadlockVoiceTables.Loader = () =>
		{
			if ( Current is { } host )
				host.ReadVoiceTables();
		};
	}

	/// <summary>
	/// The death bark each hero's VData names (<c>m_strDeathVOSound</c>, e.g. Infernus'
	/// <c>Generated.Inferno.Hero.Death.VO</c>) and every other hero line the game ships, indexed by the moment it is
	/// for. The lines are the sound events the mount already parsed; the hero each one belongs to is the event's own
	/// <c>context_name</c>, and the moment is its name with the hero, the variant number and the playback kind taken
	/// off (<c>inferno_kill_astro_01_hero_3d</c> is <c>inferno</c>'s <c>kill_astro</c>). The item presses are the
	/// talker rules' own join over the index: a criterion names the item key and its rule names the events.
	/// </summary>
	private void ReadVoiceTables()
	{
		var deaths = ReadHeroDeathVoices();
		var criteria = ReadTalkerCriteria();
		var answers = ReadTalkerResponses( criteria );
		var tables = BuildVoiceTables( NamedEvents( answers ), out var momentOf, out var attributed, out var dotted, out var named );
		var (entries, itemKeys) = ReadAbilityKeys();
		var (items, missing) = TalkerRules.ItemMoments( criteria, answers, itemKeys, entries, momentOf );
		global::Deadlock.DeadlockVoiceTables.Set( deaths, tables, items );

		var (heroes, moments, lines) = global::Deadlock.DeadlockVoiceTables.Count;
		Log.Info( $"Deadlock voice: {heroes} hero voice tables name {moments} moments over {lines} lines, and " +
			$"{deaths.Count} heroes name a death bark in heroes.vdata; {criteria.Count} talker criteria name an ability " +
			$"key, {items.Count} item presses name a line, and {dotted} dotted cues are named by the VData instead." );

		// A rule that fires on a key no entry carries is a rename the rules did not follow: the item cannot be pressed
		// under that name, so it says nothing, and saying so once is the whole visibility it gets.
		if ( missing.Length > 0 )
			Log.Warning( $"Deadlock voice: the talker rules fire on {missing.Length} keys the data ships no entry for, " +
				$"so no cast says their lines: {string.Join( ", ", missing )}." );

		// An event that says it is a hero's but carries no name this index can place is named once, not dropped
		// quietly: it is a line the hero would have said.
		if ( attributed - dotted > named )
			Log.Warning( $"Deadlock voice: {attributed - dotted - named} of the game's {attributed - dotted} hero voice events " +
				"do not carry that hero's own prefix; they are not indexed." );
	}

	/// <summary>
	/// The event each hero's VData names as its death bark. A hero whose entry names none says nothing here, which is
	/// what the data says about it.
	/// </summary>
	private Dictionary<string, string> ReadHeroDeathVoices()
	{
		var deaths = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( !FileExists( "scripts/heroes.vdata_c" ) )
			return deaths;

		KVObject data;
		try
		{
			data = new ResourceFile( ReadFile( "scripts/heroes.vdata_c" ) ).ReadKeyValues( "DATA" );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Deadlock voice: couldn't read heroes.vdata for the death barks: {e.Message}" );
			return deaths;
		}

		if ( data is null )
			return deaths;

		foreach ( var key in data.Keys.Where( x => x.StartsWith( "hero_", StringComparison.Ordinal ) ) )
		{
			object Inherited( string property )
			{
				var entry = data.GetObject( key );
				for ( var depth = 0; entry is not null && depth < 8; depth++ )
				{
					if ( entry.ContainsKey( property ) )
						return entry[property];
					entry = entry.GetString( "_base" ) is { } baseName ? data.GetObject( baseName ) : null;
				}
				return null;
			}

			if ( Inherited( "m_strDeathVOSound" ) is string { Length: > 0 } bark )
				deaths[key] = bark;
		}

		return deaths;
	}

	/// <summary>
	/// The item key each ability criterion names, from the talker file the rules include. An item the build renamed
	/// keeps the name the rules spell, which is what makes the rename a fact rather than a silent miss.
	/// </summary>
	private Dictionary<string, string> ReadTalkerCriteria()
	{
		var criteria = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		const string path = "scripts/talker/response_rules_criterion.vrr_c";
		if ( !FileExists( path ) )
			return criteria;

		try
		{
			if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is { } data )
				return TalkerRules.ReadCriteria( data );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Deadlock voice: couldn't read {path} for the item presses: {e.Message}" );
		}

		return criteria;
	}

	/// <summary>
	/// Every event the rules answer an ability criterion with, for the rules a cast is in scope for. One file that
	/// will not parse costs its own rules and is named, not the whole join.
	/// </summary>
	private Dictionary<string, List<string>> ReadTalkerResponses( Dictionary<string, string> criteria )
	{
		var answers = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		if ( criteria.Count == 0 )
			return answers;

		foreach ( var path in _files.Keys.Where( IsTalkerRules ).OrderBy( x => x, StringComparer.Ordinal ) )
		{
			try
			{
				if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is { } rules )
					TalkerRules.ReadResponses( rules, TalkerRules.CastConcept, criteria, answers );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"Deadlock voice: talker rules '{path}' are dropped: {e.Message}" );
			}
		}

		return answers;
	}

	// Every rule file the talker directory holds, by file rather than by name: the generated per-hero files are not
	// the only ones that answer a criterion, and a rule lost to a naming guess is an item that stops speaking.
	private static bool IsTalkerRules( string path ) =>
		path.StartsWith( "scripts/talker/", StringComparison.OrdinalIgnoreCase ) &&
		path.EndsWith( ".vrr_c", StringComparison.OrdinalIgnoreCase );

	private static HashSet<string> NamedEvents( Dictionary<string, List<string>> answers )
	{
		var named = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var events in answers.Values )
			named.UnionWith( events );
		return named;
	}

	/// <summary>
	/// The ability entries the data ships, which is what a criterion's <c>ability_name</c> matches, and of them the
	/// items. An item's entry key is the row <c>scripts/abilities.vdata</c> carries, and it is also the key the mount
	/// presses.
	/// </summary>
	private (HashSet<string> Entries, HashSet<string> Items) ReadAbilityKeys()
	{
		const string path = "scripts/abilities.vdata_c";
		var none = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		if ( !FileExists( path ) )
			return (none, none);

		try
		{
			if ( new ResourceFile( ReadFile( path ) ).ReadKeyValues( "DATA" ) is { } data )
				return (new HashSet<string>( data.Keys, StringComparer.OrdinalIgnoreCase ),
					new HashSet<string>( data.Keys.Where( key =>
						data.GetObject( key )?.GetString( "m_eAbilityType" ) == "EAbilityType_Item" ), StringComparer.OrdinalIgnoreCase ));
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Deadlock voice: couldn't read {path} to check the keys the talker rules name: {e.Message}" );
		}

		return (none, none);
	}

	/// <summary>
	/// Every hero voice line in the parsed sound events, grouped by hero and moment. <paramref name="wanted"/> is the
	/// events the talker rules name, and <paramref name="momentOf"/> is the moment this index places each of them in,
	/// so the item join reads the index's own names instead of a second spelling. <paramref name="attributed"/>
	/// counts the events that name a hero context, <paramref name="dotted"/> the ones the VData names rather than the
	/// hero's table, and <paramref name="named"/> the ones this index places, so a line the grouping loses is
	/// visible against the whole.
	/// </summary>
	private Dictionary<string, Dictionary<string, string[]>> BuildVoiceTables( HashSet<string> wanted,
		out Dictionary<string, string> momentOf, out int attributed, out int dotted, out int named )
	{
		attributed = 0;
		dotted = 0;
		named = 0;
		momentOf = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		// A line's playback kind is what follows its last variant number: "hero_3d" in inferno_kill_astro_01_hero_3d,
		// "emote_pain_3d" in inferno_pain_big_01_emote_pain_3d. The lines that carry no variant number are read
		// against the kinds the numbered ones spell.
		var voices = new List<(string Name, string Codename, string Line)>();
		foreach ( var (name, definition) in MapSoundEvents )
		{
			if ( definition.GetString( "context_name" ) is not { Length: > 5 } context ||
				!context.StartsWith( "hero_", StringComparison.Ordinal ) )
				continue;

			attributed++;
			if ( name.Contains( '.' ) )
			{
				// The dotted cues — Generated.Inferno.Hero.Death.VO, the roster's pick and remove, the result lines —
				// are named by the VData, not by a hero's table; the death bark is read from there.
				dotted++;
				continue;
			}

			// A context shorter than the prefix would throw on the slice, and an empty tail names no hero.
			var trimmed = context.StartsWith( "hero_", StringComparison.OrdinalIgnoreCase ) ? context["hero_".Length..] : null;
			if ( trimmed is { Length: > 0 } && TryVoiceLine( name, trimmed, out var codename, out var line ) )
				voices.Add( (name, codename, line) );
		}

		var kinds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (_, _, line) in voices )
		{
			var tokens = line.Split( '_' );
			for ( var i = tokens.Length - 1; i >= 0; i-- )
			{
				if ( !VoiceVariant.IsMatch( tokens[i] ) )
					continue;

				if ( i + 1 < tokens.Length )
					kinds.Add( string.Join( '_', tokens[(i + 1)..] ) );
				break;
			}
		}

		var families = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, codename, line) in voices )
		{
			var tokens = line.Split( '_' ).ToList();
			var kind = LongestKind( tokens, kinds );
			if ( kind > 0 )
				tokens.RemoveRange( tokens.Count - kind, kind );
			while ( tokens.Count > 0 && VoiceVariant.IsMatch( tokens[^1] ) )
				tokens.RemoveAt( tokens.Count - 1 );

			if ( tokens.Count == 0 )
				continue;

			named++;
			var moment = string.Join( '_', tokens );
			if ( wanted.Contains( name ) )
				momentOf[name] = moment;
			var key = $"{codename}|{moment}";
			if ( !families.TryGetValue( key, out var list ) )
				families[key] = list = [];
			list.Add( name );
		}

		var tables = new Dictionary<string, Dictionary<string, string[]>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (key, list) in families.OrderBy( x => x.Key, StringComparer.Ordinal ) )
		{
			var split = key.IndexOf( '|' );
			var codename = key[..split];
			if ( !tables.TryGetValue( codename, out var moments ) )
				tables[codename] = moments = new( StringComparer.OrdinalIgnoreCase );
			moments[key[(split + 1)..]] = [.. list.Order( StringComparer.Ordinal )];
		}

		return tables;
	}

	/// <summary>
	/// The event's name with its hero's prefix taken off, and the hero that prefix names; false when the name does not
	/// carry the prefix the event's own context names.
	/// </summary>
	private static bool TryVoiceLine( string name, string context, out string codename, out string line )
	{
		// The caller has already taken "hero_" off the context; stripping it twice shortened every codename.
		codename = context;
		line = null;
		if ( codename.Length == 0 || !name.StartsWith( codename + "_", StringComparison.OrdinalIgnoreCase ) )
			return false;

		line = name[(codename.Length + 1)..];
		return true;
	}

	/// <summary>How many trailing tokens the longest playback kind the corpus spells takes, or 0 when none matches.</summary>
	private static int LongestKind( List<string> tokens, HashSet<string> kinds )
	{
		var longest = 0;
		foreach ( var kind in kinds )
		{
			var parts = kind.Split( '_' );
			if ( parts.Length <= longest || parts.Length > tokens.Count )
				continue;

			var matches = true;
			for ( var i = 0; i < parts.Length && matches; i++ )
				matches = tokens[tokens.Count - parts.Length + i].Equals( parts[i], StringComparison.OrdinalIgnoreCase );
			if ( matches )
				longest = parts.Length;
		}

		return longest;
	}
}

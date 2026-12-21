using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Deadlock;

/// <summary>
/// One of Deadlock's loose localisation tables (the game's
/// <c>game/citadel/resource/localization/&lt;group&gt;/&lt;group&gt;_english.txt</c>) as the mount serves it, at
/// <c>mount://citadel/localization/&lt;group&gt;</c>: the game's own words, by token. The VData names a token
/// (<c>#citadel_ability_hook_desc</c>) and <see cref="Say"/> answers the text the game draws for it.
/// </summary>
public sealed class DeadlockLocalization : GameResource
{
	/// <summary>The token table, key straight out of the file.</summary>
	[Hide]
	public Dictionary<string, string> Tokens { get; set; } = [];

	// The groups a tooltip draws from, in the order its text is looked up: the descriptions and upgrade lines are
	// the hero files', the attribute labels and binding hints the shared ones'.
	static readonly string[] Groups =
	[
		"citadel_heroes", "citadel_main", "citadel_attributes", "citadel_gc_mod_names", "citadel_mods"
	];

	static readonly Dictionary<string, DeadlockLocalization> Loaded = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, string> Resolved = new( StringComparer.Ordinal );
	static readonly HashSet<string> Missed = new( StringComparer.Ordinal );

	// A tooltip formats its text on every draw, so a token naming a value or a binding that does not resolve would
	// repeat its line each frame it is hovered. Each distinct miss is named once.
	static readonly HashSet<string> FormatMisses = new( StringComparer.Ordinal );
	static bool FirstMiss( string key )
	{
		lock ( FormatMisses )
			return FormatMisses.Add( key );
	}

	/// <summary>A mounted table by its group, e.g. <c>citadel_main</c>, or null.</summary>
	public static DeadlockLocalization Find( string group )
	{
		if ( string.IsNullOrWhiteSpace( group ) )
			return null;

		lock ( Loaded )
		{
			if ( Loaded.TryGetValue( group, out var cached ) )
				return cached;
		}

		var table = GameResource.Load<DeadlockLocalization>( DeadlockMounts.Path( $"localization/{group}" ) );
		lock ( Loaded )
			Loaded[group] = table is { Tokens.Count: > 0 } ? table : null;

		return table is { Tokens.Count: > 0 } ? table : null;
	}

	/// <summary>
	/// The text a token names, with or without its leading <c>#</c>, from the first group that has it. Null when
	/// the install has no such table or no such token, which is logged once per token: a token that resolves to
	/// nothing is the mount's gap, not the player's.
	/// </summary>
	public static string Say( string token )
	{
		if ( string.IsNullOrWhiteSpace( token ) )
			return null;

		var key = token[0] == '#' ? token[1..] : token;
		lock ( Resolved )
		{
			if ( Resolved.TryGetValue( key, out var known ) )
				return known;
		}

		string text = null;
		foreach ( var group in Groups )
			if ( Find( group ) is { } table && table.Tokens.TryGetValue( key, out var found ) )
			{
				text = found;
				break;
			}

		if ( text is null )
		{
			lock ( Missed )
			{
				if ( !Missed.Add( key ) )
					return null;
			}

			Log.Warning( $"Deadlock text: no localisation token '{key}' in {string.Join( ", ", Groups )}." );
			return null;
		}

		lock ( Resolved )
			Resolved[key] = text;

		return text;
	}

	/// <summary>
	/// A token's text without the miss report, for a token the mount asks for by convention rather than one the
	/// game's data names: an ability with no <c>&lt;ability&gt;_t1_desc</c> uses its property upgrades instead.
	/// </summary>
	internal static string TrySay( string token )
	{
		if ( string.IsNullOrWhiteSpace( token ) )
			return null;

		var key = token[0] == '#' ? token[1..] : token;
		lock ( Resolved )
		{
			if ( Resolved.TryGetValue( key, out var known ) )
				return known;
		}

		foreach ( var group in Groups )
			if ( Find( group ) is { } table && table.Tokens.TryGetValue( key, out var found ) )
			{
				lock ( Resolved )
					Resolved[key] = found;
				return found;
			}

		return null;
	}

	/// <summary>
	/// A game hint by the command it belongs to: the <c>citadel_hotkeys_tooltip_&lt;command&gt;</c> token the
	/// keybind screen draws under the binding, e.g. <c>scoreboard</c>.
	/// </summary>
	internal static string Hint( string command ) => Say( "citadel_hotkeys_tooltip_" + command );

	/// <summary>
	/// A token's text as one line-per-paragraph string the HUD can wrap: the game's markup resolved and its
	/// <c>&lt;br&gt;</c> kept as a line break. <paramref name="values"/> answers <c>{s:Name}</c> placeholders from
	/// the VData the string belongs to; a placeholder it cannot answer is left out and logged with the token.
	/// </summary>
	internal static string Line( string token, Func<string, string> values = null )
	{
		if ( Say( token ) is not { Length: > 0 } text )
			return null;

		return Format( text, token, values );
	}

	/// <summary>
	/// A token the mount asks for by convention rather than one the game's data names: its text when the file has
	/// it, and no miss report when it does not.
	/// </summary>
	internal static string OptionalLine( string token, Func<string, string> values = null )
	{
		if ( TrySay( token ) is not { Length: > 0 } text )
			return null;

		return Format( text, token, values );
	}

	/// <summary>Any localisation string, formatted: the game's markup stripped, its placeholders answered.</summary>
	internal static string Format( string text, string source, Func<string, string> values = null )
	{
		text = text.Replace( "<br>", "\n", StringComparison.OrdinalIgnoreCase )
			.Replace( "<br/>", "\n", StringComparison.OrdinalIgnoreCase )
			.Replace( "<br />", "\n", StringComparison.OrdinalIgnoreCase );

		// The binding and inline-attribute functions resolve to the game's own key or attribute label.
		text = BindingFunction.Replace( text, match => Binding( match.Groups[1].Value ) ?? "" );
		text = AttributeFunction.Replace( text, match => AttributeLabel( match.Groups[1].Value ) );

		// A stat value the VData carries: the number the game prints in the sentence.
		text = ValueFunction.Replace( text, match =>
		{
			if ( values?.Invoke( match.Groups[1].Value ) is { Length: > 0 } value )
				return value;

			if ( FirstMiss( $"value\u0001{source}\u0001{match.Groups[1].Value}" ) )
				Log.Warning( $"Deadlock text: '{source}' names the value '{match.Groups[1].Value}', which its VData has no property for." );
			return "";
		} );

		// Every other function template is a live counter (souls, timers, plurals) this panel has no figure for.
		text = Unanswered.Replace( text, match =>
		{
			if ( FirstMiss( $"template\u0001{source}\u0001{match.Value}" ) )
				Log.Warning( $"Deadlock text: '{source}' holds the live template {match.Value}." );
			return "";
		} );

		text = Tag.Replace( text, "" );
		text = Spacing.Replace( text, " " ).Replace( " .", "." ).Replace( " ,", "," ).Trim();
		return text;
	}

	static readonly Regex BindingFunction = new( @"\{g:citadel_binding:'([A-Za-z0-9_.]+)'\}", RegexOptions.CultureInvariant );
	static readonly Regex AttributeFunction = new( @"\{g:citadel_inline_attribute:'([A-Za-z0-9_]+)'\}", RegexOptions.CultureInvariant );
	static readonly Regex ValueFunction = new( @"\{s:([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant );
	static readonly Regex Unanswered = new( @"\{[a-z]:[^}]*\}", RegexOptions.CultureInvariant );
	static readonly Regex Tag = new( @"<[^>]+>", RegexOptions.CultureInvariant );
	static readonly Regex Spacing = new( @"[ \t\r\f\v]+", RegexOptions.CultureInvariant );

	/// <summary>
	/// The key the game prints for a binding function: the mount's own key for the verb, so a rebind shows the
	/// key the player actually holds. The commands a tooltip names are the DEFAULT template's in
	/// <c>cfg/citadel_keys.lst</c>, which the mount's binds follow.
	/// </summary>
	internal static string Binding( string command )
	{
		// The game names its breakpoints' own copies of a command with a template prefix ("Default.PurchaseQuickbuy").
		if ( command.StartsWith( "Default.", StringComparison.OrdinalIgnoreCase ) )
			command = command["Default.".Length..];

		foreach ( var verb in HeroBinds.All )
			if ( CommandOf( verb ) is { } name && string.Equals( name, command, StringComparison.OrdinalIgnoreCase ) )
				return KeyLabel( verb );

		return command switch
		{
			// The mount holds the scoreboard on TAB, the game's own Scoreboard key, and quickbuy on G.
			"Scoreboard" => "TAB",
			"PurchaseQuickbuy" => "G",
			"OpenHeroSheet" => "B",
			"ExtraInfo" => "ALT",
			_ => Missing( command )
		};

		static string Missing( string name )
		{
			if ( FirstMiss( $"binding\u0001{name}" ) )
				Log.Warning( $"Deadlock text: the game's '{name}' binding has no key in the mount." );
			return null;
		}
	}

	// The game's command name for a mount verb, where the two are the same key: the DEFAULT template's names.
	static string CommandOf( HeroBinds.Verb verb ) => verb.Name switch
	{
		"jump" => "Jump",
		"dash" => "Roll",
		"duck" => "Crouch",
		"zoom" => "ADS",
		"reload" => "Reload",
		"melee" => "AbilityMelee",
		"parry" => "HeldItem",
		"use" => "Interact",
		"ability1" => "Ability1",
		"ability2" => "Ability2",
		"ability3" => "Ability3",
		"ability4" => "Ability4",
		"item1" => "Item1",
		"item2" => "Item2",
		"item3" => "Item3",
		"item4" => "Item4",
		"ping" => "Ping",
		_ => null
	};

	// A verb's key as the plate draws it: the host action's physical button where the mount reads an action, the
	// raw key otherwise, uppercased the way the game's glyphs are.
	static string KeyLabel( HeroBinds.Verb verb )
	{
		var (actions, keys) = HeroBinds.Parse( verb );
		if ( keys.Length > 0 )
			return string.Join( '+', keys ).ToUpperInvariant();

		foreach ( var action in actions )
			if ( Input.GetButtonOrigin( action ) is { Length: > 0 } origin )
				return origin.ToUpperInvariant();

		return null;
	}

	/// <summary>
	/// An attribute's own label (<c>AbilityCastRange_label</c>): the words the game puts beside a property's number.
	/// </summary>
	internal static string AttributeLabel( string attribute )
	{
		if ( string.IsNullOrEmpty( attribute ) )
			return "";

		if ( Find( "citadel_attributes" )?.Tokens.TryGetValue( attribute + "_label", out var label ) == true )
			return label;

		// The inline attributes a description names are the icon set's names (SpiritIcon, SoulsIcon), not
		// properties; the game draws a glyph there and the mount has its words to fall back on.
		return attribute switch
		{
			"SpiritIcon" => "Spirit",
			"SoulsIcon" => Say( "Citadel_Scoreboard_Souls" ) ?? "Souls",
			_ => attribute
		};
	}

	/// <summary>An attribute's unit, where its label does not already carry one (<c>AbilityCastRange_postfix</c> "m").</summary>
	internal static string AttributePostfix( string attribute )
		=> Find( "citadel_attributes" )?.Tokens.TryGetValue( attribute + "_postfix", out var postfix ) == true ? postfix : "";
}

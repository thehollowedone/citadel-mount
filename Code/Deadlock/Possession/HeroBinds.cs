using System;
using System.Collections.Generic;
using System.Linq;

namespace Deadlock;

/// <summary>
/// Hero verbs and where their input comes from while a player possesses a hero. Every verb reads the host game's
/// input actions by default - the names below are the Sandbox game's own actions (its ProjectSettings/Input.config),
/// and the engine matches action names without case, so the deadlockmount project's own set resolves the same way.
/// Because the verbs are actions, whatever keys the player has rebound in the game's settings already apply; a mount
/// convar (citadel_bind_*) only has to override a verb with another action name, or with raw keys joined by '+'.
/// </summary>
/// <remarks>
/// The convars live in the mount's assembly (engine BaseGameMount: cvars declared there exist while the mount is
/// mounted), and <see cref="Read"/> is the delegate the mount installs to hand their values over.
/// </remarks>
public static class HeroBinds
{
	/// <summary>One verb: its convar suffix and the actions it reads when nothing overrides it.</summary>
	internal readonly struct Verb( string name, string[] defaultActions )
	{
		public readonly string Name = name;
		public readonly string[] DefaultActions = defaultActions;
		public string ConVar => "citadel_bind_" + Name;
	}

	internal static readonly Verb Jump = new( "jump", ["Jump"] );
	internal static readonly Verb Dash = new( "dash", ["Run"] );
	internal static readonly Verb Duck = new( "duck", ["Duck"] );
	internal static readonly Verb Attack = new( "attack", ["attack1", "attack2"] );
	internal static readonly Verb Primary = new( "primary", ["attack1"] );
	// Stock Sandbox has no Melee action, so melee falls through to secondary attack; a project that defines
	// Melee (the deadlockmount project does) gets both.
	internal static readonly Verb Melee = new( "melee", ["Melee", "attack2"] );
	internal static readonly Verb Reload = new( "reload", ["Reload"] );
	internal static readonly Verb Use = new( "use", ["Use"] );
	// Zoom has no host action in Sandbox; it stays unbound there unless citadel_bind_zoom names a key.
	internal static readonly Verb Zoom = new( "zoom", ["Zoom"] );
	internal static readonly Verb Ability1 = new( "ability1", ["Slot1"] );
	internal static readonly Verb Ability2 = new( "ability2", ["Slot2"] );
	internal static readonly Verb Ability3 = new( "ability3", ["Slot3"] );
	internal static readonly Verb Ability4 = new( "ability4", ["Slot4"] );
	// The item actives have no host actions; they stay unbound until citadel_bind_item1..4 name a key.
	internal static readonly Verb Item1 = new( "item1", [] );
	internal static readonly Verb Item2 = new( "item2", [] );
	internal static readonly Verb Item3 = new( "item3", [] );
	internal static readonly Verb Item4 = new( "item4", [] );
	// Empty defaults: eject answers to holding use instead, unless bound.
	internal static readonly Verb Eject = new( "eject", [] );

	internal static readonly Verb[] All = [Jump, Dash, Duck, Attack, Primary, Melee, Reload, Use, Zoom, Ability1, Ability2, Ability3, Ability4, Item1, Item2, Item3, Item4, Eject];

	/// <summary>Set by the mount on mount; reads one of the convars above. Null leaves every verb at its default.</summary>
	public static Func<string, string> Read;

	private static HashSet<string> _actionNames;

	/// <summary>The host game's action names, matched without case, the way the engine resolves them.</summary>
	private static bool IsAction( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		_actionNames ??= new HashSet<string>( Input.ActionNames.Select( x => x.ToLowerInvariant() ), StringComparer.Ordinal );
		return _actionNames.Contains( name.ToLowerInvariant() );
	}

	/// <summary>Splits a verb's value into the actions it ORs and the raw keys it ANDs.</summary>
	private static (string[] Actions, string[] Keys) BindValue( Verb verb, string value )
	{
		value = value?.Trim();
		if ( string.IsNullOrWhiteSpace( value ) )
			return (verb.DefaultActions, []);

		if ( IsAction( value ) )
			return ([value], []);

		return ([], value.Split( '+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries )
			.Select( x => x.ToLowerInvariant() )
			.ToArray());
	}

	/// <summary>How a verb reads right now, from the mount's convars (or its default actions).</summary>
	internal static (string[] Actions, string[] Keys) Parse( Verb verb ) => BindValue( verb, Read?.Invoke( verb.ConVar ) );

	/// <summary>A whole bind table, parsed once per possession from the possessor's own convar values.</summary>
	internal sealed class Table
	{
		private readonly Dictionary<string, (string[] Actions, string[] Keys)> _verbs = [];

		/// <summary>Overrides in <c>verb:value;verb:value</c> form, as the possessor's machine serialized them.</summary>
		public Table( string overrides )
		{
			foreach ( var part in (overrides ?? "").Split( ';' ) )
			{
				var split = part.IndexOf( ':' );
				if ( split <= 0 ) continue;

				var name = part[..split].Trim();
				foreach ( var verb in All )
				{
					if ( !string.Equals( verb.Name, name, StringComparison.OrdinalIgnoreCase ) )
						continue;

					_verbs[verb.Name] = BindValue( verb, part[(split + 1)..] );
					break;
				}
			}
		}

		private (string[] Actions, string[] Keys) Bind( Verb verb )
			=> _verbs.TryGetValue( verb.Name, out var bound ) ? bound : Parse( verb );

		/// <summary>Whether the connection is holding the verb: any of its actions down, or all of its keys down.</summary>
		public bool Down( Connection connection, Verb verb )
		{
			var (actions, keys) = Bind( verb );
			foreach ( var action in actions )
				if ( connection.Down( action ) )
					return true;

			return keys.Length > 0 && connection.KeyDown( keys );
		}

		/// <summary>Whether the connection pressed the verb during this update.</summary>
		public bool Pressed( Connection connection, Verb verb )
		{
			var (actions, keys) = Bind( verb );
			foreach ( var action in actions )
				if ( connection.Pressed( action ) )
					return true;

			return keys.Length > 0 && connection.KeyPressed( keys );
		}

		/// <summary>Whether the local player holds the verb: what a possessor's own machine checks for its camera.</summary>
		public bool LocalDown( Verb verb )
		{
			var (actions, keys) = Bind( verb );
			foreach ( var action in actions )
				if ( Input.Down( action, false ) )
					return true;

			if ( keys.Length == 0 )
				return false;

			foreach ( var key in keys )
				if ( !Input.Keyboard.Down( key ) )
					return false;

			return true;
		}
	}
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Deadlock;

/// <summary>
/// The hero's verbs and the keys they answer to while a player possesses it. The keys are Deadlock's own, read
/// from the user's physical buttons, not from the host game's input actions. The actions are what the sandbox
/// uses for the same keys, and the engine treats a cleared action as overriding the physical input for that
/// sample - so a verb routed through one would either be doubled (the sandbox answering too) or, once cleared
/// to stop the sandbox, gone from the command the host reads. The buttons are a separate field of that command.
/// </summary>
/// <remarks>
/// <para>
/// Source of the keys: Deadlock's <c>cfg/citadel_keys.lst</c> inside <c>pak01_dir.vpk</c>, whose <c>Templates</c>
/// / <c>DEFAULT</c> block is the client's shipped "command -> key" table (the same file the settings screen
/// resets to). Each verb below names the game's own command in its comment. The engine's <c>+jump</c>,
/// <c>+attack</c> and <c>+attack2</c> are not in that table - the client registers them, the engine binds them -
/// so those three keep the engine's defaults.
/// </para>
/// <para>
/// A verb also carries <see cref="Verb.DefaultActions"/>: the host game's actions for the same verb, which is the
/// gamepad's route (a controller's buttons only reach the game as actions). Those are kept only for the verbs the
/// sandbox does not claim for itself, see <see cref="SandboxActions"/>, so a controller keeps firing, jumping,
/// dashing, crouching, reloading and zooming while abilities, melee and items are keyboard-and-mouse only.
/// </para>
/// <para>
/// A mount convar (<c>citadel_bind_*</c>) overrides a verb with another action name, or with raw keys joined
/// by '+'.
/// </para>
/// </remarks>
public static class HeroBinds
{
	/// <summary>One verb: its convar suffix, the game's keys for it, and the host actions that also drive it.</summary>
	internal readonly struct Verb( string name, string[] defaultKeys, string[] defaultActions = null )
	{
		public readonly string Name = name;

		/// <summary>The game's keys, each one button or buttons joined by '+' (ALT+1 is alt then 1).</summary>
		public readonly string[] DefaultKeys = defaultKeys;

		/// <summary>The host game's actions for this verb - the gamepad's buttons, and a project's own rebinds.</summary>
		public readonly string[] DefaultActions = defaultActions ?? [];

		public string ConVar => "citadel_bind_" + Name;
	}

	// Deadlock's keys, from cfg/citadel_keys.lst (Templates/DEFAULT), unless the comment says otherwise.
	internal static readonly Verb Jump = new( "jump", ["space"], ["Jump"] );                     // +jump, engine default
	internal static readonly Verb Dash = new( "dash", ["shift"], ["Run"] );                      // Roll -> +in_innate1
	internal static readonly Verb Duck = new( "duck", ["ctrl"], ["Duck"] );                      // Crouch -> +duck
	internal static readonly Verb Attack = new( "attack", ["mouse1"], ["attack1"] );             // Attack -> +attack
	internal static readonly Verb Primary = new( "primary", ["mouse1"], ["attack1"] );           // Attack -> +attack
	internal static readonly Verb Zoom = new( "zoom", ["mouse2"], ["Zoom"] );                     // ADS -> +attack2
	internal static readonly Verb Reload = new( "reload", ["r"], ["Reload"] );                   // Reload -> +reload
	// AbilityMelee -> +in_weapon1. The sandbox's own Q action (SpawnMenu in stock Sandbox) is cleared while a
	// hero is possessed, so melee has no action source: holding the key is the game's heavy melee either way.
	internal static readonly Verb Melee = new( "melee", ["q"] );
	internal static readonly Verb Parry = new( "parry", ["f"] );  // HeldItem -> +in_ability_held
	// Interact -> citadel_hideout_use (E). In a match the game binds nothing to it; the mount uses the same
	// key, held, to leave the hero.
	internal static readonly Verb Use = new( "use", ["e"] );
	internal static readonly Verb Ability1 = new( "ability1", ["1"] );                            // Ability1 -> +in_ability1
	internal static readonly Verb Ability2 = new( "ability2", ["2"] );                            // Ability2 -> +in_ability2
	internal static readonly Verb Ability3 = new( "ability3", ["3"] );                            // Ability3 -> +in_ability3
	internal static readonly Verb Ability4 = new( "ability4", ["4"] );                            // Ability4 -> +in_ability4
	internal static readonly Verb Item1 = new( "item1", ["z"] );                                  // Item1 -> +in_item1
	internal static readonly Verb Item2 = new( "item2", ["x"] );                                  // Item2 -> +in_item2
	internal static readonly Verb Item3 = new( "item3", ["c"] );                                  // Item3 -> +in_item3
	internal static readonly Verb Item4 = new( "item4", ["v"] );                                  // Item4 -> +in_item4
	// AbilityUpgrade1-4 -> trainorupgradeability 1-4, ALT plus the ability's own key. ALT is a physical button
	// here, not the game's ExtraInfo action, so the pair rides the command the way the digit alone does.
	internal static readonly Verb Upgrade1 = new( "upgrade1", ["alt+1"] );
	internal static readonly Verb Upgrade2 = new( "upgrade2", ["alt+2"] );
	internal static readonly Verb Upgrade3 = new( "upgrade3", ["alt+3"] );
	internal static readonly Verb Upgrade4 = new( "upgrade4", ["alt+4"] );
	// Deadlock binds nothing here; a mount convar is the only way to bind them. Eject answers to holding use.
	internal static readonly Verb Eject = new( "eject", [] );
	// Ping (Long Hold) Comms Wheel -> +in_ability_ping, on MOUSE3. Its tap-only twin, InstantPing
	// (+in_ability_instant_ping), ships bound to NONE and the mount reads no verb for it.
	internal static readonly Verb Ping = new( "ping", ["mouse3"] );

	internal static readonly Verb[] All = [Jump, Dash, Duck, Attack, Primary, Melee, Parry, Reload, Use, Zoom, Ability1, Ability2, Ability3, Ability4, Item1, Item2, Item3, Item4, Upgrade1, Upgrade2, Upgrade3, Upgrade4, Eject, Ping];

	/// <summary>The four signature verbs in slot order: ability1 is signature 1, on down to ability4.</summary>
	internal static readonly Verb[] Abilities = [Ability1, Ability2, Ability3, Ability4];

	/// <summary>The four upgrade verbs in slot order: upgrade1 trains or buys into the hero's first slot.</summary>
	internal static readonly Verb[] Upgrades = [Upgrade1, Upgrade2, Upgrade3, Upgrade4];

	/// <summary>
	/// The host game's actions a possessed hero takes over: clearing them leaves the sandbox nothing to answer
	/// to on those keys. Each is a collision with a verb above - the list only holds names the project defines,
	/// so the stock Sandbox names resolve there and vanish here.
	/// </summary>
	private static readonly string[] SandboxActions =
	[
		// 1-0, the wheel and the thumb buttons: the sandbox's weapon and tool hotbar, against the hero's
		// abilities (1-4) and, since a hero has no hotbar of its own, every other slot key too.
		"Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "Slot0",
		"SlotPrev", "SlotNext",
		"SpawnMenu",   // Q in stock Sandbox: the hero's melee
		"Menu",        // Q in this mount's own Input.config, which is the same key as its Melee action
		"ToolMenu",    // mouse3 in stock Sandbox, and Deadlock's ping and alt-cast modifier: the hero's ping
		               // wheel reads the button itself (HeroBinds.Ping), so the sandbox's tool menu still goes
		"Noclip",      // V in stock Sandbox: the hero's fourth item active
		"Undo",        // Z: the hero's first item
		"InspectMenu", // C in stock Sandbox: the hero's third item
		"View",        // B in stock Sandbox, C in the mount: Deadlock's hero sheet key
		"Flashlight",  // F: the game's parry / throw held item, HeldItem -> +in_ability_held
		"Drop",        // G: the game's quick buy
		"Use",         // E: Deadlock's interact, and the hold that leaves the hero
		"Voice",       // X in stock Sandbox: the hero's second item. The engine's push-to-talk reads this
		               // action too (VoiceChat.CanListen), so leaving it live opens the microphone on the key.
	];

	/// <summary>Reads one of the convars above; null leaves every verb at its default.</summary>
	public static Func<string, string> Read;

	private static HashSet<string> _actionNames;
	private static int _actionNameCount = -1;

	/// <summary>
	/// A verb's convar value right now. The mount answers for the verbs it declares; anything it doesn't know
	/// reads straight from the console.
	/// </summary>
	internal static string Value( Verb verb ) => Read?.Invoke( verb.ConVar ) ?? ConsoleSystem.GetValue( verb.ConVar, "" );

	/// <summary>
	/// The host game's action names, matched without case, the way the engine resolves them. Rebuilt when the
	/// table's size changes: a mount is loaded into whatever game is running, and the set cached for one game's
	/// settings would leave the next game's keys - the spawn menu, noclip, undo - answering the hero.
	/// </summary>
	private static HashSet<string> ActionNames()
	{
		var count = 0;
		foreach ( var _ in Input.ActionNames ) count++;

		if ( _actionNames is null || count != _actionNameCount )
		{
			_actionNames = new HashSet<string>( Input.ActionNames, StringComparer.OrdinalIgnoreCase );
			_actionNameCount = count;
		}

		return _actionNames;
	}

	/// <summary>Whether the host game has an action by this name.</summary>
	private static bool IsAction( string name )
		=> !string.IsNullOrWhiteSpace( name ) && ActionNames().Contains( name );

	/// <summary>Splits a verb's value into the actions it ORs and the raw keys it ANDs.</summary>
	private static (string[] Actions, string[] Keys) BindValue( Verb verb, string value )
	{
		value = value?.Trim();
		if ( string.IsNullOrWhiteSpace( value ) )
			return (verb.DefaultActions, SplitKeys( verb.DefaultKeys ));

		if ( IsAction( value ) )
			return ([value], []);

		return ([], SplitKeys( [value] ));
	}

	/// <summary>
	/// A verb's keys as the engine's own buttons: a default is written in the same '+'-joined form a convar takes,
	/// so ALT+1 becomes the two buttons KeyPressed pairs and never the single name "alt+1" nothing answers to.
	/// </summary>
	private static string[] SplitKeys( string[] joined ) => joined
		.SelectMany( key => key.Split( '+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries ) )
		.Select( key => key.ToLowerInvariant() )
		.ToArray();

	/// <summary>How a verb reads right now, from the mount's convars (or its default keys and actions).</summary>
	internal static (string[] Actions, string[] Keys) Parse( Verb verb ) => BindValue( verb, Value( verb ) );

	/// <summary>
	/// Takes the sandbox's own binds off the keys a possessed hero is holding: the sandbox's components read
	/// these actions in their own input pass and update, and clearing the action is the only handle the engine
	/// gives a mount on them. The hero reads the physical buttons the same keys produce, so nothing it wants is
	/// in here - which is why the attack actions are not cleared: they are the gamepad's route to the gun.
	/// <para>
	/// A clear is one input sample: it sets the action's bit off and marks it cleared in the current context,
	/// both of which <c>Input.Context.Flip</c> undoes when the next sample is built, so the action is whole
	/// again on the first frame after the last call here - nothing has to hand it back and no key has to be
	/// pressed twice.
	/// </para>
	/// </summary>
	internal static void SuppressSandboxInput()
	{
		var names = ActionNames();
		// Actions not initialized yet (the first pass of a load) resolve nothing; ask again next pass.
		if ( names.Count == 0 )
			return;

		foreach ( var action in SandboxActions )
			if ( names.Contains( action ) )
				Input.Clear( action );
	}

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

		/// <summary>
		/// Whether the connection is holding the verb: any of its keys down (the game's own buttons, which the
		/// host reads from the user command), or all of its actions down (a gamepad's route to the same verb).
		/// </summary>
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

		/// <summary>
		/// The signature a press asks for: the first ability verb down, numbered from one, or 0 for none. The
		/// number is the slot's position plus one, so ability1 is signature 1 and reaches the hero's first slot.
		/// </summary>
		public int Signature( Connection connection )
		{
			for ( var i = 0; i < Abilities.Length; i++ )
				if ( Pressed( connection, Abilities[i] ) )
					return i + 1;

			return 0;
		}

		/// <summary>
		/// The signature an upgrade press names: the first upgrade verb pressed, numbered from one, or 0 for
		/// none. The game's key carries the slot in its own number, so the verb's position is the slot.
		/// </summary>
		public int Upgrade( Connection connection )
		{
			for ( var i = 0; i < Upgrades.Length; i++ )
				if ( Pressed( connection, Upgrades[i] ) )
					return i + 1;

			return 0;
		}

		/// <summary>Whether the local player holds the verb: what a possessor's own machine checks for its camera.</summary>
		public bool LocalDown( Verb verb )
		{
			var (actions, keys) = Bind( verb );
			foreach ( var action in actions )
				if ( Input.Down( action, false ) )
					return true;

			foreach ( var key in keys )
				if ( !Input.Keyboard.Down( key ) )
					return false;

			return keys.Length > 0;
		}
	}
}

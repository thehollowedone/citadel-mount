using System;

namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	[Property] public float HintFont { get; set; } = 20;
	[Property] public float ClockFont { get; set; } = 16;
	[Property] public float ClockWidth { get; set; } = 84;
	[Property] public float ClockHeight { get; set; } = 22;
	[Property] public float ClockPadding { get; set; } = 6;
	[Property] public float ClockTop { get; set; } = 10;
	[Property] public float ClockRadius { get; set; } = 4;
	[Property] public Color ClockBackground { get; set; } = new( 0, 0, 0, .7f );
	[Property] public Color HintBackground { get; set; } = new( 0, 0, 0, .8f );
}

internal static class DeadlockHud
{
	// Only replace the local controller's focused hint. Preserve metadata for other callers.
	private static bool Focused( Component owner, Component.IPressable.Event e ) =>
		!Application.IsDedicatedServer && !owner.Scene.IsEditor && owner.Scene.Camera.IsValid() &&
		e.Source is PlayerController { Active: true, IsProxy: false } pc && pc.Hovered == owner;

	internal static Component.IPressable.Tooltip? Tooltip( Component owner, Component.IPressable.Event e,
		Component.IPressable.Tooltip hint )
	{
		if ( !Focused( owner, e ) ) return hint;
		if ( Covered( owner ) ) return null;
		return string.IsNullOrWhiteSpace( ((PlayerController)e.Source).UseButton ) ? hint : null;
	}

	/// <summary>Whether the shop is up, which covers the HUD a prompt would draw on.</summary>
	internal static bool Covered( Component owner ) =>
		owner.GetComponentInParent<DeadlockStore>() is { CoversHud: true } ||
		owner.Scene.GetAllComponents<DeadlockStore>().Any( store => store.Active && store.CoversHud );

	internal static void Look( Component owner, Component.IPressable.Event e, string action )
	{
		if ( !Focused( owner, e ) || Covered( owner ) || !((Component.IPressable)owner).CanPress( e ) ) return;
		// A project that binds nothing to use keeps the engine's own tooltip, which the event still carries.
		var pc = (PlayerController)e.Source;
		if ( string.IsNullOrWhiteSpace( pc.UseButton ) && string.IsNullOrWhiteSpace( HeroBinds.Value( HeroBinds.Use ) ) ) return;
		DeadlockInteractPrompt.Draw( owner, [new DeadlockInteractPrompt.Row( Key( pc ), action )] );
	}

	/// <summary>
	/// The key that presses a pressable for this pawn, as a cap names it: the mount's
	/// <c>citadel_bind_use</c> when it names one, else the engine's use action — the one that runs the press.
	/// </summary>
	internal static string Key( Component source )
	{
		if ( !string.IsNullOrWhiteSpace( HeroBinds.Value( HeroBinds.Use ) ) )
		{
			var (actions, keys) = HeroBinds.Parse( HeroBinds.Use );
			if ( keys.Length > 0 ) return string.Join( '+', keys ).ToUpperInvariant();
			if ( actions.Length > 0 ) return (Input.GetButtonOrigin( actions[0] ) ?? actions[0]).ToUpperInvariant();
		}
		string binding = source is PlayerController { UseButton: { Length: > 0 } use } ? use : "Use";
		return (Input.GetButtonOrigin( binding ) ?? binding).ToUpperInvariant();
	}

	/// <summary>
	/// A hero verb's key as a cap names it, read from the mount's own bind: <c>citadel_bind_*</c> when it
	/// names a key or an action, else the game's shipped key for that verb.
	/// </summary>
	internal static string Key( HeroBinds.Verb verb )
	{
		var (actions, keys) = HeroBinds.Parse( verb );
		if ( keys.Length > 0 ) return string.Join( '+', keys ).ToUpperInvariant();
		return actions.Length > 0 ? (Input.GetButtonOrigin( actions[0] ) ?? actions[0]).ToUpperInvariant() : null;
	}

	/// <summary>Two verbs held together, as the round's own hold is written: "E + R" by default.</summary>
	internal static string Chord( HeroBinds.Verb first, HeroBinds.Verb second )
	{
		string a = Key( first ), b = Key( second );
		if ( string.IsNullOrEmpty( a ) ) return b;
		if ( string.IsNullOrEmpty( b ) ) return a;
		return $"{a} + {b}";
	}

	/// <summary>A line of the mount's own status text, with the key prompt when it names one.</summary>
	internal static void Prompt( Component owner, string action, string key = null, float y = .72f )
	{
		if ( string.IsNullOrWhiteSpace( action ) ) return;
		DeadlockInteractPrompt.Draw( owner, [new DeadlockInteractPrompt.Row( key, action )], y );
	}
}

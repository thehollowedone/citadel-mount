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
	[Property] public float KeyFont { get; set; } = 16;
	[Property] public Color HintBackground { get; set; } = new( 0, 0, 0, .8f );
	[Property] public Color KeyBackground { get; set; } = new( .2f, .2f, .2f );
	[Property] public float KeyRadius { get; set; } = 3;
	[Property] public Color ShopAccent { get; set; } = new( 1, .75f, .31f );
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
		if ( owner.GetComponentInParent<DeadlockStore>()?.CoversHud == true ) return null;
		return string.IsNullOrWhiteSpace( ((PlayerController)e.Source).UseButton ) ? hint : null;
	}

	internal static void Look( Component owner, Component.IPressable.Event e, string action )
	{
		if ( !Focused( owner, e ) || owner.GetComponentInParent<DeadlockStore>()?.CoversHud == true ||
			!((Component.IPressable)owner).CanPress( e ) ) return;
		string binding = ((PlayerController)e.Source).UseButton;
		if ( !string.IsNullOrWhiteSpace( binding ) )
			Prompt( owner, action, Input.GetButtonOrigin( binding ) ?? binding, .56f );
	}

	internal static void Prompt( Component owner, string action, string key = null, float y = .72f, bool shop = false )
	{
		var camera = owner.Scene.Camera;
		if ( !camera.IsValid() || Screen.Width <= 0 || Screen.Height <= 0 || string.IsNullOrWhiteSpace( action ) ) return;
		var theme = owner.GetComponent<DeadlockEncounters>() ?? owner.GetComponentInParent<DeadlockEncounters>();
		var paper = new Color( .953f, .941f, .906f );
		var ink = new Color( .09f, .075f, .07f );
		var accent = shop ? theme?.ShopAccent ?? new Color( 1, .659f, .149f ) : theme?.KeyBackground ?? new Color( .2f, .2f, .2f );
		bool keyed = !string.IsNullOrWhiteSpace( key );
		float scale = Math.Min( Screen.Width / 640f, Math.Min( Screen.Height / 900f, 2f ) );
		var label = new TextRendering.Scope( action, paper, (theme?.HintFont ?? 21) * scale, "Inter", 700 );
		var button = new TextRendering.Scope( key?.ToUpperInvariant() ?? "", shop ? ink : paper, (theme?.KeyFont ?? 16) * scale, "Inter", 800 );
		float cap = keyed ? Math.Max( 28 * scale, button.Measure().x + 14 * scale ) : 0;
		float width = label.Measure().x + cap + (keyed ? 34 : 28) * scale;
		var origin = new Vector2( (Screen.Width - width) * .5f, Screen.Height * y );
		var canvas = camera.Hud;
		canvas.DrawRect( new Rect( origin + new Vector2( 0, -20 * scale ), new Vector2( width, 40 * scale ) ),
			theme?.HintBackground ?? new Color( 0, 0, 0, .8f ), new Vector4( 20 * scale ) );
		if ( keyed )
		{
			canvas.DrawRect( new Rect( origin + new Vector2( 11, -14 ) * scale, new Vector2( cap, 28 * scale ) ),
				accent, new Vector4( (theme?.KeyRadius ?? 4) * scale ) );
			canvas.DrawText( button, origin + new Vector2( 11 * scale + cap * .5f, 0 ), TextFlag.Center );
		}
		canvas.DrawText( label, origin + new Vector2( keyed ? cap + 18 * scale : 14 * scale, 0 ), TextFlag.LeftCenter );
	}
}

using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The cast bar, from hud_castbars.vcss with hud.vcss' own #hud_castbars rule: a .castbar plate at
/// #000000aa, #cast_progress filling it from the left in #B2A333FF, the 30px uppercase title and .hint's
/// 14px line, which only the casts a player can cancel show.
///
/// The bar is whatever cast is running or pending: <see cref="DeadlockHero.CastProgress"/>, which the ability
/// runner answers with the delay before a cast point, or a running cast with a length the player waits
/// through. hud_castbar_entry.vxml names the title {s:ability_name} over the plate and gives the hint as
/// "Press SPACE to cancel"; the title is the ability's own where the VData names it and the shipped key
/// otherwise. The game marks a cast delay .cast_delay, which reveals the hint the way .channeling does, but no
/// delay in the mount takes a cancel press, so the hint stays with the channel.
/// </summary>
internal sealed class DeadlockCastBar
{
	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		if ( hero.CastProgress is not { } progress ) return;
		var (name, elapsed, total, channeling) = progress;
		if ( total <= 0f ) return;

		var plate = DeadlockHudLayout.CastBar( viewport, scale );
		float radius = DeadlockHudStyle.CastBarRadius * DeadlockHudStyle.RootScale( viewport );
		hud.DrawRect( plate, DeadlockHudStyle.CastBarBacker, new Vector4( radius ) );

		float share = Math.Clamp( elapsed / total, 0f, 1f );
		if ( share > 0f )
			hud.DrawRect( new Rect( plate.Left, plate.Top, plate.Width * share, plate.Height ),
				DeadlockHudStyle.CastBarProgress, new Vector4( radius ) );

		float root = DeadlockHudStyle.RootScale( viewport );
		hud.DrawText( new TextRendering.Scope( Title( name ), Color.White, DeadlockHudStyle.CastBarNameFont * root, "Inter", 600 ),
			new Rect( plate.Left + DeadlockHudStyle.CastBarNameInset * root, plate.Top,
				plate.Width - DeadlockHudStyle.CastBarNameInset * root, plate.Height ), TextFlag.LeftCenter );

		// .channeling .cancel_hint, at the plate's bottom-left.
		if ( channeling )
			hud.DrawText( new TextRendering.Scope( "CANCEL", Color.White, DeadlockHudStyle.CastBarHintFont * root, "Inter", 600 ),
				new Rect( plate.Left + DeadlockHudStyle.CastBarHintLeft * root,
					plate.Bottom - DeadlockHudStyle.CastBarHintBottom * root - DeadlockHudStyle.CastBarHintFont * root * 1.2f,
					plate.Width - DeadlockHudStyle.CastBarHintLeft * root, DeadlockHudStyle.CastBarHintFont * root * 1.2f ),
				TextFlag.LeftBottom );
	}

	static string Title( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return "";
		const string slotPrefix = "citadel_ability_";
		if ( key.StartsWith( slotPrefix, StringComparison.OrdinalIgnoreCase ) ) key = key[slotPrefix.Length..];
		else if ( key.StartsWith( "ability_", StringComparison.OrdinalIgnoreCase ) ) key = key[8..];
		return key.Replace( '_', ' ' ).ToUpperInvariant();
	}
}

using System;

namespace Deadlock;

/// <summary>
/// The authored HUD chrome values, read out of Deadlock's compiled panorama styles
/// (citadel_base_styles, citadel_hud_top_bar, hud_health, hud_gold_and_ap_container,
/// citadel_hud_ability_button) with the mount's own resource readers. Each constant names its selector.
/// </summary>
internal static class DeadlockHudStyle
{
	// citadel_base_styles @defines.
	internal static readonly Color OffWhite = new( 1f, .937f, .843f ); // #FFEFD7
	internal static readonly Color OffBlack = new( .063f, .075f, .051f ); // #10130D
	internal static readonly Color Shard = new( .6f, 1f, .839f ); // #99FFD6
	internal static readonly Color Gold = new( 1f, .929f, .475f ); // #FFED79
	internal static readonly Color Enemy = new( 1f, .253f, .051f ); // #FF410D
	// unit_status_v2 @defines, the team tints the mount's other HUD already uses.
	internal static readonly Color Team1 = new( .906f, .714f, .349f ); // #E7B659
	internal static readonly Color Team2 = new( .357f, .475f, .902f ); // #5B79E6

	// citadel_hud_top_bar: .GameClock background-color #00000090, and the TimeLow/TimeCritical
	// pulse keyframes the clock panel swaps between.
	internal static readonly Color ClockBackground = new( 0, 0, 0, 144f / 255f );
	internal static readonly Color TimeLowPulse = new( .922f, .788f, .204f, 144f / 255f ); // #ebc93490
	internal static readonly Color TimeCriticalFrom = new( .42f, .043f, .043f, 144f / 255f ); // #6b0b0b90
	internal static readonly Color TimeCriticalPulse = new( 1f, .059f, .059f, 144f / 255f ); // #ff0f0f90

	/// <summary>
	/// The one scale the fixed chrome shares. The game's own HUD runs at ui-scale 120% on a 1080p
	/// viewport, which is what the round HUD's existing scale formula already lands on.
	/// </summary>
	internal static float ChromeScale( Vector2 viewport ) =>
		Math.Min( viewport.x / 540f, Math.Clamp( viewport.y / 900f, .9f, 2f ) );

	// The soul glyph, simplified from the game's icon_soul.vsvg outline the same way the unit-bar
	// bounty pill draws it, so the counter and the overhead pills show the one mark.
	internal static void SoulGlyph( Painter painter, Vector2 center, float width, float height )
	{
		float w = width * .5f, h = height * .5f, x = center.x, y = center.y;
		Span<Vector2> flame = stackalloc Vector2[7]
		{
			new Vector2( x + w * .55f, y - h ),
			new Vector2( x + w, y - h * .1f ),
			new Vector2( x + w * .55f, y + h * .85f ),
			new Vector2( x + w * .12f, y + h ),
			new Vector2( x - w * .6f, y + h * .55f ),
			new Vector2( x - w * .35f, y - h * .15f ),
			new Vector2( x - w * .05f, y - h * .55f )
		};
		painter.Polygon( flame );
	}
}

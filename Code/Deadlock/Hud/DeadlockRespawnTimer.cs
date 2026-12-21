using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The respawn countdown the death screen puts under the crosshair, from hud.vcss' own block:
/// <c>#respawn_timer</c> is 300 wide, bottom-aligned and centred with margin-bottom 160 and flow down;
/// <c>.respawn_timer_container</c> is the full 300x50 row in #FF5656, flowed right;
/// <c>.respawn_timer_col_right</c> is the 100-wide #141414 plate at the row's right, and
/// <c>.respawn_timer_col_left</c> carries the row's Image at its own right edge. <c>.respawn_text</c> is the
/// row's label — 24px sans bold at #000000ea, 15 in from the row's left — and <c>.respawn_number</c> the
/// countdown itself: 36px sansMono semi-bold at #E9E9E9, centred in that 100-wide plate. The label's words are
/// the game's own, <c>Citadel_Hud_RespawnIn</c> = "Respawn in:".
///
/// The one image the HUD ships for this is <c>panorama/images/hud/death_icon_png.vtex</c> — the icon
/// team_status.vcss' <c>#death_icon</c> draws beside a dead player's timer. hud.vcss gives the death row's
/// Image no size of its own, so it is drawn at the label's 24px type size.
///
/// The number is the hero's own respawn clock, seconds left, counted up as a whole second the way the game's
/// timer reads. The host counts the clock down in <c>DeadlockHero.UpdateVitals</c> and publishes it, so the
/// screen counts down on a client as well.
///
/// The death screen's own replay chrome, from hud.vcss: <c>.deathReplayBar</c> (full width, 10% tall, black,
/// collapsed by <c>.deathReplayActive</c>), <c>#death_replay_loading</c> (300x100, radius 8, #000000dd, its
/// label 24px yellow) and <c>#death_replay_noticeLower</c> (bottom-aligned, its label 50px red). The
/// <c>#deathReplayNoticeUpper</c> line the game carries is built in its hud script bundle and no stylesheet,
/// layout or compiled style sizes it, so the mount draws none of the three.
/// </summary>
internal static class DeadlockRespawnTimer
{
	// hud.vcss #respawn_timer.
	private const float PanelWidth = 300, RowHeight = 50, PanelBottom = 160;
	// .respawn_timer_container background-color, and .respawn_timer_col_right's 100-wide #141414.
	private static readonly Color RowPlate = new( 1f, 86f / 255f, 86f / 255f ); // #FF5656
	private static readonly Color NumberPlate = new( 20f / 255f, 20f / 255f, 20f / 255f ); // #141414
	private const float NumberColumn = 100;
	// .respawn_text: margin-left 15, font-size 24, font-weight bold, color #000000ea.
	private const float LabelFont = 24, LabelInset = 15;
	private static readonly Color LabelInk = new( 0f, 0f, 0f, 234f / 255f ); // #000000ea
	// .respawn_number: font-size 36, color #E9E9E9, font-family sansMono, font-weight semi-bold.
	private const float NumberFont = 36;
	private static readonly Color NumberInk = new( 233f / 255f, 233f / 255f, 233f / 255f ); // #E9E9E9

	private static Texture deathIcon;
	private static bool deathTried;

	public static void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		float remaining = hero.RespawnSeconds;
		if ( !(remaining > 0) ) return;

		float root = DeadlockHudStyle.RootScale( viewport );
		float width = PanelWidth * scale, height = RowHeight * scale;
		var band = DeadlockHudLayout.Band( viewport );
		var row = new Rect( band.Left + band.Width * .5f - width * .5f, viewport.y - PanelBottom * root - height,
			width, height );

		hud.DrawRect( row, RowPlate );
		float numberWidth = NumberColumn * scale;
		hud.DrawRect( new Rect( row.Right - numberWidth, row.Top, numberWidth, height ), NumberPlate );

		hud.DrawText( new TextRendering.Scope( "Respawn in:", LabelInk, LabelFont * scale, "Inter", 700 ),
			new Rect( row.Left + LabelInset * scale, row.Top, width - numberWidth - LabelInset * scale, height ),
			TextFlag.LeftCenter );

		if ( DeathIcon() is { } icon )
		{
			float size = LabelFont * scale;
			hud.DrawTexture( icon, new Rect( row.Right - numberWidth - size - 4 * scale, row.Top + (height - size) * .5f,
				size, size ), Color.White );
		}

		hud.DrawText( new TextRendering.Scope( ((int)MathF.Ceiling( remaining )).ToString(), NumberInk, NumberFont * scale, "Inter", 600 ),
			new Rect( row.Right - numberWidth, row.Top, numberWidth, height ), TextFlag.Center );

		if ( hero.Scene.GetSystem<DeadlockReplay>() is { OnOffer: true } replay )
			ReplayRow( hud, band, row, scale, replay );
	}

	// hud.vcss' .death_button_hint is the game's own row for this: an offBlack bar the width of the HUD, its
	// labels 24px bold 20 in from its left, no authored height and no authored colour. The words are the
	// game's own — #Citadel_Dead_ReplayDeath while the clip is on offer, #Citadel_Hud_DeathCam while it plays
	// — and the key is the DEFAULT template's ReplayDeath binding; the split between caption and key is the
	// mount's, since the row's contents come out of the hud script bundle. The game shows the row by class;
	// the mount draws the offered state and stacks it on the respawn plate, which is its own placement.
	static void ReplayRow( HudPainter hud, Rect band, Rect row, float scale, DeadlockReplay replay )
	{
		string caption = replay.Playing
			? DeadlockLocalization.OptionalLine( DeadlockReplay.CaptionPlaying )
			: DeadlockLocalization.OptionalLine( DeadlockReplay.Caption );
		if ( string.IsNullOrWhiteSpace( caption ) )
			return;

		float height = DeadlockHudStyle.DeathHintFont * scale, inset = DeadlockHudStyle.DeathHintInset * scale;
		var hint = new Rect( band.Left, row.Top - height, band.Width, height );
		hud.DrawRect( hint, DeadlockHudStyle.DeathHintPlate );

		float keyWidth = height;
		hud.DrawText( new TextRendering.Scope( caption, DeadlockHudStyle.OffWhite, height, "Inter", 700 ),
			new Rect( hint.Left + inset, hint.Top, hint.Width - inset * 2 - keyWidth, height ), TextFlag.LeftCenter );
		hud.DrawText( new TextRendering.Scope( DeadlockReplay.KeyLabel, DeadlockHudStyle.OffWhite, height, "Inter", 700 ),
			new Rect( hint.Right - inset - keyWidth, hint.Top, keyWidth, height ), TextFlag.RightCenter );
	}

	// The game's death icon, drawn only if this install ships it; an install without it says so once rather
	// than drawing a stand-in.
	static Texture DeathIcon()
	{
		if ( deathTried ) return deathIcon;
		deathTried = true;
		if ( Texture.Load( DeadlockMounts.Path( "panorama/images/hud/death_icon_png.vtex" ), false ) is { IsValid: true, IsError: false } icon )
			deathIcon = icon;
		else
			Log.Warning( "Respawn timer: the install ships no panorama/images/hud/death_icon_png.vtex, so the countdown draws without the death icon." );
		return deathIcon;
	}
}

/// <summary>
/// The respawn clock the death screen counts down. The value is the hero's own — declared in
/// DeadlockHero.Health.cs, the same partial class — and synced from the host, so the screen reads the clock the
/// respawn actually runs on instead of a second copy of the ramp, the net-worth penalty and the base penalty.
/// </summary>
public sealed partial class DeadlockHero
{
	public float RespawnSeconds => KnockedOut ? MathF.Max( 0f, Recovery ) : 0f;
}

using System;

namespace Deadlock;

/// <summary>
/// The key prompt Deadlock floats over an interactable, from the game's own layout and stylesheet: the
/// player's key in the orange plate, the action in uppercase orange under it, both on the accented bar.
/// panorama/layout/in_world_prompt_shop.vxml puts the shop's "CURIOSITY SHOP" over the key the client binds
/// to OpenHeroSheet, and the spawn-room and zipline prompts repeat the same parts at other sizes.
/// </summary>
internal static class DeadlockInteractPrompt
{
	/// <summary>One key and what it does. A null key draws the caption alone, as prompt_base does.</summary>
	internal readonly record struct Row( string Key, string Caption );

	/// <summary>The prompt's vertical centre as a share of the viewport: a line below the reticle.</summary>
	internal const float Anchor = .56f;

	internal static void Draw( Component owner, Row[] rows, float y = Anchor )
		=> Draw( owner.Scene, owner.GetComponent<DeadlockEncounters>() ?? owner.GetComponentInParent<DeadlockEncounters>(),
			rows, y );

	/// <summary>The same bar for a caller with no component of its own, such as the HUD's scene system.</summary>
	internal static void Draw( Scene scene, Row[] rows, float y = Anchor )
		=> Draw( scene, scene?.Get<DeadlockEncounters>(), rows, y );

	private static void Draw( Scene scene, DeadlockEncounters hud, Row[] rows, float y )
	{
		if ( scene is null ) return;
		var camera = scene.Camera;
		if ( !camera.IsValid() || Screen.Width <= 0 || Screen.Height <= 0 || rows is null || rows.Length == 0 ) return;

		float root = DeadlockHudStyle.RootScale( new Vector2( Screen.Width, Screen.Height ) );
		// The stylesheet's 80 cap over its 32 caption is drawn at the game's own on-screen hint size, the
		// one absolute number here; every other size is one of its ratios.
		float caption = Math.Max( 8f, (hud?.HintFont ?? 21f) * root );
		float cap = caption * (DeadlockHudStyle.PromptCap / DeadlockHudStyle.PromptCaption);
		float glyph = cap * (DeadlockHudStyle.PromptGlyph / DeadlockHudStyle.PromptCap);
		float radius = cap * (DeadlockHudStyle.PromptCapRadius / DeadlockHudStyle.PromptCap);
		float gap = caption * (DeadlockHudStyle.PromptCapGap / DeadlockHudStyle.PromptCaption);
		float pad = caption * .5f;
		float columnGap = cap * .35f;
		float line = caption * 1.2f;
		bool keyed = false;
		foreach ( var row in rows ) keyed |= !string.IsNullOrWhiteSpace( row.Key );

		TextRendering.Scope Scope( string text, Color tint, float size, int weight ) =>
			new( text, tint, size, "Inter", weight );
		float PlateWidth( string key ) => string.IsNullOrWhiteSpace( key ) ? 0
			: Math.Max( cap, Scope( key.ToUpperInvariant(), DeadlockHudStyle.PromptInk, glyph, 800 ).Measure().x + cap * .25f );
		float TextWidth( string text ) => string.IsNullOrWhiteSpace( text ) ? 0
			: Scope( text.ToUpperInvariant(), DeadlockHudStyle.PromptAccent, caption, 700 ).Measure().x;

		float widest = 0;
		foreach ( var row in rows ) widest = Math.Max( widest, Math.Max( PlateWidth( row.Key ), TextWidth( row.Caption ) ) );

		float width = rows.Length * widest + (rows.Length - 1) * columnGap + pad * 2;
		if ( width > Screen.Width * .6f )
		{
			float fit = Screen.Width * .6f / width;
			( caption, cap, glyph, radius, gap, pad, columnGap, line, widest ) = ( caption * fit, cap * fit,
				glyph * fit, radius * fit, gap * fit, pad * fit, columnGap * fit, line * fit, widest * fit );
			width *= fit;
		}

		float height = (keyed ? cap + gap : 0) + line + pad * 2;
		var size = new Vector2( width, height );
		var bar = new Rect( new Vector2( (Screen.Width - width) * .5f, Screen.Height * y - height * .5f ), size );
		var canvas = camera.Hud;
		canvas.DrawRect( bar, DeadlockHudStyle.PromptBacker, default );

		float top = bar.Top + pad;
		for ( int i = 0; i < rows.Length; i++ )
		{
			var row = rows[i];
			float left = bar.Left + pad + i * (widest + columnGap);
			if ( !string.IsNullOrWhiteSpace( row.Key ) )
			{
				var text = Scope( row.Key.ToUpperInvariant(), DeadlockHudStyle.PromptInk, glyph, 800 );
				float plate = Math.Max( cap, text.Measure().x + cap * .25f );
				var box = new Rect( left + (widest - plate) * .5f, top, plate, cap );
				canvas.DrawRect( box, DeadlockHudStyle.PromptAccent, new Vector4( radius ) );
				// .inputText's padding-top -8 lifts the glyph off the plate's centre.
				canvas.DrawText( text, box.Center - new Vector2( 0, cap * .1f ), TextFlag.Center );
			}

			if ( !string.IsNullOrWhiteSpace( row.Caption ) )
				canvas.DrawText( Scope( row.Caption.ToUpperInvariant(), DeadlockHudStyle.PromptAccent, caption, 700 ),
					new Vector2( left + widest * .5f, top + (keyed ? cap + gap : 0) + line * .5f ), TextFlag.Center );
		}
	}
}

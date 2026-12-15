using System;
using System.Globalization;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BindPrompts( DeadlockEncounters hud )
	{
		static string Value( string css, string selector, string field )
		{
			string result = "";
			foreach ( var rule in css.Split( '}' ) )
			{
				int brace = rule.IndexOf( '{' );
				if ( brace < 0 ) continue;
				var selectors = rule[..brace];
				// The first rule may follow @define declarations.
				selectors = selectors[(selectors.LastIndexOf( ';' ) + 1)..];
				if ( !selectors.Split( ',' ).Any( name => name.Trim() == selector ) ) continue;
				foreach ( var part in rule[(brace + 1)..].Split( ';' ) )
				{
					var pair = part.Split( ':', 2 );
					if ( pair.Length == 2 && pair[0].Trim() == field ) result = pair[1].Trim();
				}
			}
			return result;
		}
		static float Pixels( string text, float fallback ) =>
			text.EndsWith( "px", StringComparison.Ordinal ) &&
			float.TryParse( text[..^2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var px ) &&
			px is > 0 and <= 96 ? px : fallback;

		var hints = ReadPanelStyle( "panorama/styles/hud_hints.vcss_c" );
		var glyph = ReadPanelStyle( "panorama/styles/citadel_ui_keyboard_glyph.vcss_c" );
		var shop = ReadPanelStyle( "panorama/styles/in_world_prompt_shop.vcss_c" );
		hud.HintFont = Pixels( Value( hints, ".hintPanel", "font-size" ), hud.HintFont );
		hud.KeyRadius = Pixels( Value( glyph, ".KeyboardKeyGlyphContainer", "border-radius" ), hud.KeyRadius );
		string accent = Value( shop, ".inputTextContainer", "background-color" );
		if ( accent.StartsWith( "rgba(", StringComparison.Ordinal ) && accent.EndsWith( ')' ) &&
			accent[5..^1].Split( ',' ) is [var red, var green, var blue, _] &&
			byte.TryParse( red, out var r ) && byte.TryParse( green, out var g ) && byte.TryParse( blue, out var b ) )
			hud.ShopAccent = new Color( r / 255f, g / 255f, b / 255f );
	}
}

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
		hud.HintFont = Pixels( Value( hints, ".hintPanel", "font-size" ), hud.HintFont );
		static Color Background( string css, string selector, Color fallback )
		{
			var value = Value( css, selector, "background-color" );
			if ( value.StartsWith( '#' ) && value.Length is 4 or 7 or 9 )
				return Color.Parse( value ) ?? fallback;
			if ( value.StartsWith( "rgba(", StringComparison.Ordinal ) && value.EndsWith( ')' ) &&
				value[5..^1].Split( ',' ) is [var red, var green, var blue, var alpha] &&
				byte.TryParse( red, out var r ) && byte.TryParse( green, out var g ) && byte.TryParse( blue, out var b ) &&
				float.TryParse( alpha, NumberStyles.Number, CultureInfo.InvariantCulture, out var a ) && a is >= 0 and <= 1 )
				return new Color( r / 255f, g / 255f, b / 255f, a );
			return fallback;
		}
		hud.HintBackground = Background( hints, ".capLeft", hud.HintBackground );
		var top = ReadPanelStyle( "panorama/styles/citadel_hud_top_bar.vcss_c" );
		hud.ClockFont = Pixels( Value( top, ".GameTime", "font-size" ), hud.ClockFont );
		hud.ClockWidth = Pixels( Value( top, ".GameTime", "width" ), hud.ClockWidth );
		hud.ClockHeight = Pixels( Value( top, ".GameTime", "height" ), hud.ClockHeight );
		hud.ClockPadding = Pixels( Value( top, ".GameClock", "padding" ), hud.ClockPadding );
		hud.ClockTop = Pixels( Value( top, ".GameClock", "margin-top" ), hud.ClockTop );
		hud.ClockRadius = Pixels( Value( top, ".GameClock", "border-radius" ), hud.ClockRadius );
		hud.ClockBackground = Background( top, ".GameClock", hud.ClockBackground );
	}
}

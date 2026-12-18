using System;
using System.Globalization;
using System.Text;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private string ReadPanelStyle( string file )
	{
		if ( !Host.FileExists( file ) ) return "";
		var resource = new ResourceFile( Host.ReadFile( file ) );
		if ( resource.FindBlock( "DATA" ) is not { Size: > 6 and <= 1048576 } block ) return "";
		var data = resource.GetBlockData( block );
		// Each null-terminated dependency name has eight bytes of metadata.
		int count = data[4] | data[5] << 8;
		int start = 6;
		for ( int i = 0; i < count; i++ )
		{
			while ( start < data.Length && data[start] != 0 ) start++;
			start += 9;
			if ( start >= data.Length ) return "";
		}
		return Encoding.UTF8.GetString( data[start..] );
	}

	private void BindUnitStatus( DeadlockEncounters hud )
	{
		BindPrompts( hud );
		var css = ReadPanelStyle( "panorama/styles/unit_status_v2.vcss_c" );
		const string threshold = "@define health_total_lg_threshold:";
		int marker = css.IndexOf( threshold, StringComparison.Ordinal );
		if ( marker >= 0 )
		{
			int from = marker + threshold.Length;
			int end = css.IndexOf( ';', from );
			if ( end > from && int.TryParse( css[from..end].Trim(), out int total ) && total > 0 )
				hud.LargeHealthThreshold = total;
		}
		foreach ( var rule in css.Split( '}' ) )
		{
			int brace = rule.IndexOf( '{' );
			if ( brace < 0 ) continue;
			var declarations = rule[(brace + 1)..].Split( ';' );
			foreach ( var raw in rule[..brace].Split( ',' ) )
			{
				var selector = raw.Trim();
				const string icon = " #NeutralBounty #TierContainer .difficulty_icon";
				bool tierIcon = selector.EndsWith( icon, StringComparison.Ordinal );
				if ( !tierIcon && selector is not (".UnitHealthbarContainer" or "#UnitHealthbarInner" or "#name" or
					"#NeutralBounty" or ".team_neutral #NeutralBounty" or "#NeutralBounty #TierContainer" or "#NeutralBounty Label") &&
					!selector.EndsWith( "#UnitHealthbarLines .line_large.line_large", StringComparison.Ordinal ) &&
					!selector.EndsWith( "#UnitHealthbarLines .line_large.line_small", StringComparison.Ordinal ) &&
					!selector.EndsWith( " #UnitStatus", StringComparison.Ordinal ) &&
					!selector.EndsWith( " #name", StringComparison.Ordinal ) ) continue;
				foreach ( var declaration in declarations )
				{
					int colon = declaration.IndexOf( ':' );
					if ( colon < 0 ) continue;
					var key = declaration[..colon].Trim();
					var value = declaration[(colon + 1)..].Trim();
					if ( selector == ".enemy #name" && key == "color" && value.Length == 7 && value[0] == '#' &&
						int.TryParse( value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb ) )
						hud.EnemyNameColor = new Color( (rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f );
					if ( tierIcon && key == "background-image" )
					{
						var tier = selector[1..^icon.Length];
						const string prefix = "url(\"s2r://";
						if ( tier is not ("neutral_weak" or "neutral_normal" or "neutral_strong") ||
							!value.StartsWith( prefix, StringComparison.Ordinal ) || !value.EndsWith( ".vtex\")", StringComparison.Ordinal ) ) continue;
						var path = value[prefix.Length..^2];
						if ( path.StartsWith( "panorama/images/", StringComparison.Ordinal ) &&
							!path.Contains( ".." ) && !path.Contains( '\\' ) && Host.FileExists( path + "_c" ) )
							hud.CampIcons[tier] = global::Deadlock.DeadlockMounts.Path( path );
						continue;
					}
					if ( key == "visibility" && value is "visible" or "collapse" )
						hud.UnitVisibility[selector] = value == "visible";
					if ( key is not ("width" or "height" or "margin-left" or "margin-top" or "margin-right" or "font-size" or "ui-scale") ) continue;
					var suffix = key == "ui-scale" ? "%" : "px";
					if ( value.EndsWith( suffix, StringComparison.Ordinal ) &&
						float.TryParse( value[..^suffix.Length], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size )
						&& size is >= 1 and <= 300 )
						hud.UnitSizes[selector + ":" + key] = size;
				}
			}
		}
	}
}

using System;
using System.Text;
using System.Text.RegularExpressions;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// Resolve authored image dependencies without evaluating Panorama script or loading external URLs.
	private void BindShopStyles( DeadlockStore store )
	{
		const string purchased = "panorama/images/upgrades/checkmark_purchased_psd.vtex";
		if ( Host.FileExists( purchased + "_c" ) ) store.ShopArt["purchased"] = global::Deadlock.DeadlockMounts.Path( purchased );
		foreach ( var style in new[] { "citadel_hud_hero_shop", "citadel_shop_mod_view", "citadel_shop_mods_list", "citadel_shop_mods_tier" } )
		{
			var file = $"panorama/styles/{style}.vcss_c";
			if ( !Host.FileExists( file ) ) continue;
			var resource = new ResourceFile( Host.ReadFile( file ) );
			if ( resource.FindBlock( "DATA" ) is not { Size: > 6 and <= 1048576 } block ) continue;
			var css = Encoding.UTF8.GetString( resource.GetBlockData( block )[6..] );
			const string pattern = @"s2r://(panorama/images/shop/catalog/(?:cards/)?([a-z0-9_]+)_psd\.vtex)";
			foreach ( Match image in Regex.Matches( css, pattern, RegexOptions.CultureInvariant ) )
			{
				var key = image.Groups[2].Value;
				if ( !key.StartsWith( "catalog_shop_bg_" ) && !key.StartsWith( "catalog_shop_tab_" ) &&
					!key.StartsWith( "card_backer_" ) ) continue;
				var path = image.Groups[1].Value;
				if ( Host.FileExists( path + "_c" ) ) store.ShopArt.TryAdd( key, global::Deadlock.DeadlockMounts.Path( path ) );
			}
		}
	}
}

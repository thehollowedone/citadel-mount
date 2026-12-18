using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// Stat icons for the detail panel's stat rows. The game's per-stat library at
	// panorama/images/icons/properties is vsvg, which Texture.Load can't decode, so the
	// panel only icons the stats these vtex covers exist for and collapses the rest,
	// like the game's StatImage does without a HasStatImage class.
	private static readonly (string Key, string Path)[] StatIcons =
	[
		("weapon_power", "panorama/images/upgrades/weapon_power_psd.vtex"),
		("tech_power", "panorama/images/upgrades/tech_power_psd.vtex"),
		("armor", "panorama/images/upgrades/armor_psd.vtex"),
		("ammo_icon", "panorama/images/upgrades/ammo_icon_psd.vtex"),
		("fire_rate_icon", "panorama/images/upgrades/fire_rate_icon_psd.vtex"),
		("melee_icon", "panorama/images/upgrades/melee_icon_psd.vtex"),
		("speed_icon", "panorama/images/upgrades/speed_icon_psd.vtex"),
		("property_bullet_armor", "panorama/images/upgrades/property_bullet_armor_psd.vtex"),
		("property_tech_armor", "panorama/images/upgrades/property_tech_armor_psd.vtex"),
		("property_cooldown_large", "panorama/images/upgrades/property_cooldown_large_psd.vtex"),
		("price_currency", "panorama/images/shop/catalog/price_currency_psd.vtex")
	];

	// Resolve authored image dependencies without evaluating Panorama script or loading external URLs.
	private void BindShopStyles( DeadlockStore store )
	{
		const string purchased = "panorama/images/upgrades/checkmark_purchased_psd.vtex";
		if ( Host.FileExists( purchased + "_c" ) ) store.ShopArt["purchased"] = global::Deadlock.DeadlockMounts.Path( purchased );
		foreach ( var (key, path) in StatIcons )
			if ( Host.FileExists( path + "_c" ) ) store.ShopArt.TryAdd( key, global::Deadlock.DeadlockMounts.Path( path ) );

		var css = new Dictionary<string, string>( StringComparer.Ordinal );
		foreach ( var style in new[] { "citadel_hud_hero_shop", "citadel_shop_mod_view", "citadel_shop_mods_list", "citadel_shop_mods_tier", "citadel_modified_attribute_label", "citadel_base_styles", "tooltips/citadel_tooltip_mod_details" } )
		{
			var text = ShopCss( $"panorama/styles/{style}.vcss_c" );
			if ( text is null ) continue;
			css[style] = text;
			const string pattern = @"s2r://(panorama/images/(?:shop/catalog/(?:cards/)?|tooltips/items/)([a-z0-9_]+)_psd\.vtex)";
			foreach ( Match image in Regex.Matches( text, pattern, RegexOptions.CultureInvariant ) )
			{
				var key = image.Groups[2].Value;
				if ( !ShopBackdrop( key ) ) continue;
				var path = image.Groups[1].Value;
				if ( Host.FileExists( path + "_c" ) ) store.ShopArt.TryAdd( key, global::Deadlock.DeadlockMounts.Path( path ) );
			}
		}
		BindShopValues( store, css );
	}

	// Seasonal and corrupted variants exist for the tooltip art; the shop always draws the plain
	// ones. card_backer keeps digits — its tier keys end in them.
	private static bool ShopBackdrop( string key ) => key.StartsWith( "catalog_shop_bg_" ) || key.StartsWith( "catalog_shop_tab_" ) ||
		key.StartsWith( "card_backer_" ) || key.StartsWith( "price_currency" ) ||
		( key.StartsWith( "catalog_tooltip_header_" ) || key.StartsWith( "tooltip_backer_" ) ) &&
		!( key.EndsWith( "_color" ) || key.EndsWith( "_corrupted" ) || key.EndsWith( "_mask" ) || char.IsDigit( key[^1] ) );

	// Compiled CSS: a 4-byte tag, a u16 asset count, that many NUL-terminated asset paths each
	// followed by two u16s and a hash, then the stylesheet text itself.
	private string ShopCss( string path )
	{
		if ( !Host.FileExists( path ) ) return null;
		var resource = new ResourceFile( Host.ReadFile( path ) );
		if ( resource.FindBlock( "DATA" ) is not { Size: > 6 and <= 1048576 } block ) return null;
		var data = resource.GetBlockData( block );
		var assets = BitConverter.ToUInt16( data[4..6] );
		var at = 6;
		for ( var i = 0; i < assets && at < data.Length; i++ )
		{
			var end = data[at..].IndexOf( (byte)0 );
			if ( end < 0 ) return null;
			at += end + 9;
		}
		return at >= data.Length ? null : Encoding.UTF8.GetString( data[at..] );
	}

	// Every colour and size the painted shop draws, read out of the stylesheets the game ships.
	// Palette keys keep their CSS names ("soulColor", "courageBrightColor", ...); selector values
	// use dotted keys anchored to the rule they came from ("tab.weapon" is the from() colour of
	// #WeaponNav .ShopNavigationTabBackground). The UI falls back to these same values when the
	// stylesheet is missing, so both paths render identically.
	private static void BindShopValues( DeadlockStore store, Dictionary<string, string> css )
	{
		var defines = new Dictionary<string, Color>( StringComparer.Ordinal );
		if ( css.TryGetValue( "citadel_base_styles", out var baseCss ) )
			foreach ( Match define in Regex.Matches( baseCss, @"@define\s+(\w+):\s*(#[0-9A-Fa-f]{3,8}|rgb\(\s*[\d.\s,]+\))\s*;", RegexOptions.CultureInvariant ) )
				if ( ParseColor( define.Groups[2].Value, defines ) is { } color )
					defines[define.Groups[1].Value] = color;

		void Color_( string file, string selector, string prop, string key, string fallback, string stop = "from" )
		{
			// Gradients and borders carry the colour inside from(...)/to(...) or the hex token.
			var raw = Prop( css.GetValueOrDefault( file ), selector, prop ) ?? fallback;
			var stopColor = Regex.Match( raw, $@"{stop}\(\s*([^)]+)\)", RegexOptions.CultureInvariant );
			if ( stopColor.Success ) raw = stopColor.Groups[1].Value.Trim();
			Color? parsed = ParseColor( raw, defines ) ?? ParseColor( fallback, defines );
			store.ShopPalette[key] = parsed ?? default;
		}
		void Metric( string file, string selector, string prop, string key, float fallback )
		{
			var raw = Prop( css.GetValueOrDefault( file ), selector, prop );
			store.ShopMetrics[key] = raw != null && float.TryParse( raw.TrimEnd( 'p', 'x' ), NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && value > 0
				? value : fallback;
		}

		// citadel_base_styles.vcss_c @defines: offWhite #FFEFD7, offBlack #10130D, soulColor #70F8C1,
		// shardColor #99FFD6, silvered #C6C6C6, colorEnemy #FF410D, courageBrightColor #EC9719,
		// fortitudeBrightColor #7BBA1D, spiritBrightColor #CE90FF, buildsLightColor #85B5FF, ...
		store.ShopPalette["offWhite"] = defines.GetValueOrDefault( "offWhite", new Color( 1f, .937f, .843f ) );
		store.ShopPalette["offBlack"] = defines.GetValueOrDefault( "offBlack", new Color( .063f, .075f, .051f ) );
		store.ShopPalette["soulColor"] = defines.GetValueOrDefault( "soulColor", new Color( .44f, .973f, .757f ) );
		store.ShopPalette["shardColor"] = defines.GetValueOrDefault( "shardColor", new Color( .6f, 1f, .84f ) );
		store.ShopPalette["silvered"] = defines.GetValueOrDefault( "silvered", new Color( .776f, .776f, .776f ) );
		store.ShopPalette["colorEnemy"] = defines.GetValueOrDefault( "colorEnemy", new Color( 1f, .255f, .051f ) );
		store.ShopPalette["courageBrightColor"] = defines.GetValueOrDefault( "courageBrightColor", new Color( .925f, .592f, .098f ) );
		store.ShopPalette["fortitudeBrightColor"] = defines.GetValueOrDefault( "fortitudeBrightColor", new Color( .484f, .729f, .114f ) );
		store.ShopPalette["spiritBrightColor"] = defines.GetValueOrDefault( "spiritBrightColor", new Color( .807f, .565f, 1f ) );
		store.ShopPalette["buildsLightColor"] = defines.GetValueOrDefault( "buildsLightColor", new Color( .522f, .71f, 1f ) );
		store.ShopPalette["colorCommonDarkestGray"] = defines.GetValueOrDefault( "colorCommonDarkestGray", new Color( .102f, .102f, .102f ) );

		// #WeaponNav/#ArmorNav/#TechNav .ShopNavigationTabBackground — the three category tab colours.
		Color_( "citadel_hud_hero_shop", "#WeaponNav .ShopNavigationTabBackground", "opacity-brush", "tab.weapon", "rgb(228, 178, 12)" );
		Color_( "citadel_hud_hero_shop", "#ArmorNav .ShopNavigationTabBackground", "opacity-brush", "tab.vitality", "rgb(165, 206, 60)" );
		Color_( "citadel_hud_hero_shop", "#TechNav .ShopNavigationTabBackground", "opacity-brush", "tab.spirit", "rgb(184, 102, 222)" );
		// .priceTag Label / .cantAfford.priceTag — the tier price plates on the mounted pages.
		Color_( "citadel_shop_mods_list", ".priceTag Label", "color", "price.tag", "#7eb192" );
		Color_( "citadel_shop_mods_list", ".cantAfford.priceTag", "wash-color", "price.cantAfford", "rgb(255, 101, 101)" );
		// #EnterPurchasePrompt — the Enter-to-buy prompt: green-edged dark pill.
		Color_( "citadel_hud_hero_shop", "#EnterPurchasePrompt", "border", "prompt.border", "#7fe0a0" );
		Color_( "citadel_hud_hero_shop", "#EnterPurchasePrompt", "background-color", "prompt.bgA", "#1d2a22f0" );
		Color_( "citadel_hud_hero_shop", "#EnterPurchasePrompt", "background-color", "prompt.bgB", "#0e1611f0", "to" );
		// CitadelTooltipModDetails — the item detail tooltip the panel mirrors.
		Color_( "tooltips/citadel_tooltip_mod_details", "#StatsAppliedContainer", "background-color", "stats.bg", "#00000066" );
		Color_( "tooltips/citadel_tooltip_mod_details", ".AttributeBonusName", "color", "stat.desc", "#CDCDCD" );
		Color_( "tooltips/citadel_tooltip_mod_details", ".ModInfoLabel .isNegative", "color", "stat.negative", "rgb(255, 106, 106)" );
		Color_( "tooltips/citadel_tooltip_mod_details", ".ModCost", "color", "cost.color", "#99FFD6" );
		Color_( "tooltips/citadel_tooltip_mod_details", ".cantAfford .ModCost", "color", "cost.cantAfford", "#ffa1a1" );
		Color_( "tooltips/citadel_tooltip_mod_details", ".ModPurchasedLabel", "color", "owned.label", "#99FFD690" );
		// CitadelShopMod — catalog cards: red wash on unaffordable items, chip and cant-afford stamps.
		Color_( "citadel_shop_mod_view", "CitadelShopMod", "wash-color", "card.wash", "#e70023ba" );
		Color_( "citadel_shop_mod_view", "#ActiveTag", "background-color", "chip.bg", "#181818" );
		Color_( "citadel_shop_mod_view", "#ActiveTag", "color", "chip.text", "#FFEFD7aa" );
		Color_( "citadel_shop_mod_view", ".CantAffordLabel", "color", "card.cantAfford", "#ef5b5b" );
		Color_( "citadel_shop_mod_view", ".SellLabel", "color", "sell.label", "#ffffff" );
		// .mod_icon_single_container — the owned-item slot squares.
		Color_( "citadel_shop_mod_icon", ".mod_icon_single_container", "background-color", "slot.bg", "#00000030" );

		// Font sizes in authored px. The game's oracle/block/numeric fonts are engine-registered;
		// the mount substitutes Inter at the same sizes and weights.
		Metric( "tooltips/citadel_tooltip_mod_details", ".ModName", "font-size", "name", 36 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".ModCost", "font-size", "cost", 20 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".ModPurchasedLabel", "font-size", "owned", 20 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".StatValue", "font-size", "stat.value", 19 );
		Metric( "tooltips/citadel_tooltip_mod_details", "#StatsAppliedContainer Label", "font-size", "stat.label", 18 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".AttributeBonusName", "font-size", "stat.desc", 18 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".HeaderContainer", "min-height", "header", 96 );
		Metric( "citadel_shop_mods_list", ".priceTag Label", "font-size", "price.t1", 24 );
		Metric( "citadel_shop_mods_list", "#Tier2PriceTag.priceTag Label", "font-size", "price.t2", 30 );
		Metric( "citadel_shop_mods_list", "#Tier3PriceTag.priceTag Label", "font-size", "price.t3", 32 );
		Metric( "citadel_shop_mods_list", "#Tier4PriceTag.priceTag Label", "font-size", "price.t4", 34 );
		Metric( "citadel_hud_hero_shop", ".EnterPurchaseLabel", "font-size", "prompt", 26 );
		Metric( "citadel_shop_mod_view", ".modName", "font-size", "card.name", 15 );
		Metric( "citadel_shop_mod_view", "#ActiveTag", "font-size", "chip", 11 );
		Metric( "citadel_shop_mod_view", ".componentModIconContainer", "width", "component.icon", 22 );
		Metric( "tooltips/citadel_tooltip_mod_details", ".componentMod .componentModName", "font-size", "component.name", 14 );
	}

	// The last rule wins, like the CSS cascade. Only exact selector parts match, so ".ModInfoLabel"
	// never hits ".ModInfoLabel .highlight".
	private static string Prop( string css, string selector, string prop )
	{
		if ( string.IsNullOrEmpty( css ) ) return null;
		string value = null;
		foreach ( Match rule in Regex.Matches( css, @"([^{}]+)\{([^{}]*)\}", RegexOptions.CultureInvariant ) )
		{
			foreach ( var part in rule.Groups[1].Value.Split( ',' ) )
			{
				if ( part.Trim() != selector ) continue;
				foreach ( var decl in rule.Groups[2].Value.Split( ';' ) )
				{
					var at = decl.IndexOf( ':' );
					if ( at <= 0 || decl[..at].Trim() != prop ) continue;
					value = decl[(at + 1)..].Trim();
				}
			}
		}
		return value;
	}

	// #RRGGBBAA (Panorama's layout), rgb(r, g, b), a palette name, either with a "&AA" alpha suffix.
	// Compound values like "2px solid #7fe0a0" resolve to their hex token.
	private static Color? ParseColor( string raw, Dictionary<string, Color> defines )
	{
		if ( string.IsNullOrWhiteSpace( raw ) ) return null;
		raw = raw.Trim();
		var hash = raw.IndexOf( '#' );
		if ( hash > 0 ) raw = raw[hash..].Trim();
		byte alpha = 255;
		var amp = raw.IndexOf( '&' );
		if ( amp >= 0 && byte.TryParse( raw[(amp + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a ) )
		{
			alpha = a;
			raw = raw[..amp].Trim();
		}
		Color color;
		if ( raw.StartsWith( '#' ) )
		{
			var hex = raw[1..];
			if ( hex.Length is not (3 or 6 or 8) || !int.TryParse( hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number ) ) return null;
			if ( hex.Length == 3 )
			{
				var (r, g, b) = (number >> 8 & 15, number >> 4 & 15, number & 15);
				color = new Color( r / 15f, g / 15f, b / 15f );
			}
			else if ( hex.Length == 6 ) color = FromRgb( number >> 16 & 255, number >> 8 & 255, number & 255 );
			else
			{
				color = FromRgb( number >> 24 & 255, number >> 16 & 255, number >> 8 & 255 );
				alpha = (byte)(number & 255);
			}
		}
		else if ( raw.StartsWith( "rgb", StringComparison.Ordinal ) )
		{
			var parts = raw[(raw.IndexOf( '(' ) + 1)..].TrimEnd( ')' ).Split( ',' );
			if ( parts.Length < 3 ||
				!float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var r ) ||
				!float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var g ) ||
				!float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b ) ) return null;
			color = FromRgb( (int)r, (int)g, (int)b );
		}
		else if ( defines?.TryGetValue( raw, out color ) != true ) return null;
		return alpha == 255 ? color : new Color( color.r, color.g, color.b, alpha / 255f );
	}

	private static Color FromRgb( int r, int g, int b ) => new( r / 255f, g / 255f, b / 255f );
}

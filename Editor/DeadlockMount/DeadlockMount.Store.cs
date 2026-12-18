using System;
using System.Text.RegularExpressions;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	// Match the mount's English hero names. Keep the small set of known labels on
	// the scene rather than serializing a localization table with every store.
	internal Dictionary<string, string> ReadStoreLabels()
	{
		var labels = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		Read( "citadel_gc_mod_names", "upgrade_[a-z0-9_]+" );
		Read( "citadel_mods", "upgrade_[a-z0-9_]+", "#" );
		Read( "citadel_attributes", "[a-z0-9_]+_(?:label|prefix|postfix)" );
		Read( "citadel_main", "CitadelCategoryArmor|CitadelCategoryWeapon|CitadelCategoryTech|Citadel_Mod_Tooltip_Active|Citadel_Mod_Tooltip_Passive|Citadel_Shop_Purchased|Citadel_Hud_Autobuy_Buy_Prompt|Citadel_Scoreboard_Souls" );
		return labels;

		void Read( string group, string keys, string prefix = "" )
		{
			var path = $"game/citadel/resource/localization/{group}/{group}_english.txt";
			if ( _steamFiles?.FileExists( path ) != true ) return;
			var pattern = "^[ \\t]*\"(" + keys + ")\"[ \\t]+\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"";
			foreach ( Match match in Regex.Matches( _steamFiles.ReadAllText( path ), pattern,
				RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant ) )
				labels.TryAdd( prefix + match.Groups[1].Value, match.Groups[2].Value.Replace( "\\\"", "\"" ).Replace( "\\n", " " ) );
		}
	}

	internal void BuildShopListings( DeadlockStore store, Dictionary<string, string> labels )
	{
		string[] names;
		lock ( _resolvedVData )
		{
			_vdata ??= ReadAllVData();
			names = _vdata.Keys.Where( key => key.StartsWith( "upgrade_", StringComparison.Ordinal ) ).ToArray();
		}
		var listings = new Dictionary<string, DeadlockStore.Listing>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in names )
		{
			var data = GetVData( name );
			if ( data == null || data.GetString( "m_eAbilityType" ) != "EAbilityType_Item" ||
				data.GetBool( "m_bDisabled" ) || data.GetBool( "m_bInDevelopment" ) ||
				!labels.TryGetValue( name, out var title ) || string.IsNullOrWhiteSpace( title ) ) continue;
			int tier = data.GetString( "m_iItemTier" ) switch
			{
				"EModTier_1" => 1, "EModTier_2" => 2, "EModTier_3" => 3, "EModTier_4" => 4,
				_ => 0 // Special offers do not belong in the four normal price bands.
			};
			if ( tier == 0 ) continue;
			string category = data.GetString( "m_eItemSlotType" ) switch
			{
				"EItemSlotType_Armor" => labels.GetValueOrDefault( "CitadelCategoryArmor", "Vitality" ),
				"EItemSlotType_WeaponMod" => labels.GetValueOrDefault( "CitadelCategoryWeapon", "Weapon" ),
				"EItemSlotType_Tech" => labels.GetValueOrDefault( "CitadelCategoryTech", "Spirit" ),
				_ => null
			};
			int price = data.GetInt32( "m_nShopPriceOverride" );
			if ( price <= 0 ) price = ItemPrice( tier );
			if ( category == null || price is <= 0 or > 1000000 ) continue;
			bool active = data.GetString( "m_eAbilityActivation" ) is "CITADEL_ABILITY_ACTIVATION_PRESS"
				or "CITADEL_ABILITY_ACTIVATION_INSTANT_CAST" or "CITADEL_ABILITY_ACTIVATION_INSTANT_CAST_TOGGLE";
			var listing = new DeadlockStore.Listing
			{
				Key = name, Title = title, Tier = tier, Price = price, Category = category,
				IconPath = StoreIconPath( data.GetString( "m_strShopIconLarge" ) ),
				Active = active, Activation = active ? labels.GetValueOrDefault( "Citadel_Mod_Tooltip_Active", "Active" ) : store.PassiveLabel,
				Components = data.GetStringArray( "m_vecComponentItems" ),
				Supported = store.Catalog.Any( buyable => buyable.Key == name )
			};
			ReadStoreTooltip( listing, data, labels );
			if ( !listing.Supported && data.GetObject( "m_mapAbilityProperties" ) is { } properties )
			{
				var gated = GatedStats( data, properties );
				foreach ( var (key, type) in ProvidedStats )
				{
					if ( gated.Contains( key ) ) continue;
					if ( properties.GetObject( key ) is not { } prop || prop.GetString( "m_eProvidedPropertyType" ) != type ||
						prop.GetString( "m_strValue" ) is not { Length: > 0 } raw || raw == prop.GetString( "m_strDisableValue" ) ) continue;
					bool speed = key is "BonusSprintSpeed" or "BonusMoveSpeed" or "CloseRangeBonusDamageRange" or "LongRangeBonusWeaponPowerMinRange";
					if ( speed && !raw.EndsWith( 'm' ) ) continue;
					if ( !float.TryParse( speed ? raw[..^1] : raw, System.Globalization.NumberStyles.Float,
						System.Globalization.CultureInfo.InvariantCulture, out var value ) || !float.IsFinite( value ) ||
						value == 0 || MathF.Abs( value ) > 1000 || (value < 0 && key is "BonusHealth" or "BonusHealthRegen") ) continue;
					listing.Bonuses[key] = speed ? value * DeadlockHeroData.UnitsPerMeter : value;
				}
			}
			listings.Add( name, listing );
		}
		var upgrades = listings.Values.SelectMany( item => item.Components.Select( key => (Component: key, Upgrade: item.Key) ) )
			.ToLookup( pair => pair.Component, pair => pair.Upgrade, StringComparer.OrdinalIgnoreCase );
		foreach ( var entry in listings.Values )
		{
			entry.Components = entry.Components.Where( listings.ContainsKey ).ToArray();
			entry.Upgrades = upgrades[entry.Key].ToArray();
			store.ShopItems.Add( entry );
		}
	}

	// The stats the game gates on health sit in the item's passive tooltip section, named by a threshold property
	// (LifeThreshold/LowHealthThreshold/HealthThreshold). The runtime applies them conditionally
	// (DeadlockItemActives), so they must not also ride the always-on bonuses and double-apply.
	private static HashSet<string> GatedStats( KVObject data, KVObject properties )
	{
		var gated = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		bool threshold = false;
		foreach ( var gate in new[] { "LifeThreshold", "LowHealthThreshold", "HealthThreshold" } )
			threshold |= properties.GetObject( gate )?.GetString( "m_strValue" ) is { Length: > 0 };
		if ( !threshold ) return gated;
		foreach ( var section in data.GetObjects( "m_vecTooltipSectionInfo" ) )
		{
			if ( section.GetString( "m_eAbilitySectionType" ) != "EArea_Passive" ) continue;
			foreach ( var group in section.GetObjects( "m_vecSectionAttributes" ) )
				foreach ( var prop in group.GetObjects( "m_vecImportantAbilityProperties" ) )
					if ( prop.GetString( "m_strImportantProperty" ) is { Length: > 0 } name )
						gated.Add( name );
		}
		return gated;
	}

	// Both identifiers matter. Conditional proc values can have the same modifier type.
	private static readonly (string Key, string Type)[] ProvidedStats =
	[
		("BonusHealth", "MODIFIER_VALUE_HEALTH_MAX"),
		("BonusHealthRegen", "MODIFIER_VALUE_HEALTH_REGEN_PER_SECOND"),
		("OutOfCombatHealthRegen", "MODIFIER_VALUE_OUT_OF_COMBAT_HEALTH_REGEN"),
		("BonusSprintSpeed", "MODIFIER_VALUE_SPRINT_SPEED_BONUS"),
		("Stamina", "MODIFIER_VALUE_STAMINA"),
		("StaminaCooldownReduction", "MODIFIER_VALUE_STAMINA_REGEN_PER_SECOND_PERCENTAGE"),
		("BonusClipSizePercent", "MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT"),
		("BaseAttackDamagePercent", "MODIFIER_VALUE_WEAPON_DAMAGE_INCREASE"),
		("BonusClipSize", "MODIFIER_VALUE_AMMO_CLIP_SIZE"),
		("BonusFireRate", "MODIFIER_VALUE_FIRE_RATE"),
		("BonusMoveSpeed", "MODIFIER_VALUE_MOVEMENT_SPEED_MAX"),
		("BulletResist", "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST"),
		("TechResist", "MODIFIER_VALUE_TECH_RESIST"),
		("CooldownReduction", "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE"),
		("BulletLifestealPercent", "MODIFIER_VALUE_BULLET_LIFESTEAL"),
		("ReloadSpeedMultipler", "MODIFIER_VALUE_RELOAD_SPEED"),
		("HealAmpRegenPercent", "MODIFIER_VALUE_HEAL_AMP_REGEN_PERCENT"),
		("BonusAttackRangePercent", "MODIFIER_VALUE_BONUS_ATTACK_RANGE_PERCENT"),
		("CloseRangeBonusWeaponPower", "MODIFIER_VALUE_CLOSE_RANGE_WEAPON_DAMAGE_INCREASE"),
		("CloseRangeBonusDamageRange", "MODIFIER_VALUE_BONUS_WEAPON_DAMAGE_CLOSE_RANGE_MAX_RANGE"),
		("LongRangeBonusWeaponPower", "MODIFIER_VALUE_LONG_RANGE_BULLET_DAMAGE_INCREASE"),
		("LongRangeBonusWeaponPowerMinRange", "MODIFIER_VALUE_BONUS_BULLET_DAMAGE_LONG_RANGE_MIN_RANGE"),
		("NonPlayerBonusWeaponPower", "MODIFIER_VALUE_WEAPON_DAMAGE_TO_NPC_INCREASE"),
		("NonPlayerBulletResist", "MODIFIER_VALUE_BULLET_RESIST_NON_HERO"),
		("MeleeDamagePercent", "MODIFIER_VALUE_MELEE_DAMAGE_INCREASE"),
		("MaxHealthLossPercent", "MODIFIER_VALUE_HEALTH_MAX_PERCENT"),
		// Spirit. The game names the stat three ways (a flat TechPower, a SpiritPower alias, and the innate half of
		// Counterspell), all typed MODIFIER_VALUE_TECH_POWER; the casts read the sum as the hero's spirit.
		("TechPower", "MODIFIER_VALUE_TECH_POWER"),
		("SpiritPower", "MODIFIER_VALUE_TECH_POWER"),
		("SpiritPowerInnate", "MODIFIER_VALUE_TECH_POWER")
	];

	private static void ReadStoreTooltip( DeadlockStore.Listing item, KVObject data, Dictionary<string, string> labels )
	{
		var properties = data.GetObject( "m_mapAbilityProperties" );
		var stats = new List<string>();
		var descriptions = new List<string>();
		foreach ( var section in data.GetObjects( "m_vecTooltipSectionInfo" ) )
		foreach ( var group in section.GetObjects( "m_vecSectionAttributes" ) )
		{
			foreach ( var key in group.GetStringArray( "m_vecElevatedAbilityProperties" ) ) AddStat( key );
			foreach ( var prop in group.GetObjects( "m_vecImportantAbilityProperties" ) ) AddStat( prop.GetString( "m_strImportantProperty" ) );
			foreach ( var key in group.GetStringArray( "m_vecAbilityProperties" ) ) AddStat( key );
			if ( group.GetString( "m_strLocString" ) is { Length: > 0 } token ) AddDescription( token );
		}
		if ( descriptions.Count == 0 && data.GetBool( "m_bShowTextDescription", true ) )
			AddDescription( "#" + item.Key + "_desc" );
		item.Description = string.Join( " ", descriptions );
		item.Stats = stats.ToArray();

		string Label( string key )
		{
			var token = labels.GetValueOrDefault( key + "_label" );
			if ( !string.IsNullOrWhiteSpace( token ) && !token.Contains( '{' ) ) return token;
			return Regex.Replace( key, "(?<=[a-z])(?=[A-Z])", " " );
		}

		void AddStat( string key )
		{
			if ( string.IsNullOrEmpty( key ) || properties?.GetObject( key ) is not { } prop ||
				prop.GetString( "m_strValue" ) is not { Length: > 0 } value || value == prop.GetString( "m_strDisableValue" ) ) return;
			var prefix = labels.GetValueOrDefault( key + "_prefix", "" );
			var suffix = labels.GetValueOrDefault( key + "_postfix", "" );
			if ( prefix == "{s:sign}" ) prefix = char.IsDigit( value[0] ) && value != "0" ? "+" : "";
			if ( prefix.Contains( '{' ) ) prefix = "";
			if ( suffix.Contains( '{' ) || value.EndsWith( suffix, StringComparison.Ordinal ) ) suffix = "";
			var stat = $"{prefix}{value}{suffix} {Label( key )}";
			if ( !stats.Contains( stat ) ) stats.Add( stat );
		}

		void AddDescription( string token )
		{
			if ( !labels.TryGetValue( token, out var text ) ) return;
			text = Regex.Replace( text, "<[^>]+>", " " );
			text = Regex.Replace( text, @"\{g:citadel_inline_attribute:'(\w+)'\}", match => match.Groups[1].Value switch
			{
				"SpiritIcon" => "Spirit ",
				"SoulsIcon" => labels.GetValueOrDefault( "Citadel_Scoreboard_Souls", "Souls" ) + " ",
				var key => Label( key )
			} );
			text = Regex.Replace( text, @"\{s:(\w+)\}", match =>
				properties?.GetObject( match.Groups[1].Value )?.GetString( "m_strValue" ) ?? match.Value );
			// A live, hero-dependent value cannot be supplied by the static shop.
			if ( text.Contains( '{' ) ) return;
			text = Regex.Replace( text, @"\s+", " " ).Trim().Replace( " .", "." ).Replace( " ,", "," );
			if ( text.Length > 0 && !descriptions.Contains( text ) ) descriptions.Add( text );
		}
	}

	internal string StoreIconPath( string source )
	{
		const string prefix = "file://{images}/items/";
		if ( source == null || !source.StartsWith( prefix, StringComparison.Ordinal ) ) return null;
		var suffix = source[prefix.Length..];
		if ( !Regex.IsMatch( suffix, @"\A[a-z0-9_]+/[a-z0-9_]+\.psd\z" ) ) return null;
		var path = $"panorama/images/items/{suffix[..^4]}_psd.vtex";
		return FileExists( path + "_c" ) ? $"mount://{Ident}/{path}" : null;
	}
}

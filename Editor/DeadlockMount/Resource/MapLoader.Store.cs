using Deadlock;
using System.Globalization;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildStore( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_hideout" or "dl_midtown") ) return;
		var store = root.Components.Create<DeadlockStore>();
		BindShopStyles( store );
		var labels = Host.ReadStoreLabels();
		store.PassiveLabel = labels.GetValueOrDefault( "Citadel_Mod_Tooltip_Passive", "Passive" );
		store.OwnedLabel = labels.GetValueOrDefault( "Citadel_Shop_Purchased", "Owned" );
		store.BuyLabel = labels.GetValueOrDefault( "Citadel_Hud_Autobuy_Buy_Prompt", "Buy" );
		store.SoulsLabel = labels.GetValueOrDefault( "Citadel_Scoreboard_Souls", "Souls" );
		store.ObjDamageLabel = labels.GetValueOrDefault( "Citadel_Scoreboard_Obj_Damage", "Obj Dmg:" );
		store.Routes = root.GetComponent<DeadlockLaneRoutes>( true );
		foreach ( var (entity, go) in entities )
		{
			if ( go.GetComponent<DeadlockDealer>( true ) is { Volume.IsTrigger: true } dealer )
				store.Dealers.Add( dealer );
			if ( entity.Classname != "trigger_item_shop" || go.GetComponent<DeadlockMapTrigger>( true ) is not { IsShop: true } shop ) continue;
			shop.ShopTeam = entity.GetInt( "teamnumber" );
			store.Shops.Add( shop );
		}

		Add( "upgrade_health", "Extra Health", "BonusHealth" );
		if ( store.Dealers.Count > 0 && store.Catalog.Find( x => x.Key == "upgrade_health" ) is { } health &&
			Host.DealerHealthPenalty() is < 0 and var penalty && health.Primary + penalty > 0 )
			store.DealerOffer = new() { Key = DeadlockStore.DealerKey, Title = "Corrupted Health",
				Category = health.Category, ShowDescription = true, Primary = health.Primary + penalty, Secondary = penalty };
		Add( "upgrade_sprint_booster", "Sprint Boots", "BonusSprintSpeed", "OutOfCombatHealthRegen" );
		Add( "upgrade_improved_stamina", "Extra Stamina", "Stamina", "StaminaCooldownReduction" );
		Add( "upgrade_clip_size", "Extended Magazine", "BonusClipSizePercent", "BaseAttackDamagePercent" );
		Host.BuildShopListings( store, labels );

		void Add( string key, string title, string primary, string secondary = null )
		{
			var data = Host.GetVData( key );
			if ( data == null || data.GetBool( "m_bDisabled" ) || data.GetString( "m_iItemTier" ) != "EModTier_1" ||
				data.GetString( "m_eAbilityActivation" ) != "CITADEL_ABILITY_ACTIVATION_PASSIVE" ||
				data.GetObject( "m_mapAbilityProperties" ) is not { } props ) return;
			float Read( string name )
			{
				var value = props.GetObject( name )?.GetString( "m_strValue" );
				if ( string.IsNullOrEmpty( value ) ) return 0;
				bool speed = name == "BonusSprintSpeed";
				if ( speed && !value.EndsWith( 'm' ) ) return 0;
				if ( !float.TryParse( speed ? value[..^1] : value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n ) ||
					n is not (> 0 and <= 1000) ) return 0;
				return speed ? n * DeadlockHeroData.UnitsPerMeter : n;
			}
			var first = Read( primary );
			var second = secondary == null ? 0 : Read( secondary );
			if ( first <= 0 || (secondary != null && second <= 0) ) return;
			var price = data.GetInt32( "m_nShopPriceOverride" );
			if ( price <= 0 ) price = Host.ItemPrice( 1 );
			if ( price is <= 0 or > 1000000 ) return;
			var category = data.GetString( "m_eItemSlotType" ) switch
			{
				"EItemSlotType_Armor" => labels.GetValueOrDefault( "CitadelCategoryArmor", "Vitality" ),
				"EItemSlotType_WeaponMod" => labels.GetValueOrDefault( "CitadelCategoryWeapon", "Weapon" ),
				_ => null
			};
			if ( category == null ) return;
			store.Catalog.Add( new() { Key = key, Title = labels.GetValueOrDefault( key, title ),
				IconPath = Host.StoreIconPath( data.GetString( "m_strShopIconLarge" ) ),
				WeaponMod = data.GetString( "m_eItemSlotType" ) == "EItemSlotType_WeaponMod",
				Price = price, Primary = first, Secondary = second,
				Category = category, ShowDescription = data.GetBool( "m_bShowTextDescription", true ) } );
		}
	}
}

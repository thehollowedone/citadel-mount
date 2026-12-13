using System;

namespace Deadlock;

/// <summary>Session purchases at mounted shop volumes. The host resolves all prices and effects.</summary>
[Hide]
public sealed partial class DeadlockStore : Component
{
	public const int Capacity = 12;
	internal const string DealerKey = "dealer_health";
	[Property] public DeadlockLaneRoutes Routes { get; set; }
	[Property] public List<DeadlockDealer> Dealers { get; set; } = [];
	[Property] public Item DealerOffer { get; set; }
	// Local mode setting, independent of rift and camp events. Negative disables the offer.
	[Property] public int DealerOpensAt { get; set; } = 600;
	private bool dealersOpen;
	private DeadlockDealer nearby;

	internal static bool Owned( IReadOnlyList<string> slots, string key ) => slots.Contains( key ) ||
		(key == DealerKey && slots.Contains( "upgrade_health" )) || (key == "upgrade_health" && slots.Contains( DealerKey ));

	private Item Resolve( string key ) => key == DealerKey ? DealerOffer : Catalog.Find( i => i.Key == key );
	public sealed class Item
	{
		[Property] public string Key { get; set; }
		[Property] public string Title { get; set; }
		[Property] public string Category { get; set; }
		[Property] public string IconPath { get; set; }
		[Property] public bool WeaponMod { get; set; }
		[Property] public bool ShowDescription { get; set; }
		[Property] public int Price { get; set; }
		[Property] public float Primary { get; set; }
		[Property] public float Secondary { get; set; }
		public bool MountedOnly => Key is "upgrade_improved_stamina" or "upgrade_clip_size";
		public string Description( bool mounted ) => !ShowDescription ? "" : Key switch
		{
			DealerKey => "Free in exchange for a smaller health bonus.",
			"upgrade_sprint_booster" when mounted => $"+{Secondary} health/sec out of combat",
			"upgrade_sprint_booster" => "Out-of-combat regen requires a mounted hero",
			"upgrade_improved_stamina" => $"{Secondary}% shorter stamina recovery",
			_ => ""
		};
		public string Detail => Key switch
		{
			"upgrade_health" => $"+{Primary} maximum health",
			DealerKey => $"+{Primary} max health (includes {Secondary} penalty)",
			"upgrade_sprint_booster" => $"+{Primary / DeadlockHeroData.UnitsPerMeter:0.##} m/s sprint",
			"upgrade_improved_stamina" => $"+{Primary} stamina",
			"upgrade_clip_size" => $"+{Primary}% magazine, +{Secondary}% primary damage",
			_ => ""
		};
	}

	[Property] public List<Item> Catalog { get; set; } = [];
	[Property] public List<DeadlockMapTrigger> Shops { get; set; } = [];
	private DeadlockSoulLedger ledger;
	private readonly List<Collider> contacts = [];
	private readonly Dictionary<GameObject, Gear> equipped = [];
	private float nextScan;
	private int selected;
	private GameObject dealerVisitor;
	private GameObject walletOwner;
	private string walletText;
	private int shownBalance = -1;
	private readonly Dictionary<string, int> listingPrices = [];
	public bool IsHideout => GetComponent<DeadlockEncounters>() is { Training: true };

	protected override void OnEnabled()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		ledger = Scene.GetSystem<DeadlockSoulLedger>();
		ledger.ChangedRound += ResetGear;
		listingPrices.Clear();
		foreach ( var listing in ShopItems )
			if ( listing.Price is > 0 and <= 1000000 && !string.IsNullOrEmpty( listing.Key ) )
				listingPrices[listing.Key] = listing.Price;
		if ( !Application.IsDedicatedServer )
		{
			menuActions = Input.ActionNames.Where( CapturedActions.Contains ).ToArray();
			inputHook = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -200, CaptureMenuInput,
				nameof( DeadlockStore ), "Shop input" );
		}
	}

	protected override void OnDisabled()
	{
		inputHook?.Dispose();
		inputHook = null;
		if ( ledger != null ) ledger.ChangedRound -= ResetGear;
		icons.Clear();
		ResetGear();
		ledger = null;
	}

	private void ResetGear()
	{
		refundable.Clear();
		SetDealers( false );
		foreach ( var gear in equipped.Values ) gear.Remove();
		equipped.Clear();
		nextScan = 0;
		CloseMenu();
		walletOwner = null;
	}

	public string[] Items( GameObject pawn ) => ledger?.Slots( pawn ).ToArray() ?? [];

	public int ItemValue( GameObject pawn )
	{
		if ( ledger is null ) return 0;
		var slots = ledger.Slots( pawn );
		int value = 0;
		for ( int i = 0; i < slots.Count; ++i )
			value += listingPrices.GetValueOrDefault( slots[i] );
		return value;
	}

	private bool Eligible( DeadlockMapTrigger shop, GameObject pawn, bool buying = false )
	{
		if ( ledger == null || !Networking.IsHost || !Active || !pawn.IsValid() || pawn.Scene != Scene ||
			!pawn.Enabled || !shop.IsValid() || !shop.Active || !shop.IsShop || !Shops.Contains( shop ) ||
			shop.Volume is not { Active: true, IsTrigger: true } volume ) return false;
		int team = ledger.Team( pawn );
		if ( team is not (2 or 3) || (shop.ShopTeam is 2 or 3 && team != shop.ShopTeam) ) return false;
		foreach ( var gate in Scene.GetAllComponents<DeadlockLaneShop>() )
			if ( gate.ItemTrigger == shop.GameObject && !(buying ? gate.AllowsPurchase() : gate.Open) ) return false;
		return Touching( pawn, volume );
	}

	private bool Touching( GameObject pawn, ModelCollider volume )
	{
		if ( pawn.GetComponent<DeadlockHero>() is { Active: true } hero )
			return hero.Health > 0 && hero.TouchesVolume( volume );
		if ( pawn.GetComponent<PlayerController>() is not { Active: true } pc || !pc.Body.IsValid() ||
			pc.Body.Tags.Has( "noclip" ) || StockPlayer( pawn ) is not { Active: true } stock ||
			Game.TypeLibrary.GetType<Component>( "Player" ).GetProperty( "Health" )?.GetValue( stock ) is not float hp || !(hp > 0) )
			return false;
		contacts.Clear();
		volume.GetTouching( contacts );
		foreach ( var c in contacts )
			if ( c.IsValid() && !c.IsTrigger && c.GetComponentInParent<PlayerController>() == pc ) return true;
		return false;
	}

	private static Component StockPlayer( GameObject pawn ) =>
		Game.TypeLibrary.GetType<Component>( "Player" ) is { } type
			? pawn.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) : null;

	private bool DealerWindow => Networking.IsHost && Active && ledger is { InRound: true } && DealerOffer is { Key: DealerKey, Price: 0, Primary: > 0 } &&
		Routes is { Active: true, RoundLive: true } && DealerOpensAt >= 0 && Routes.RoundSeconds >= DealerOpensAt;

	private void SetDealers( bool open )
	{
		dealersOpen = open;
		nearby = null;
		dealerVisitor = null;
		foreach ( var dealer in Dealers )
		{
			if ( !dealer.IsValid() ) continue;
			if ( open ) dealer.OnItemLimitChanged();
			else dealer.SetAvailable( false );
		}
	}

	private bool AtDealer( DeadlockDealer dealer, GameObject pawn ) => dealer.IsValid() && dealer.Open &&
		dealer.Volume is { Active: true, IsTrigger: true } volume && pawn.IsValid() && pawn.Enabled && pawn.Scene == Scene &&
		ledger.Team( pawn ) is 2 or 3 && Touching( pawn, volume );

	public bool TryClaim( DeadlockDealer dealer, GameObject pawn )
	{
		if ( !DealerWindow || !Dealers.Contains( dealer ) || !AtDealer( dealer, pawn ) ||
			!ledger.Purchase( pawn, DealerKey, 0 ) ) return false;
		Equip( pawn, DealerKey );
		return true;
	}

	public bool TryBuy( DeadlockMapTrigger shop, GameObject pawn, string itemKey )
	{
		if ( string.IsNullOrEmpty( itemKey ) || !Eligible( shop, pawn, true ) ||
			(ledger.InRound && GetComponent<DeadlockLaneRoutes>() is { Winner: > 0 }) ) return false;
		if ( IsHideout )
		{
			if ( !listingPrices.ContainsKey( itemKey ) || !ledger.SetPracticeItem( pawn, itemKey, true ) ) return false;
			Equip( pawn, itemKey );
			return true;
		}
		var item = Catalog.Find( x => x.Key == itemKey );
		if ( item == null || (item.MountedOnly && !pawn.GetComponent<DeadlockHero>().IsValid()) ||
			!ledger.Purchase( pawn, item.Key, item.Price ) ) return false;
		refundable[(pawn, item.Key)] = shop;
		Equip( pawn, item.Key );
		return true;
	}

	private readonly Dictionary<(GameObject Pawn, string Key), DeadlockMapTrigger> refundable = [];
	private readonly List<(GameObject Pawn, string Key)> expired = [];

	private int Refund( GameObject pawn, string key )
	{
		if ( IsHideout || key == DealerKey || Resolve( key ) is not { } item ) return 0;
		return refundable.TryGetValue( (pawn, key), out var source ) && Eligible( source, pawn )
			? item.Price : item.Price / 2;
	}

	public bool TrySell( DeadlockMapTrigger shop, GameObject pawn, string itemKey )
	{
		if ( string.IsNullOrEmpty( itemKey ) || !Eligible( shop, pawn, true ) ||
			(ledger.InRound && GetComponent<DeadlockLaneRoutes>() is { Winner: > 0 }) ) return false;
		if ( IsHideout ? !ledger.SetPracticeItem( pawn, itemKey, false ) :
			!ledger.Sell( pawn, itemKey, Refund( pawn, itemKey ) ) ) return false;
		refundable.Remove( (pawn, itemKey) );
		var account = DeadlockSoulLedger.Account( pawn );
		foreach ( var (owner, gear) in equipped )
			if ( owner.IsValid() && DeadlockSoulLedger.Account( owner ) == account ) gear.Unequip( itemKey );
		return true;
	}

	private void Equip( GameObject pawn, string purchased = null )
	{
		var slots = ledger.Slots( pawn );
		if ( slots.Count == 0 ) return;
		if ( !equipped.TryGetValue( pawn, out var gear ) )
		{
			if ( pawn.GetComponent<DeadlockHero>() is not { Active: true } && StockPlayer( pawn ) is not { Active: true } ) return;
			equipped[pawn] = gear = new Gear( pawn );
		}
		foreach ( var key in slots )
			if ( Resolve( key ) is { } item ) gear.Apply( item, key == purchased );
	}

	protected override void OnUpdate()
	{
		if ( ledger == null || !Networking.IsHost || Scene.IsEditor ) return;
		bool available = DealerWindow;
		// Closing the menu keeps the refund. Leaving the volume ends it for this purchase.
		expired.Clear();
		foreach ( var (purchase, source) in refundable )
			if ( !source.IsValid() || source.Volume is not { Active: true } volume ||
				!purchase.Pawn.IsValid() || !purchase.Pawn.Enabled || !Touching( purchase.Pawn, volume ) )
				expired.Add( purchase );
		foreach ( var purchase in expired ) refundable.Remove( purchase );
		if ( dealersOpen != available ) SetDealers( available );
		if ( Time.Now >= nextScan )
		{
			nextScan = Time.Now + .2f;
			foreach ( var pawn in equipped.Keys.Where( x => !x.IsValid() || !x.Enabled ).ToArray() )
			{
				equipped[pawn].Remove();
				equipped.Remove( pawn );
			}
			walletOwner = null;
			void Bind( Component pawn )
			{
				if ( !pawn.Active ) return;
				Equip( pawn.GameObject );
				if ( !pawn.IsProxy && !walletOwner.IsValid() ) walletOwner = pawn.GameObject;
			}
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Bind( pc );
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Bind( hero );
			if ( dealersOpen && !Application.IsDedicatedServer )
			{
				nearby = null;
				foreach ( var dealer in Dealers )
				{
					var local = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy && AtDealer( dealer, p.GameObject ) )?.GameObject ??
						Scene.GetAllComponents<DeadlockHero>().FirstOrDefault( h => !h.IsProxy && AtDealer( dealer, h.GameObject ) )?.GameObject;
					if ( !local.IsValid() ) continue;
					nearby = dealer;
					dealerVisitor = local;
					break;
				}
			}
		}
		foreach ( var gear in equipped.Values ) gear.Tick();
		if ( Application.IsDedicatedServer || !Scene.Camera.IsValid() || (Catalog.Count == 0 && ShopItems.Count == 0) || Routes is { Winner: > 0 } )
		{
			CloseMenu();
			return;
		}
		if ( !Browsing && !menuToggle && walletOwner.IsValid() && (IsHideout || Routes is { RoundLive: true }) )
		{
			bool practice = IsHideout;
			int value = practice ? ItemValue( walletOwner ) : ledger.Balance( walletOwner );
			if ( shownBalance != value )
			{
				shownBalance = value;
				walletText = practice ? $"{value:N0} ITEM VALUE" : $"{value:N0} {SoulsLabel}";
			}
			if ( !practice || value > 0 )
				Scene.Camera.Hud.DrawText( walletText, 18, new Color( .48f, 1f, .8f ),
					new Vector2( Screen.Width * .12f, Screen.Height * (practice ? .76f : .81f) ), TextFlag.Center );
		}
		if ( dealersOpen && nearby.IsValid() && AtDealer( nearby, dealerVisitor ) )
		{
			Draw( null, dealerVisitor, true, nearby );
			return;
		}
		foreach ( var shop in Shops )
		{
			if ( !shop.IsValid() || !shop.Active || !shop.Inside ) continue;
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
				if ( !pc.IsProxy && Eligible( shop, pc.GameObject ) ) { Draw( shop, pc.GameObject, false ); return; }
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
				if ( !hero.IsProxy && Eligible( shop, hero.GameObject ) ) { Draw( shop, hero.GameObject, true ); return; }
		}
		CloseMenu();
	}


	private sealed class Gear( GameObject pawn )
	{
		private readonly HashSet<string> applied = [];
		private readonly DeadlockHero hero = pawn.GetComponent<DeadlockHero>();
		private readonly PlayerController pc = pawn.GetComponent<PlayerController>();
		private readonly Component stock = StockPlayer( pawn );
		private float health, speed, regen;

		internal void Apply( Item item, bool purchased )
		{
			if ( !applied.Add( item.Key ) ) return;
			switch ( item.Key )
			{
				case "upgrade_health":
				case DealerKey:
					health = item.Primary;
					if ( hero.IsValid() ) hero.SetGearHealth( health, purchased );
					else Shift( health, 0, purchased );
					break;
				case "upgrade_sprint_booster":
					speed = item.Primary;
					if ( hero.IsValid() ) { hero.GearSprint = speed; regen = item.Secondary; }
					else Shift( 0, speed );
					break;
				case "upgrade_improved_stamina" when hero.IsValid():
					hero.GearStamina = item.Primary;
					hero.GearRecovery = item.Secondary;
					break;
				case "upgrade_clip_size" when hero.IsValid():
					hero.GearClip = item.Primary;
					hero.GearDamage = item.Secondary;
					break;
			}
		}

		internal void Tick()
		{
			if ( regen > 0 && hero.IsValid() && hero.IsOutOfCombat ) hero.Heal( regen * Time.Delta );
		}

		internal void Unequip( string key )
		{
			if ( !applied.Remove( key ) ) return;
			switch ( key )
			{
				case "upgrade_health":
					if ( hero.IsValid() ) hero.SetGearHealth( 0, true );
					else Shift( -health, 0, true );
					health = 0;
					break;
				case "upgrade_sprint_booster":
					if ( hero.IsValid() ) hero.GearSprint = 0;
					else Shift( 0, -speed );
					speed = regen = 0;
					break;
				case "upgrade_improved_stamina" when hero.IsValid():
					hero.GearStamina = hero.GearRecovery = 0;
					break;
				case "upgrade_clip_size" when hero.IsValid():
					hero.GearClip = hero.GearDamage = 0;
					break;
			}
		}

		private void Shift( float hp, float sprint, bool purchased = false )
		{
			if ( !pawn.IsValid() ) return;
			if ( sprint != 0 && pc.IsValid() ) pc.RunSpeed += sprint;
			if ( hp != 0 && stock.IsValid() && Game.TypeLibrary.GetType<Component>( "Player" ) is { } type &&
				type.GetProperty( "MaxHealth" )?.GetValue( stock ) is float max &&
				type.GetProperty( "Health" )?.GetValue( stock ) is float current )
			{
				var limit = Math.Max( 1, max + hp );
				type.GetProperty( "MaxHealth" ).SetValue( stock, limit );
				if ( current > 0 ) type.GetProperty( "Health" ).SetValue( stock, Math.Clamp( current + (purchased ? hp : 0), 1f, limit ) );
			}
			foreach ( var bridge in pawn.Scene.GetAllComponents<DeadlockBridgeBonus>() )
				if ( bridge.Active && bridge.Pawn == pawn ) bridge.ShiftBase( hp, sprint );
		}

		internal void Remove()
		{
			if ( hero.IsValid() )
			{
				hero.SetGearHealth( 0 );
				hero.GearSprint = hero.GearStamina = hero.GearRecovery = hero.GearClip = hero.GearDamage = 0;
			}
			else Shift( -health, -speed );
		}
	}
}

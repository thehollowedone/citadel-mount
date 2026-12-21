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

	private Item Resolve( string key ) => key == DealerKey ? DealerOffer : Catalog.Find( i => i.Key == key ) ?? bonuses.GetValueOrDefault( key );
	private readonly Dictionary<string, Item> bonuses = [];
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
		[Property] public Dictionary<string, float> Stats { get; set; }
		// An item with no stat table is one whose whole effect is an active or a proc, which only a hero runs - bar
		// the two upgrades whose effect is a Primary/Secondary pair and which a stock pawn carries itself.
		public bool MountedOnly => Stats != null ? !Stats.ContainsKey( "BonusHealth" ) && !Stats.ContainsKey( "BonusSprintSpeed" ) &&
			!Stats.ContainsKey( "BonusHealthRegen" ) && !Stats.ContainsKey( "OutOfCombatHealthRegen" )
			: Key is not ( "upgrade_health" or "upgrade_sprint_booster" );
		public string Description( bool mounted ) => !ShowDescription ? "" : Key switch
		{
			DealerKey => "Free in exchange for a smaller health bonus.",
			"upgrade_sprint_booster" => $"+{Secondary} health/sec out of combat",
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
	private GameObject walletHero;
	private string walletText;
	private int shownBalance = -1;
	private readonly Dictionary<string, Listing> listings = [];
	public bool IsHideout => GetComponent<DeadlockEncounters>() is { Training: true };

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor ) return;
		// The menu and the HUD read the ledger's published wallet and these listings, so both exist on
		// every machine; only the host's refunds, gear and dealer windows need the host.
		ledger = Scene.GetSystem<DeadlockSoulLedger>();
		listings.Clear();
		cachedSection = -1;
		cards.Clear();
		bonuses.Clear();
		foreach ( var listing in ShopItems )
			if ( listing.Price is > 0 and <= 1000000 && !string.IsNullOrEmpty( listing.Key ) )
			{
				listings[listing.Key] = listing;
				// Every listing is an equipped item, stat bonuses or not: an active or a proc item with no always-on
				// stat still has to reach the hero's item component, which is where the effect registers.
				bonuses[listing.Key] = new Item
				{
					Key = listing.Key, Price = listing.Price,
					Stats = listing.Bonuses is { Count: > 0 } ? listing.Bonuses : null
				};
			}
		if ( !Networking.IsHost ) return;
		ledger.ChangedRound += ResetGear;
		if ( !Application.IsDedicatedServer )
		{
			menuActions = Input.ActionNames.Where( CapturedActions.Contains ).ToArray();
			inputHook = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -200, CaptureMenuInput,
				nameof( DeadlockStore ), "Shop input" );
			// After the chrome, so the queue sits over the vitals rather than under them.
			quickBuyHook = Scene.AddHook( GameObjectSystem.Stage.FinishUpdate, 1, DrawQuickBuy,
				nameof( DeadlockStore ), "Quickbuy HUD" );
		}
	}

	protected override void OnDisabled()
	{
		inputHook?.Dispose();
		inputHook = null;
		quickBuyHook?.Dispose();
		quickBuyHook = null;
		if ( ledger != null ) ledger.ChangedRound -= ResetGear;
		icons.Clear();
		ResetGear();
		ledger = null;
	}

	private void ResetGear()
	{
		refundable.Clear();
		expired.Clear();
		shopContacts.Clear();
		SetDealers( false );
		foreach ( var gear in equipped.Values ) gear.Remove();
		// The pickups a match paid go with its gear, and the deck they came from is dealt again.
		foreach ( var pawn in equipped.Keys ) pawn.GetComponent<DeadlockHero>()?.ClearPickups();
		equipped.Clear();
		GetComponent<DeadlockEncounters>()?.ForgetPowerupDeck();
		nextScan = 0;
		CloseMenu();
		walletOwner = null;
	}

	public string[] Items( GameObject pawn ) => ledger?.Slots( pawn ).ToArray() ?? [];

	/// <summary>
	/// The spirit a pawn's mounted gear adds: the TechPower its owned items carry (a spirit item's own property),
	/// which the ability casts read for their spirit scaling. The hero's gear fields belong to its own files, so the
	/// total lives here.
	/// </summary>
	public float TechPower( GameObject pawn ) => equipped.TryGetValue( pawn, out var gear ) ? gear.TechPower : 0f;

	/// <summary>The pawn's team per the soul ledger, for the item actives' ally healing.</summary>
	internal int Team( GameObject pawn ) => ledger?.Team( pawn ) ?? 0;

	/// <summary>
	/// Whether a live round installed the ledger's teams. Without them its team call answers the same side for
	/// every pawn, so an item's enemy test has to fall back to the map's own team rule instead.
	/// </summary>
	internal bool HasTeams => ledger?.TeamOf is not null;

	/// <summary>Credits a pawn's soul balance directly: what an item that pays over time (Goose Egg) pays out.</summary>
	internal void AwardGold( GameObject pawn, int amount )
	{
		if ( ledger is null || !Networking.IsHost || amount <= 0 || !pawn.IsValid() ) return;
		ledger.Award( pawn, ledger.Team( pawn ), amount );
	}

	/// <summary>
	/// Re-sums a pawn's gear: what an item's conditional stats moved, and what a permanent pickup added. A pawn with
	/// an empty inventory gets its gear here, because a pickup pays a hero who has bought nothing.
	/// </summary>
	internal void RecalculateGear( GameObject pawn, bool purchased = false )
	{
		if ( !Networking.IsHost || !pawn.IsValid() ) return;
		if ( !equipped.ContainsKey( pawn ) ) Equip( pawn );
		if ( equipped.TryGetValue( pawn, out var gear ) ) gear.Recalculate( purchased );
	}

	/// <summary>
	/// The key that fires an equipped active item, as the player's bind table names it (its own Item1..Item4 slot),
	/// or null when the item isn't an equipped active. The hero's own registry answers first because it holds the
	/// order the actives were registered in; a client that has no such component reads the inventory order.
	/// </summary>
	internal string ItemActiveKey( GameObject pawn, IReadOnlyList<string> slots, string key )
	{
		if ( !slots.Contains( key ) ) return null;
		if ( pawn.IsValid() && pawn.GetComponentInParent<DeadlockItemActives>() is { } actives && actives.IsValid() &&
			actives.KeyLabel( key ) is { } bound ) return bound;
		int index = 0;
		foreach ( var slot in slots )
		{
			if ( slot == DealerKey ) continue;
			if ( !listings.TryGetValue( slot, out var listing ) || !listing.Active ) continue;
			if ( slot == key ) return ActiveSlotKey( index );
			index++;
		}
		return null;
	}

	/// <summary>The key the player's own binds put on the n-th item active (Z, X, C, V by default).</summary>
	private static string ActiveSlotKey( int index )
	{
		var verb = index switch
		{
			0 => HeroBinds.Item1,
			1 => HeroBinds.Item2,
			2 => HeroBinds.Item3,
			_ => HeroBinds.Item4
		};
		return HeroBinds.Parse( verb ).Keys is { Length: > 0 } keys ? string.Join( '+', keys ).ToUpperInvariant() : null;
	}

	public int ItemValue( GameObject pawn )
	{
		if ( ledger is null ) return 0;
		var slots = ledger.Slots( pawn );
		int value = 0;
		for ( int i = 0; i < slots.Count; ++i )
			if ( listings.TryGetValue( slots[i], out var listing ) ) value += listing.Price;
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

	private void TradeSound( DeadlockMapTrigger shop, GameObject pawn, string key, bool sale )
	{
		if ( !shop.ShopAudio.IsValid() || pawn.Network.IsProxy || Application.IsDedicatedServer ) return;
		var item = listings.GetValueOrDefault( key );
		shop.ShopAudio.PlayCue( sale ? "Item.Destroy" : item is { Tier: 4 } ? "Mod.Activate." + item.Category : "Mod.Activate" );
		if ( !sale && item != null ) shop.ShopAudio.OnPurchase( item.Category );
	}

	private int UpgradeCost( Listing listing, IReadOnlyList<string> slots )
	{
		int cost = listing.Price;
		if ( listing.Components is { Length: > 0 } parts )
			foreach ( var key in slots )
				if ( parts.Contains( key ) && listings.TryGetValue( key, out var part ) ) cost -= part.Price;
		return cost;
	}

	public bool TryBuy( DeadlockMapTrigger shop, GameObject pawn, string itemKey )
	{
		if ( string.IsNullOrEmpty( itemKey ) || !Eligible( shop, pawn, true ) ||
			(ledger.InRound && GetComponent<DeadlockLaneRoutes>() is { Winner: > 0 }) ) return false;
		listings.TryGetValue( itemKey, out var listing );
		var parts = listing?.Components ?? Array.Empty<string>();
		var id = DeadlockSoulLedger.Account( pawn );
		var replacement = Resolve( itemKey );
		if ( IsHideout )
		{
			if ( listing == null || !ledger.SetPracticeItem( pawn, itemKey, true, parts ) ) return false;
		}
		else
		{
			if ( itemKey == DealerKey || replacement == null || (listing != null && replacement.Price != listing.Price) ||
				(replacement.MountedOnly && !pawn.GetComponent<DeadlockHero>().IsValid()) ) return false;
			var slots = ledger.Slots( pawn );
			int cost = listing == null ? replacement.Price : UpgradeCost( listing, slots );
			// An upgrade retains the sale value of its components, including older purchases.
			int undo = cost;
			foreach ( var key in slots )
				if ( parts.Contains( key ) ) undo += Refund( pawn, key );
			if ( !ledger.Purchase( pawn, itemKey, cost, parts ) ) return false;
			foreach ( var key in parts ) refundable.Remove( (id, key) );
			refundable[(id, itemKey)] = (pawn, shop, undo);
		}
		if ( parts.Length > 0 )
			foreach ( var (owner, gear) in equipped )
				if ( owner.IsValid() && DeadlockSoulLedger.Account( owner ) == id )
					gear.ReplaceComponents( parts, replacement );
		Equip( pawn, itemKey );
		// A queued item bought at the counter leaves the queue, whichever way it was paid for.
		quickBuy.GetValueOrDefault( DeadlockSoulLedger.Account( pawn ) )?.Remove( itemKey );
		TradeSound( shop, pawn, itemKey, false );
		return true;
	}

	// A sale consumes the account's receipt, even when a different pawn owns the inventory now.
	// Only the original buyer can undo a purchase while still at its counter.
	private readonly Dictionary<(Guid Account, string Key), (GameObject Pawn, DeadlockMapTrigger Shop, int Amount)> refundable = [];
	private readonly List<(Guid Account, string Key)> expired = [];
	private readonly Dictionary<(GameObject Pawn, DeadlockMapTrigger Shop), bool> shopContacts = [];

	private void ExpireRefunds()
	{
		if ( refundable.Count == 0 ) return;
		foreach ( var (purchase, source) in refundable )
		{
			if ( !source.Pawn.IsValid() || DeadlockSoulLedger.Account( source.Pawn ) != purchase.Account )
			{
				expired.Add( purchase );
				continue;
			}
			var contact = (source.Pawn, source.Shop);
			if ( !shopContacts.TryGetValue( contact, out bool present ) )
			{
				present = source.Pawn.Enabled && source.Shop.IsValid() && source.Shop.Active &&
					source.Shop.Volume is { Active: true, IsTrigger: true } volume && Touching( source.Pawn, volume );
				shopContacts[contact] = present;
			}
			if ( !present ) expired.Add( purchase );
		}
		foreach ( var purchase in expired ) refundable.Remove( purchase );
		expired.Clear();
		shopContacts.Clear();
	}

	private int Refund( GameObject pawn, string key )
	{
		if ( IsHideout || key == DealerKey || Resolve( key ) is not { } item ) return 0;
		return refundable.TryGetValue( (DeadlockSoulLedger.Account( pawn ), key), out var source ) &&
			source.Pawn == pawn && Eligible( source.Shop, pawn )
			? source.Amount : item.Price / 2;
	}

	public bool TrySell( DeadlockMapTrigger shop, GameObject pawn, string itemKey )
	{
		if ( string.IsNullOrEmpty( itemKey ) || !Eligible( shop, pawn, true ) ||
			(ledger.InRound && GetComponent<DeadlockLaneRoutes>() is { Winner: > 0 }) ) return false;
		if ( IsHideout ? !ledger.SetPracticeItem( pawn, itemKey, false ) :
			!ledger.Sell( pawn, itemKey, Refund( pawn, itemKey ) ) ) return false;
		var account = DeadlockSoulLedger.Account( pawn );
		refundable.Remove( (account, itemKey) );
		foreach ( var (owner, gear) in equipped )
			if ( owner.IsValid() && DeadlockSoulLedger.Account( owner ) == account ) gear.Unequip( itemKey );
		TradeSound( shop, pawn, itemKey, true );
		return true;
	}

	internal bool InCombat( GameObject pawn ) => equipped.TryGetValue( pawn, out var gear ) && gear.InCombat;

	private void Equip( GameObject pawn, string purchased = null )
	{
		var slots = ledger.Slots( pawn );
		// Track stock combat before the first purchase. A bridge can grant sprint
		// to a player with an empty inventory.
		if ( slots.Count == 0 && pawn.GetComponent<PlayerController>() is null ) return;
		if ( !equipped.TryGetValue( pawn, out var gear ) )
		{
			if ( pawn.GetComponent<DeadlockHero>() is not { Active: true } && StockPlayer( pawn ) is not { Active: true } ) return;
			equipped[pawn] = gear = new Gear( pawn, this );
		}
		foreach ( var key in slots )
			if ( Resolve( key ) is { } item ) gear.Apply( item, key == purchased );
	}

	protected override void OnUpdate()
	{
		if ( ledger == null || !Networking.IsHost || Scene.IsEditor ) return;
		bool available = DealerWindow;
		// Closing the menu keeps the refund. Leaving the volume ends it for this purchase.
		ExpireRefunds();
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
			walletHero = null;
			void Bind( Component pawn )
			{
				if ( !pawn.Active ) return;
				Equip( pawn.GameObject );
				if ( !pawn.IsProxy && !walletOwner.IsValid() ) walletOwner = pawn.GameObject;
			}
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() ) Bind( pc );
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			{
				Bind( hero );
				// The hero a round pays: the one this machine plays, or the first of ours otherwise.
				if ( !hero.Active || hero.IsProxy || (walletHero.IsValid() && !hero.IsLocalPlayerPawn) ) continue;
				walletHero = hero.GameObject;
			}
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
			// Auto-buy asks on the same cadence as the wallet scan; the shop volumes are the expensive half of it.
			AutoBuyQueued();
		}
		foreach ( var gear in equipped.Values ) gear.Tick();
		UpdateQuickBuy();
		if ( Application.IsDedicatedServer || !Scene.Camera.IsValid() || (Catalog.Count == 0 && ShopItems.Count == 0) || Routes is { Winner: > 0 } )
		{
			CloseMenu();
			return;
		}
		// A player's wallet is worth showing wherever they hold one: the hideout counts what the borrowed
		// gear is worth, and everywhere else counts souls, whether a round is running or the free play
		// before it. A round pays the hero the player is in, so its balance reads then; with no round
		// running the pawn's own wallet is the one the shops spend from.
		if ( !CoversHud && walletOwner.IsValid() )
		{
			bool practice = IsHideout;
			GameObject owner = !practice && Routes is { RoundLive: true } && walletHero.IsValid() ? walletHero : walletOwner;
			int value = practice ? ItemValue( walletOwner ) : ledger.Balance( owner );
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


	private sealed class Gear( GameObject pawn, DeadlockStore owner )
	{
		private readonly Dictionary<string, Item> applied = [];
		private readonly DeadlockHero hero = pawn.GetComponent<DeadlockHero>();
		private readonly PlayerController pc = pawn.GetComponent<PlayerController>();
		private readonly Component stock = StockPlayer( pawn );
		private DeadlockItemActives actives;
		private float health, speed, appliedSpeed, regen, rest;
		private float? previousDeficit;
		private float combatUntil;
		private float techPower;
		internal bool InCombat => Time.Now < combatUntil;
		internal float TechPower => techPower;

		internal void Apply( Item item, bool purchased )
		{
			if ( applied.TryAdd( item.Key, item ) ) Recalculate( purchased );
		}

		internal void Unequip( string key )
		{
			if ( applied.Remove( key ) ) Recalculate( true );
		}

		internal void ReplaceComponents( string[] components, Item replacement )
		{
			bool changed = false;
			foreach ( var part in components ) changed |= applied.Remove( part );
			if ( !changed ) return;
			// Apply the net health change once so a temporary lower maximum cannot heal the player.
			if ( replacement != null ) applied.TryAdd( replacement.Key, replacement );
			Recalculate( true );
		}

		internal void Recalculate( bool purchased )
		{
			float hp = 0, sprint = 0, stamina = 0, recovery = 0, clipPercent = 0, clipBonus = 0, damage = 0;
			float bulletResist = 0, techResist = 0, fireRate = 0, moveSpeed = 0, cooldown = 0, lifesteal = 0, reload = 0;
			float meleeDamage = 0, healthPercent = 0;
			float regenAmp = 0, attackRange = 0, closeRange = 0, closeDistance = 0, longRange = 0, longDistance = 0, npcDamage = 0, npcResist = 0;
			float meleeResist = 0, statusResist = 0, slowResist = 0, allDamage = 0, bulletSpeed = 0;
			float healAmpCast = 0, ultCooldown = 0, gravityScale = 0, shootPenalty = 0, itemCooldown = 0, spiritPercent = 0;
			regen = rest = 0;
			techPower = 0;
			foreach ( var item in applied.Values )
			{
				if ( item.Stats is { } stats )
				{
					hp += stats.GetValueOrDefault( "BonusHealth" );
					sprint += stats.GetValueOrDefault( "BonusSprintSpeed" );
					regen += stats.GetValueOrDefault( "BonusHealthRegen" );
					rest += stats.GetValueOrDefault( "OutOfCombatHealthRegen" );
					stamina += stats.GetValueOrDefault( "Stamina" );
					recovery += stats.GetValueOrDefault( "StaminaCooldownReduction" );
					clipPercent += stats.GetValueOrDefault( "BonusClipSizePercent" );
					clipBonus += stats.GetValueOrDefault( "BonusClipSize" );
					damage += stats.GetValueOrDefault( "BaseAttackDamagePercent" );
					bulletResist += stats.GetValueOrDefault( "BulletResist" );
					techResist += stats.GetValueOrDefault( "TechResist" );
					fireRate += stats.GetValueOrDefault( "BonusFireRate" );
					moveSpeed += stats.GetValueOrDefault( "BonusMoveSpeed" );
					cooldown += stats.GetValueOrDefault( "CooldownReduction" );
					lifesteal += stats.GetValueOrDefault( "BulletLifestealPercent" );
					reload += stats.GetValueOrDefault( "ReloadSpeedMultipler" );
					regenAmp += stats.GetValueOrDefault( "HealAmpRegenPercent" );
					attackRange += stats.GetValueOrDefault( "BonusAttackRangePercent" );
					closeRange += stats.GetValueOrDefault( "CloseRangeBonusWeaponPower" );
					closeDistance += stats.GetValueOrDefault( "CloseRangeBonusDamageRange" );
					longRange += stats.GetValueOrDefault( "LongRangeBonusWeaponPower" );
					longDistance += stats.GetValueOrDefault( "LongRangeBonusWeaponPowerMinRange" );
					npcDamage += stats.GetValueOrDefault( "NonPlayerBonusWeaponPower" );
					npcResist += stats.GetValueOrDefault( "NonPlayerBulletResist" );
					meleeDamage += stats.GetValueOrDefault( "MeleeDamagePercent" );
					healthPercent += stats.GetValueOrDefault( "MaxHealthLossPercent" ) + stats.GetValueOrDefault( "BonusBaseHealth" );
					meleeResist += stats.GetValueOrDefault( "MeleeResistPercent" );
					statusResist += stats.GetValueOrDefault( "StatusResistancePercent" ) + stats.GetValueOrDefault( "InnateStatusResistancePercent" ) +
						stats.GetValueOrDefault( "FervorStatusResistancePercent" );
					slowResist += stats.GetValueOrDefault( "SlowResistancePercent" );
					allDamage += stats.GetValueOrDefault( "BonusDamagePercent" );
					bulletSpeed += stats.GetValueOrDefault( "BonusBulletSpeedPercent" );
					healAmpCast += stats.GetValueOrDefault( "HealAmpCastPercent" );
					ultCooldown += stats.GetValueOrDefault( "UltimateCooldownReduction" );
					gravityScale += stats.GetValueOrDefault( "GravityScale" );
					shootPenalty += stats.GetValueOrDefault( "MoveWhileShootingSpeedPenaltyReductionPercent" );
					itemCooldown += stats.GetValueOrDefault( "ItemCooldownReduction" );
					// The game's spirit stat: the store whitelists it under the three names items use for it.
					techPower += stats.GetValueOrDefault( "TechPower" ) + stats.GetValueOrDefault( "SpiritPower" ) +
						stats.GetValueOrDefault( "SpiritPowerInnate" );
					spiritPercent += stats.GetValueOrDefault( "TechPowerPercent" );
					continue;
				}
				switch ( item.Key )
				{
					case "upgrade_health":
					case DealerKey: hp += item.Primary; break;
					case "upgrade_sprint_booster": sprint += item.Primary; rest += item.Secondary; break;
					case "upgrade_improved_stamina": stamina += item.Primary; recovery += item.Secondary; break;
					case "upgrade_clip_size": clipPercent += item.Primary; damage += item.Secondary; break;
				}
			}
			if ( hero.IsValid() )
			{
				// Item actives and their conditional stats ride the same totals. The component exists for heroes
				// only - a stock pawn reads nothing else that folds in here.
				if ( !actives.IsValid() ) actives = pawn.Components.GetOrCreate<DeadlockItemActives>();
				actives.Sync( applied.Keys, owner );
				actives.ItemCooldownReduction = itemCooldown;
				var sums = new DeadlockItemActives.Contribution();
				actives.Contribute( ref sums );
				damage += sums.Damage;
				fireRate += sums.FireRate;
				clipBonus += sums.Clip;
				clipPercent += sums.ClipPercent;
				moveSpeed += sums.MoveSpeed;
				sprint += sums.Sprint;
				cooldown += sums.Cooldown;
				techPower += sums.Spirit;
				// Boundless Spirit's percent rides the whole spirit total, the levels' boons included.
				techPower *= 1f + Math.Clamp( spiritPercent, -90, 100 ) * .01f;
				// The permanent pickups a breakable's deck paid are summed here too, so they reach the weapon, the
				// cooldowns and the ability scales through the fields below rather than a reader of their own.
				techPower += hero.PickupTechPower;
				hp += hero.PickupHealth;
				damage += hero.PickupWeaponDamage;
				fireRate += hero.PickupFireRate;
				clipPercent += hero.PickupClipPercent;
				moveSpeed += hero.PickupMoveSpeed;
				cooldown += hero.PickupCooldownReduction;
				bulletResist += hero.PickupBulletResist;
				techResist += hero.PickupTechResist;
				hp += sums.Health;
				bulletResist += sums.BulletResist;
				techResist += sums.TechResist;
				meleeDamage += sums.MeleeDamage;
				lifesteal += sums.Lifesteal;
				reload += sums.Reload;
				allDamage += sums.AllDamage;
				meleeResist += sums.MeleeResist;
				statusResist += sums.StatusResist;
				slowResist += sums.SlowResist;
				shootPenalty += sums.MoveShootPenalty;

				// The percent lands first: SetGearHealth scales its delta by the current factor.
				hero.SetHealthPercent( Math.Clamp( healthPercent, -90, 100 ) );
				hero.SetGearHealth( hp, purchased );
				hero.GearSprint = sprint;
				hero.GearStamina = stamina;
				hero.GearRecovery = Math.Clamp( recovery, -100, 90 );
				hero.GearClipPercent = Math.Max( -99, clipPercent );
				hero.GearClipBonus = Math.Max( 0, clipBonus );
				hero.GearDamage = Math.Max( -100, damage );
				hero.GearBulletResist = Math.Clamp( bulletResist, -100, 90 );
				hero.GearTechResist = Math.Clamp( techResist, -100, 90 );
				hero.GearFireRate = Math.Max( -99, fireRate );
				hero.GearMoveSpeed = moveSpeed;
				hero.GearCooldownReduction = Math.Clamp( cooldown, -100, 90 );
				hero.GearLifesteal = lifesteal;
				hero.GearReloadSpeed = Math.Clamp( reload, -80, 100 );
				hero.GearRegenAmp = regenAmp;
				hero.GearAttackRangePercent = Math.Max( -99, attackRange );
				hero.GearCloseRange = closeRange;
				hero.GearCloseRangeDistance = Math.Max( 0, closeDistance );
				hero.GearLongRange = longRange;
				hero.GearLongRangeDistance = Math.Max( 0, longDistance );
				hero.GearNonPlayerDamage = Math.Max( -100, npcDamage );
				hero.GearNonPlayerResist = Math.Clamp( npcResist, -100, 90 );
				hero.GearMeleeDamage = Math.Max( -100, meleeDamage );
				hero.GearHealthPercent = Math.Clamp( healthPercent, -90, 100 );
				hero.GearMeleeResist = Math.Clamp( meleeResist, -100, 90 );
				hero.GearStatusResist = Math.Clamp( statusResist, -90, 90 );
				hero.GearSlowResist = Math.Clamp( slowResist, -90, 90 );
				hero.GearAllDamagePercent = Math.Max( -100, allDamage );
				hero.GearBulletSpeedPercent = Math.Max( -99, bulletSpeed );
				hero.GearHealAmpCast = healAmpCast;
				hero.GearUltCooldownReduction = Math.Clamp( ultCooldown, -100, 90 );
				hero.GearGravityScale = gravityScale;
				hero.GearMoveShootPenaltyReduction = Math.Clamp( shootPenalty, 0, 100 );
				// The ability surface the spirit passives lend: the casts read these off the hero.
				hero.GearAbilityRange = actives.AbilityRangePercent + hero.PickupAbilityRange;
				hero.GearAbilityRadius = actives.AbilityRadiusPercent + hero.PickupAbilityRadius;
				hero.GearAbilityDuration = actives.AbilityDurationPercent;
				hero.GearAbilityCharges = actives.BonusCharges;
				hero.GearChargeInterval = actives.ChargeIntervalReduction;
				hero.GearChargedCooldown = actives.ChargedCooldownReduction;
				hero.GearTechLifesteal = actives.TechLifestealPercent;
				hero.GearTechDamage = actives.TechDamagePercent;
				hero.SyncSignatureCharges();
				itemCooldown = Math.Clamp( itemCooldown, -100, 90 );
			}
			else
			{
				float next = InCombat ? 0 : sprint;
				Shift( hp - health, next - appliedSpeed, purchased );
				appliedSpeed = next;
			}
			health = hp;
			speed = sprint;
		}

		internal void Tick()
		{
			if ( !hero.IsValid() )
			{
				TickStock();
				return;
			}
			float rate = regen + (hero.IsOutOfCombat ? rest : 0);
			// Chonky's no-damage regen ticks with the rest of it.
			if ( actives.IsValid() )
				rate += actives.NoDamageRegen( hero.MaxHealth );
			if ( rate > 0 ) hero.Heal( rate * Time.Delta );
		}

		private void TickStock()
		{
			if ( !stock.IsValid() || !stock.Active || !pc.IsValid() || !pc.Active ||
				Game.TypeLibrary.GetType<Component>( "Player" ) is not { } type ||
				type.GetProperty( "Health" ) is not { } hp || hp.GetValue( stock ) is not float current ||
				type.GetProperty( "MaxHealth" )?.GetValue( stock ) is not float maximum ||
				!(current > 0 && current <= maximum) || !float.IsFinite( maximum ) )
			{
				previousDeficit = null;
				return;
			}
			// Buying and selling health changes both values together. Only a larger
			// deficit counts as damage. Track full health too so the first hit interrupts.
			float deficit = maximum - current;
			if ( (previousDeficit is float prior && deficit > prior + .001f) ||
				(!pc.IsProxy && (Input.Down( "Attack1" ) || Input.Down( "Melee" ))) )
				combatUntil = Time.Now + DeadlockHero.DefaultOutOfCombatDelay;
			float next = InCombat ? 0 : speed;
			if ( next != appliedSpeed )
			{
				Shift( 0, next - appliedSpeed );
				appliedSpeed = next;
			}
			float rate = regen + (InCombat ? 0 : rest);
			if ( deficit > 0 && rate > 0 )
			{
				current = Math.Min( maximum, current + rate * Time.Delta );
				hp.SetValue( stock, current );
			}
			previousDeficit = maximum - current;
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
				hero.GearSprint = hero.GearStamina = hero.GearRecovery = hero.GearClipPercent = hero.GearClipBonus = hero.GearDamage = 0;
				hero.GearBulletResist = hero.GearTechResist = hero.GearMoveSpeed = hero.GearRegenAmp = 0;
				hero.GearFireRate = hero.GearReloadSpeed = hero.GearCooldownReduction = hero.GearLifesteal = hero.GearAttackRangePercent = 0;
				hero.GearCloseRange = hero.GearCloseRangeDistance = hero.GearLongRange = hero.GearLongRangeDistance = 0;
				hero.GearNonPlayerDamage = hero.GearNonPlayerResist = 0;
				hero.GearMeleeDamage = 0;
				hero.GearMeleeResist = hero.GearStatusResist = hero.GearSlowResist = hero.GearAllDamagePercent = 0;
				hero.GearBulletSpeedPercent = hero.GearHealAmpCast = hero.GearUltCooldownReduction = 0;
				hero.GearGravityScale = hero.GearMoveShootPenaltyReduction = 0;
				hero.GearAbilityRange = hero.GearAbilityRadius = hero.GearAbilityDuration = 0;
				hero.GearAbilityCharges = hero.GearChargeInterval = hero.GearChargedCooldown = 0;
				hero.GearTechLifesteal = hero.GearTechDamage = 0;
				hero.SetHealthPercent( 0 );
				actives?.Sync( [], owner );
			}
			else Shift( -health, -appliedSpeed );
		}
	}
}

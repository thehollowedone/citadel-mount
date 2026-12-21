using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The quickbuy: the queue the game keeps beside its shop. <c>cfg/citadel_keys.lst</c>'s <c>DEFAULT</c> template
/// binds PurchaseQuickbuy (<c>citadel_purchase_quickbuy</c>) to G, the shop page adds and removes entries on
/// right-click (<c>Citadel_Hud_Quickbuy_Instructional</c>), and the key buys the head of the queue while the player
/// is in range of a shop (<c>citadel_hotkeys_tooltip_purchase_quickbuy</c>). Every purchase is the counter's own
/// <c>TryBuy</c>, so the queue pays the listing's price, spends the ledger's souls and delivers the item through
/// the same component stack - there is one economy here, not two.
/// </summary>
public sealed partial class DeadlockStore
{
	// Templates/DEFAULT in cfg/citadel_keys.lst: "PurchaseQuickbuy" { "Key" "G" }. The shop's own key is the B
	// bound to OpenHeroSheet in the same table.
	private const string QuickBuyKey = "G";

	// The shipped client registers citadel_quickbuy_enable on ("If enabled, show quickbuy in the HUD") and
	// citadel_quickbuy_auto_buy_default off ("Default for whether auto-buy is enabled in normal games.").
	[Property] public bool QuickBuyHud { get; set; } = true;
	[Property] public bool QuickBuyAutoBuy { get; set; }

	// citadel_base_styles @defines: warningRed #ee5945, the wash the stylesheet gives a blocked queue.
	private static readonly Color WarningRed = new( 238f / 255f, 89f / 255f, 69f / 255f );

	// One queue per account, in the order it was queued: the head is what the key buys.
	private readonly Dictionary<Guid, List<string>> quickBuy = [];
	private IDisposable quickBuyHook;

	/// <summary>The pawn the panel and the key belong to: the hero a live round pays, else the local wallet's owner.</summary>
	private GameObject QuickBuyPawn => !IsHideout && Routes is { RoundLive: true } && walletHero.IsValid() ? walletHero : walletOwner;

	/// <summary>The queued keys, head first, or null when nothing is queued.</summary>
	internal List<string> Queue( GameObject pawn ) =>
		pawn.IsValid() && quickBuy.TryGetValue( DeadlockSoulLedger.Account( pawn ), out var keys ) ? keys : null;

	/// <summary>Where an item sits in the queue, 1-based, or 0 when it is not queued.</summary>
	internal int QueueIndex( GameObject pawn, string key )
	{
		var keys = Queue( pawn );
		return keys is null ? 0 : keys.IndexOf( key ) + 1;
	}

	/// <summary>Adds an item to the queue, or takes it back out: the shop page's right-click.</summary>
	internal void ToggleQueued( GameObject pawn, string key )
	{
		if ( !pawn.IsValid() || string.IsNullOrEmpty( key ) || !listings.ContainsKey( key ) ) return;
		var id = DeadlockSoulLedger.Account( pawn );
		if ( !quickBuy.TryGetValue( id, out var keys ) ) quickBuy[id] = keys = [];
		if ( !keys.Remove( key ) ) keys.Add( key );
	}

	/// <summary>What the head of the queue costs right now, crediting owned components the way the counter does.</summary>
	internal int QueuedCost( GameObject pawn, string key ) =>
		listings.TryGetValue( key, out var listing ) ? UpgradeCost( listing, ledger.Slots( pawn ) ) : 0;

	// The shop this pawn is standing in, asked exactly the way the counter asks it - the same volumes, the same
	// lane gate and the same team rule, so the key buys only where the counter would have sold.
	private DeadlockMapTrigger CounterInReach( GameObject pawn )
	{
		foreach ( var shop in Shops )
			if ( shop.IsValid() && shop.Active && Eligible( shop, pawn, true ) ) return shop;
		return null;
	}

	/// <summary>
	/// Buys the head of the queue on the shop's own path. The entry stays queued when the wallet cannot cover it,
	/// which is the state the game's prompt waits on; an entry this mode no longer sells, or one already carried,
	/// leaves the queue rather than blocking it.
	/// </summary>
	internal bool BuyQueued( GameObject pawn )
	{
		var keys = Queue( pawn );
		var shop = CounterInReach( pawn );
		if ( keys is null || shop is null ) return false;
		var slots = ledger.Slots( pawn );
		while ( keys.Count > 0 && (!listings.ContainsKey( keys[0] ) || slots.Contains( keys[0] )) ) keys.RemoveAt( 0 );
		if ( keys.Count == 0 ) return false;
		var key = keys[0];
		// A full inventory is the game's own refusal (Citadel_Hud_Quickbuy_Exceeds_Slots): the purchase would be
		// refunded by the ledger and the queue would keep asking, so it is asked here first.
		if ( slots.Count >= Capacity && !listings[key].Components.Any( part => slots.Contains( part ) ) ) return false;
		// TryBuy takes the key off the queue when it lands, so the purchase only has to be asked for.
		return ledger.Balance( pawn ) >= QueuedCost( pawn, key ) && TryBuy( shop, pawn, key );
	}

	// The key and, on the store's own scan, auto-buy. G's physical button is read off the keyboard the way the
	// shop's B is, because the verb table in HeroBinds answers a possessed hero and the counter is used outside one.
	private void UpdateQuickBuy()
	{
		if ( Application.IsDedicatedServer || !Input.Keyboard.Pressed( QuickBuyKey ) ) return;
		BuyQueued( QuickBuyPawn );
	}

	private void AutoBuyQueued()
	{
		if ( !QuickBuyAutoBuy ) return;
		BuyQueued( QuickBuyPawn );
	}

	/// <summary>
	/// #HudMini as the game draws it: the next item's icon in #HudMiniContents (70x70, 3px border, 5px radius,
	/// 4px in), its queue count in the 23px corner, the queue itself listed above it while the player is in a shop
	/// zone, and the key's prompt beside it once the entry can be bought.
	/// </summary>
	private void DrawQuickBuy()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor || !QuickBuyHud || CoversHud ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var viewport = new Vector2( Screen.Width, Screen.Height );
		var pawn = QuickBuyPawn;
		// .Empty #HudMini { visibility: collapse }: nothing is drawn for an empty queue.
		if ( viewport.x <= 0 || viewport.y <= 0 || !pawn.IsValid() ) return;
		var keys = Queue( pawn );
		if ( keys is not { Count: > 0 } || !listings.TryGetValue( keys[0], out var head ) ) return;

		float px = DeadlockHudStyle.RootScale( viewport );
		float scale = DeadlockHudStyle.ChromeScale( viewport );
		// #hud_signature's row: the four plates, the middle two raised.
		float rowTop = float.MaxValue;
		for ( int slot = 0; slot < 4; slot++ ) rowTop = MathF.Min( rowTop, DeadlockHudLayout.Plate( viewport, scale, slot ).Top );
		float rowLeft = DeadlockHudLayout.Plate( viewport, scale, 0 ).Left;
		float rowRight = DeadlockHudLayout.Plate( viewport, scale, 3 ).Right;
		float box = 70 * px, border = 3 * px;
		var mini = new Rect( (rowLeft + rowRight) * .5f - box * .5f, rowTop - 10 * px - box, box, box );

		bool inShop = CounterInReach( pawn ) is not null;
		var slots = ledger.Slots( pawn );
		bool full = slots.Count >= Capacity && !head.Components.Any( part => slots.Contains( part ) );
		bool ready = inShop && !full && ledger.Balance( pawn ) >= QueuedCost( pawn, keys[0] );
		// #HudMiniContents' own border, then the two states the stylesheet names: shardColor once the entry can be
		// bought, warningRed once the inventory has no room for it.
		var edge = ready ? DeadlockHudStyle.Shard : full ? WarningRed : DeadlockHudStyle.OffWhite.WithAlpha( .19f );
		var hud = camera.Hud;
		hud.DrawRect( mini, ready ? DeadlockHudStyle.Shard.WithAlpha( .38f ) : new Color( 0, 0, 0, .35f ), new Vector4( 5 * px ), new Vector4( border ), edge );
		if ( ShopTexture( head.IconPath ) is { } icon )
			hud.DrawTexture( icon, new Rect( mini.Center - new Vector2( box - 2 * border - 8 * px ) * .5f, new Vector2( box - 2 * border - 8 * px ) ) );

		// .QueueSize: 23x23 in the corner, shardColor behind the count once the head can be bought.
		float badge = 23 * px;
		var corner = new Rect( mini.Right - badge, mini.Top, badge, badge );
		hud.DrawRect( corner, ready ? DeadlockHudStyle.Shard : DeadlockHudStyle.OffWhite.WithAlpha( .31f ), new Vector4( 0, 0, 0, badge * .5f ) );
		hud.DrawText( new TextRendering.Scope( keys.Count.ToString(), DeadlockHudStyle.OffBlack, 14 * px, "Inter", 800 ), corner.Center, TextFlag.Center );

		if ( !inShop ) return;
		DrawQuickBuyQueue( hud, pawn, keys, mini, px );
		// #KeyboardHints: the key beside the next item's name, 18px semi-bold offWhite&99 at the stylesheet's
		// translateY(-8px), only while the entry can actually be bought.
		string hint = ready ? $"Press {QuickBuyKey} to purchase" :
			full ? "Slots Full" : $"Need {QueuedCost( pawn, keys[0] ) - ledger.Balance( pawn ):N0} more {SoulsLabel}";
		float hintLeft = mini.Right + 10 * px;
		var color = ready ? DeadlockHudStyle.OffWhite.WithAlpha( .6f ) : WarningRed;
		hud.DrawText( new TextRendering.Scope( head.Title, color, 18 * px, "Inter", 600 ),
			new Vector2( hintLeft, mini.Center.y - 9 * px ), TextFlag.LeftCenter );
		hud.DrawText( new TextRendering.Scope( hint, color, 14 * px, "Inter", 600 ),
			new Vector2( hintLeft, mini.Center.y + 9 * px ), TextFlag.LeftCenter );
	}

	// #QuickbuyQueue: 330px wide rows of #ModIcon, #ModName and #ModCost, running up from the mini. The whole
	// queue is listed because the mount has no hover state to open it, which is the only state the game gates it on.
	private void DrawQuickBuyQueue( HudPainter hud, GameObject pawn, List<string> keys, Rect mini, float px )
	{
		float width = 330 * px, rowHeight = 50 * px;
		int room = Math.Max( 0, (int)((mini.Top - 12 * px) / rowHeight) );
		int shown = Math.Min( keys.Count, room );
		int first = Math.Max( 0, keys.Count - shown );
		float balance = ledger.Balance( pawn );
		float at = mini.Top - 6 * px;
		for ( int i = first; i < keys.Count; i++ )
		{
			at -= rowHeight;
			if ( !listings.TryGetValue( keys[i], out var entry ) ) continue;
			var row = new Rect( mini.Center.x - width * .5f, at, width, rowHeight - 2 * px );
			hud.DrawRect( row, DeadlockHudStyle.OffBlack.WithAlpha( .87f ), new Vector4( 3 * px ) );
			if ( ShopTexture( entry.IconPath ) is { } icon )
				hud.DrawTexture( icon, new Rect( row.Left + 4 * px, row.Top + 4 * px, rowHeight - 10 * px, rowHeight - 10 * px ) );
			// .CanAffordCumulative: an entry the wallet covers with everything queued before it reads shardColor,
			// the rest carry #ff6161.
			int cost = UpgradeCost( entry, ledger.Slots( pawn ) );
			bool covered = balance >= cost;
			if ( covered ) balance -= cost;
			hud.DrawText( new TextRendering.Scope( (i + 1).ToString(), DeadlockHudStyle.OffWhite.WithAlpha( .5f ), 13 * px, "Inter", 700 ),
				new Vector2( row.Left + 12 * px, row.Center.y ), TextFlag.LeftCenter );
			hud.DrawText( new TextRendering.Scope( entry.Title, DeadlockHudStyle.OffWhite, 16 * px, "Inter", 700 ),
				new Vector2( row.Left + 42 * px, row.Center.y - 8 * px ), TextFlag.LeftCenter );
			hud.DrawText( new TextRendering.Scope( $"{cost:N0}", covered ? DeadlockHudStyle.Shard : new Color( 1f, .38f, .38f ), 16 * px, "Inter", 700 ),
				new Vector2( row.Left + 42 * px, row.Center.y + 8 * px ), TextFlag.LeftCenter );
		}
	}
}

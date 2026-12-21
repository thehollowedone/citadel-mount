using System;

namespace Deadlock;

public sealed partial class DeadlockStore
{
	[Property] public string PassiveLabel { get; set; } = "Passive";
	[Property] public string OwnedLabel { get; set; } = "Owned";
	[Property] public string BuyLabel { get; set; } = "Buy";
	[Property] public string SoulsLabel { get; set; } = "Souls";
	// The scoreboard's objective-damage column, from Citadel_Scoreboard_Obj_Damage ("Obj Dmg:").
	[Property] public string ObjDamageLabel { get; set; } = "Obj Dmg:";
	private readonly Dictionary<string, Texture> icons = [];
	public bool Browsing { get; private set; }
	// Input runs before the HUD. Cover the opening frame even if the store draws last.
	internal bool CoversHud => Browsing || menuToggle;
	private Component counter;
	private GameObject customer;
	private IDisposable inputHook;
	private static readonly HashSet<string> CapturedActions = new( StringComparer.OrdinalIgnoreCase )
	{
		"Attack1", "Attack2", "Melee", "View", "Score", "Chat", "Use", "Reload", "SlotNext", "SlotPrev"
	};
	private string[] menuActions;
	private bool menuClick, menuRight, menuToggle, menuBack, menuTab, menuEnter;
	// Deadlock's own key for the shop: cfg/citadel_keys.lst binds OpenHeroSheet — the action
	// citadel_open_hero_sheet opens the shop with — to B in its Templates/DEFAULT block.
	private const string ShopKey = "B";

	// Consume the edge before player updates. Clearing the previous state also prevents
	// release-triggered actions, and ReleaseAction keeps a held click blocked on exit.
	private void CaptureMenuInput()
	{
		menuClick = menuBack = menuTab = menuEnter = false;
		menuToggle = (Browsing || counter.IsValid()) && Input.Keyboard.Pressed( ShopKey );
		if ( !Browsing && !menuToggle ) return;

		// B, Tab and Enter also drive view, scoreboard and chat in stock Sandbox.
		// Save menu intent before releasing bindings, including a held key on close.
		menuBack = Browsing && (Input.EscapePressed || Input.Keyboard.Pressed( "Escape" ));
		menuTab = Browsing && Input.Keyboard.Pressed( "Tab" );
		menuEnter = Browsing && Input.Keyboard.Pressed( "Enter" );
		menuClick = Browsing && Input.Pressed( "Attack1" );
		// Right-click is the game's quickbuy key on a card (Citadel_Hud_Quickbuy_Instructional's mouse2 glyph).
		menuRight = Browsing && Input.Pressed( "Attack2" );
		if ( customer.IsValid() && customer.GetComponent<DeadlockHero>() is { Active: true, IsProxy: false } hero )
			hero.CaptureShopInput();
		if ( menuBack ) Input.EscapePressed = false;
		Input.MouseWheel = default;
		foreach ( var action in menuActions )
		{
			if ( Input.Down( action ) ) Input.ReleaseAction( action );
			Input.Clear( action );
			Input.SetLastAction( action, false );
		}
	}

	private void CloseMenu()
	{
		menuClick = menuRight = menuBack = menuTab = menuEnter = menuToggle = false;
		if ( Browsing )
		{
			Mouse.Visibility = priorCursor;
			if ( counter is DeadlockMapTrigger shop && shop.IsValid() && shop.ShopAudio.IsValid() )
				shop.ShopAudio.SetMenu( false );
		}
		Browsing = false;
		customer = null;
		counter = null;
		selected = 0;
	}

	private void Draw( DeadlockMapTrigger shop, GameObject pawn, bool mounted, DeadlockDealer dealer = null )
	{
		var source = (Component)dealer ?? shop;
		if ( counter != source || customer != pawn )
		{
			CloseMenu();
			counter = source;
			customer = pawn;
		}
		if ( Browsing && (menuToggle || menuBack) )
		{
			CloseMenu();
			return;
		}
		if ( !Browsing && menuToggle )
		{
			priorCursor = Mouse.Visibility;
			Browsing = true;
			if ( shop.IsValid() && shop.ShopAudio.IsValid() ) shop.ShopAudio.SetMenu( true );
			if ( !dealer.IsValid() ) Mouse.Visibility = MouseVisibility.Visible;
		}
		if ( !Browsing )
		{
			// One prompt for the counter, carrying the shop's key over the name the game's own in-world
			// panel gives it, with the keeper's line beside it while he has something to say.
			var keeper = !dealer.IsValid() && shop.IsValid() && shop.ShopAudio.IsValid() && shop.ShopAudio.CanGreet;
			DeadlockInteractPrompt.Draw( this, keeper
				? [new DeadlockInteractPrompt.Row( ShopKey, dealer.IsValid() ? "Dealer offer" : "Curiosity shop" ),
					new DeadlockInteractPrompt.Row( DeadlockHud.Key( pawn.GetComponent<PlayerController>() ), "Talk to shopkeeper" )]
				: [new DeadlockInteractPrompt.Row( ShopKey, dealer.IsValid() ? "Dealer offer" : "Curiosity shop" )] );
			return;
		}

		if ( !dealer.IsValid() && ShopItems.Count > 0 )
		{
			DrawCatalog( pawn, mounted, new Vector2( Screen.Width, Screen.Height ), shop );
			return;
		}
		int count = dealer.IsValid() ? 1 : Catalog.Count;
		if ( Input.Keyboard.Pressed( "Left" ) || Input.Keyboard.Pressed( "Up" ) ) selected += count - 1;
		if ( Input.Keyboard.Pressed( "Right" ) || Input.Keyboard.Pressed( "Down" ) ) selected++;
		selected %= count;
		var item = dealer.IsValid() ? DealerOffer : Catalog[selected];
		if ( menuEnter )
		{
			if ( dealer.IsValid() ) TryClaim( dealer, pawn );
			else if ( ledger.Slots( pawn ).Contains( item.Key ) ) TrySell( shop, pawn, item.Key );
			else if ( mounted || !item.MountedOnly ) TryBuy( shop, pawn, item.Key );
		}
		DrawMenu( pawn, mounted, dealer.IsValid(), item, new Vector2( Screen.Width, Screen.Height ) );
	}

	// The game's class colours: spirit bright for the dealer's offer, courage for weapon mods,
	// fortitude for everything else (citadel_base_styles @defines).
	private Color Accent( Item item ) => item.Key switch
	{
		DealerKey => Pal( "spiritBrightColor", new Color( .91f, .56f, .98f ) ),
		_ when item.WeaponMod => Pal( "courageBrightColor", new Color( 1f, .66f, .28f ) ),
		_ => Pal( "fortitudeBrightColor", new Color( .56f, .92f, .52f ) )
	};

	private Texture ShopIcon( Item item )
	{
		// The mount owns the texture. Only resolve it for visible items on the client.
		if ( item.IconPath is not { Length: > 0 } path || !path.StartsWith( DeadlockMounts.PathPrefix + "panorama/images/items/", StringComparison.Ordinal ) )
			return null;
		if ( !icons.TryGetValue( path, out var texture ) )
			icons[path] = texture = Texture.Load( path, false );
		return texture is { IsValid: true, IsError: false } ? texture : null;
	}

	private void DrawMenu( GameObject pawn, bool mounted, bool dealer, Item item, Vector2 viewport )
	{
		var slots = ledger.Slots( pawn );
		int balance = ledger.Balance( pawn );
		var camera = Scene.Camera;
		float scale = Math.Min( viewport.x / 1000f, viewport.y / 690f );
		if ( scale <= 0 ) return;
		var corner = viewport * .5f - new Vector2( 430, 255 ) * scale;
		// The same authored palette the catalog draws (citadel_base_styles @defines).
		var ink = Pal( "offBlack", new Color( .06f, .085f, .09f, .99f ) );
		var paper = Pal( "offWhite", new Color( .98f, .93f, .81f ) );
		var dim = Pal( "silvered", new Color( .68f, .72f, .67f ) );
		var mint = Pal( "shardColor", new Color( .44f, .99f, .79f ) );
		var slate = Pal( "colorCommonDarkestGray", new Color( .12f, .16f, .16f ) );
		Vector2 P( float x, float y ) => corner + new Vector2( x, y ) * scale;
		void Box( float x, float y, float w, float h, Color c ) =>
			camera.Hud.DrawRect( new Rect( P( x, y ), new Vector2( w, h ) * scale ), c, new Vector4( 4 * scale ) );
		void Text( string value, float x, float y, float size, Color c, int weight = 600 ) =>
			camera.Hud.DrawText( new TextRendering.Scope( value, c, size * scale, "Inter", weight ), P( x, y ), TextFlag.LeftCenter );

		void Icon( Item entry, float x, float y, float unit )
		{
			if ( ShopIcon( entry ) is { } texture )
			{
				var size = new Vector2( texture.Width, texture.Height ) * (40 * scale * unit / Math.Max( texture.Width, texture.Height ));
				camera.Hud.DrawTexture( texture, new Rect( P( x, y ) - size * .5f, size ) );
				return;
			}
			// The dealer penalty is a local offer without its own mod icon.
			if ( entry.Key != DealerKey ) return;
			var color = Accent( entry );
			void Stroke( int a, int b, int c, int d ) =>
				camera.Hud.DrawLine( P( x + a * unit, y + b * unit ), P( x + c * unit, y + d * unit ), 4 * scale * unit, color, default );
			Stroke( -12,0,12,0 ); Stroke( 0,-12,0,12 ); Stroke( -10,10,10,-10 );
		}

		Box( 0,0,860,510,ink );
		Text( dealer ? "The Dealer" : "Curiosity Shop", 28,39,28,paper,800 );
		Text( $"{balance:N0} {SoulsLabel}", 630,39,22,mint,800 );
		Box( 26,72,808,2,slate );
		Text( dealer ? "ROUND OFFER" : $"TIER  I     /     {PassiveLabel.ToUpperInvariant()}", 28,99,14,dim );
		for ( int i = 0; i < (dealer ? 1 : Catalog.Count); i++ )
		{
			var entry = dealer ? DealerOffer : Catalog[i];
			float y = 119 + i * 55;
			bool focus = i == selected;
			Box( 26,y,369,49,focus ? Accent( entry ) : slate );
			Box( 29,y+3,43,43,ink );
			Icon( entry,51,y+24,1 );
			Text( entry.Title,86,y+24,17,focus ? ink : paper,750 );
			Text( slots.Contains( entry.Key ) ? OwnedLabel : entry.MountedOnly && !mounted ? "Hero" :
				dealer ? "Free" : $"{entry.Price:N0}", 322,y+24,14,focus ? ink : dim );
		}
		var accent = Accent( item );
		Box( 415,90,419,243,slate );
		Icon( item,462,142,1.55f );
		Text( item.Title,506,131,23,paper,800 );
		Text( dealer ? "Once per round" : $"{item.Category}    /    {item.Price:N0} {SoulsLabel}",506,159,16,mint );
		Text( item.Detail,437,203,16,accent );
		if ( item.Description( mounted ) is { Length: > 0 } description ) Text( description,437,233,15,paper );
		string action = slots.Contains( item.Key ) ? dealer ? "Equipped" : IsHideout ? "Sell" : $"Sell for {Refund( pawn, item.Key ):N0}" : Owned( slots, item.Key ) ? "Health slot in use" :
			item.MountedOnly && !mounted ? "Requires a mounted hero" :
			!ledger.FitsIn( pawn, item.Key ) ? "Inventory full" : balance < item.Price ? $"Need {item.Price - balance:N0} more souls" :
			dealer ? "[Enter]  Claim" : $"[Enter]  {BuyLabel}";
		Box( 436,268,376,44,ink );
		Text( action,452,290,17,action.StartsWith( "[" ) ? mint : dim );
		Text( $"INVENTORY     {slots.Count} / {Capacity}",28,363,14,dim );
		for ( int i = 0; i < Capacity; i++ )
		{
			float x = 26 + i * 68;
			Box( x,384,59,51,slate );
			if ( i < slots.Count && Resolve( slots[i] ) is { } entry ) Icon( entry,x+29,410,1.12f );
			else Text( (i+1).ToString(),x+21,410,13,dim );
		}
		Text( dealer ? "Choose either health upgrade this round." : "Arrow keys to browse",28,473,16,paper );
		Text( "[B]  Close",729,473,16,paper );
	}
}

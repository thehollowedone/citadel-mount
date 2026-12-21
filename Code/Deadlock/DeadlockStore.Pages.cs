using System;
using System.Text.RegularExpressions;

namespace Deadlock;

public sealed partial class DeadlockStore
{
	[Property] public Dictionary<string,string> ShopArt { get; set; } = [];
	// Authored shop values, parsed out of the game's compiled stylesheets by the mount
	// (MapLoader.ShopStyle). Palette keys keep their CSS names; metrics are authored px.
	[Property] public Dictionary<string,Color> ShopPalette { get; set; } = [];
	[Property] public Dictionary<string,float> ShopMetrics { get; set; } = [];
	private MouseVisibility priorCursor;
	private static readonly string[] Sections = ["Weapon", "Vitality", "Spirit"];
	private int Columns( int tier ) => section == 0 && tier >= 3 ? (tier == 3 ? 7 : 4) : (tier % 2 == 0 ? 6 : 5);
	private static Rect TabBounds( int index, int current ) =>
		new Rect(432, 47 + index*70 + (index>current ? 104 : 0), 66, index==current ? 167 : 63);
	private static readonly Color[] Colors = [new(1,.69f,.21f), new(.72f,.9f,.27f), new(.87f,.57f,.94f)];
	// The catalog page lays the game's 1920x1080 shop out at 1600x900; authored px scale by this.
	private const float Design = 1600f/1920f;
	private int section = 1;
	private Vector2 lastPointer;
	private readonly List<(Listing Item,Rect Card)> cards = [];
	private int cachedSection = -1;

	private Color Pal( string key, Color fallback ) => ShopPalette.GetValueOrDefault( key, fallback );
	private float Size( string key, float fallback ) => ShopMetrics.GetValueOrDefault( key, fallback ) * Design;

	private static readonly Regex StatRow = new( @"^\s*([+\-~]?[\d.,]+\s?[a-zA-Z%°/]{0,5})\s+(.+)$", RegexOptions.CultureInvariant );

	// Authored stat rows split into the numeric value and the attribute label. Icons cover the
	// stats the game ships vtex art for; the rest collapse like the game's StatImage does.
	private static readonly (string Match, string Icon)[] StatIcons =
	[
		("Weapon Damage","weapon_power"), ("Bullet Damage","weapon_power"), ("Spirit Power","tech_power"),
		("Fire Rate","fire_rate_icon"), ("Clip","ammo_icon"), ("Ammo","ammo_icon"), ("Move Speed","speed_icon"),
		("Sprint","speed_icon"), ("Melee","melee_icon"), ("Bullet Resist","property_bullet_armor"),
		("Spirit Resist","property_tech_armor"), ("Cooldown","property_cooldown_large")
	];

	private Texture ShopTexture( string path )
	{
		if ( string.IsNullOrEmpty( path ) || !path.StartsWith( DeadlockMounts.PathPrefix + "panorama/images/", StringComparison.Ordinal ) ) return null;
		if ( !icons.TryGetValue( path, out var texture ) ) icons[path] = texture = Texture.Load( path, false );
		return texture is { IsValid: true, IsError: false } ? texture : null;
	}

	private void LayoutCards()
	{
		if ( section == cachedSection ) return;
		cards.Clear();
		selected = 0;
		cachedSection = section;
		for ( var tier = 1; tier <= 4; tier++ )
		{
			bool right = tier % 2 == 0;
			bool weaponBottom = section == 0 && tier >= 3;
			int columns = Columns(tier);
			float x = right ? (weaponBottom ? 1063 : 937) : 527;
			float y = tier == 1 ? 179 : tier == 2 ? 76 : 468;
			float width = (weaponBottom ? (right ? 296f : 506f) : (right ? 424f : 365f)) / columns;
			int count = ShopItems.Count( item => item.Tier == tier && item.Category == Sections[section] );
			int rows = Math.Max( tier == 1 ? 2 : 3, (count+columns-1)/columns );
			float height = Math.Min( 104, (tier == 1 ? 209f : 315f) / rows );
			int i = 0;
			foreach ( var item in ShopItems )
			{
				if ( item.Tier != tier || item.Category != Sections[section] ) continue;
				cards.Add( (item,new Rect( x + (i%columns)*width, y + (i/columns)*height, width-3, height-3 )) );
				i++;
			}
		}
	}

	// Tiers have different column counts and row heights. Follow the visible grid
	// across tier boundaries and keep focus in place at the edge of the page.
	private int Neighbor( int index, int dx, int dy )
	{
		var origin = cards[index].Card.Center;
		int best = index;
		float score = float.MaxValue;
		for ( int i = 0; i < cards.Count; i++ )
		{
			var delta = cards[i].Card.Center - origin;
			float forward = delta.x * dx + delta.y * dy;
			float sideways = Math.Abs( delta.x * dy - delta.y * dx );
			if ( forward <= 0 || sideways > forward ) continue;
			float distance = forward + 2 * sideways;
			if ( distance >= score ) continue;
			best = i;
			score = distance;
		}
		return best;
	}

	private void DrawCatalog( GameObject pawn, bool mounted, Vector2 viewport, DeadlockMapTrigger shop )
	{
		float scale = Math.Min( viewport.x/1600f, viewport.y/900f );
		if ( scale <= 0 ) return;
		var offset = (viewport - new Vector2(1600,900)*scale)*.5f;
		var camera = Scene.Camera;
		var ink = Pal("offBlack", new Color(.063f,.075f,.051f));
		var paper = Pal("offWhite", new Color(1,.937f,.843f));
		var mint = Pal("shardColor", new Color(.6f,1,.84f));
		var silvered = Pal("silvered", new Color(.776f,.776f,.776f));
		var accent = Pal(section==0?"courageBrightColor":section==1?"fortitudeBrightColor":"spiritBrightColor", Colors[section]);
		Vector2 P(float x,float y) => offset + new Vector2(x,y)*scale;
		Rect R(float x,float y,float w,float h) => new Rect(P(x,y),new Vector2(w,h)*scale);
		void Box(float x,float y,float w,float h,Color c,float radius=3f) => camera.Hud.DrawRect(R(x,y,w,h),c,new Vector4(radius*scale));
		void Text(string value,float x,float y,float size,Color color,bool center=false,int weight=700) =>
			camera.Hud.DrawText(new TextRendering.Scope(value,color,size*scale,"Inter",weight),P(x,y),center?TextFlag.Center:TextFlag.LeftCenter);
		void Art(string key,float x,float y,float w,float h)
		{
			if ( ShopArt.TryGetValue(key,out var path) && ShopTexture(path) is {} texture )
				camera.Hud.DrawTexture(texture,R(x,y,w,h));
		}
		void Icon(string path,float x,float y,float size)
		{
			if ( ShopTexture(path) is {} texture ) camera.Hud.DrawTexture(texture,R(x,y,size,size));
		}
		var pointer = (Mouse.Position-offset)/scale;
		bool click = shop.IsValid() && menuClick;
		// Right-click adds or takes back a quickbuy entry, so it needs the hover even when the pointer has not moved.
		bool rightClick = shop.IsValid() && menuRight;
		menuClick = menuRight = false;
		bool moved = shop.IsValid() && (pointer!=lastPointer || click || rightClick);
		lastPointer = pointer;
		int oldSection = section, oldSelection = selected;
		if ( shop.IsValid() )
		{
			if ( menuTab && !click ) section=(section+1)%3;
			for ( int i=0;i<3;i++ )
				if ( click && TabBounds(i,section).IsInside(pointer) ) section=i;
		}
		LayoutCards();
		if ( cards.Count == 0 ) return;
		if ( selected >= cards.Count ) selected=0;
		int hover=-1;
		if ( moved )
			for(int i=0;i<cards.Count;i++)
				if(cards[i].Card.IsInside(pointer)) { selected=hover=i; break; }
		if ( rightClick && hover >= 0 ) ToggleQueued( pawn, cards[hover].Item.Key );
		if ( shop.IsValid() && !click )
		{
			if ( Input.Keyboard.Pressed( "Up" ) ) selected = Neighbor( selected, 0, -1 );
			else if ( Input.Keyboard.Pressed( "Down" ) ) selected = Neighbor( selected, 0, 1 );
			else if ( Input.Keyboard.Pressed( "Left" ) ) selected = Neighbor( selected, -1, 0 );
			else if ( Input.Keyboard.Pressed( "Right" ) ) selected = Neighbor( selected, 1, 0 );
		}
		var focus=cards[selected].Item;
		if ( shop.IsValid() && shop.ShopAudio.IsValid() )
		{
			if ( oldSection != section )
				shop.ShopAudio.PlayCue( "Mod." + (section == 2 ? "Magic" : Sections[section]) + ".Click" );
			else if ( oldSelection != selected && !click )
				shop.ShopAudio.PlayCue( "Mod.Hover." + Sections[section] );
		}
		var offer=Resolve(focus.Key);
		bool practice=IsHideout;
		Rect Slot(int i) => new Rect(42+i%6*59,615+i/6*58,53,53);
		var slots=ledger.Slots(pawn);
		int hoveredSlot=-1;
		if(shop.IsValid())
			for(int i=0;i<slots.Count;i++)
				if(slots[i]!=DealerKey && Slot(i).IsInside(pointer)){hoveredSlot=i; break;}
		if(click && hoveredSlot>=0)
		{
			TrySell(shop,pawn,slots[hoveredSlot]);
			hoveredSlot=-1;
		}
		else if(shop.IsValid() && (click ? hover>=0 : menuEnter && !menuTab))
		{
			if(slots.Contains(focus.Key))
			{
				if(!click) TrySell(shop,pawn,focus.Key);
			}
			else TryBuy(shop,pawn,focus.Key);
		}
		slots=ledger.Slots(pawn);
		var balance=ledger.Balance(pawn);
		var theme=Sections[section].ToLowerInvariant();
		camera.Hud.DrawRect(new Rect(Vector2.Zero,viewport),new Color(.018f,.023f,.03f,.7f),Vector4.Zero);
		for(int i=0;i<3;i++)
		{
			var tab=TabBounds(i,section);
			// #WeaponNav/#ArmorNav/#TechNav .ShopNavigationTabBackground — the authored tab colours.
			Box(tab.Left,tab.Top,76,tab.Height,Pal("tab."+Sections[i].ToLowerInvariant(),Colors[i]),i==section?0f:2f);
			Art("catalog_shop_tab_icon_"+Sections[i].ToLowerInvariant(),438,tab.Top+(tab.Height-56)/2,56,56);
		}
		Art("catalog_shop_bg_"+theme,492,18,900,800);
		bool inspecting = shop.IsValid() && cards[selected].Card.IsInside(pointer);
		int tier=0;
		for(int i=0;i<cards.Count;i++)
		{
			var (item,card)=cards[i];
			if(tier!=item.Tier)
			{
				tier=item.Tier;
				// Each mounted page already contains its tier text and empty price plates.
				var plate = tier switch
				{
					1 => new Vector2(554,158),
					2 => new Vector2(956,51),
					3 => new Vector2(566,442),
					_ => new Vector2(section==0 ? 1110 : 965,436)
				};
				// .priceTag Label — #7eb192 at 24/30/32/34px; .cantAfford.priceTag turns it red.
				var plateColor = practice || slots.Contains(item.Key) || balance >= UpgradeCost(item,slots)
					? Pal("price.tag",new Color(.494f,.694f,.573f)) : Pal("price.cantAfford",new Color(1f,.396f,.396f));
				Text($"$ {item.Price:N0}",plate.x,plate.y,Size($"price.t{tier}",tier==1?24f:tier==2?30f:tier==3?32f:34f),plateColor,true,700);
			}
			float x=card.Left,y=card.Top,w=card.Width,h=card.Height;
			// #Outline — a 2px white border marks the active item.
			if(i==selected) Box(x-2,y-2,w+4,h+4,Color.White,0f);
			Box(x,y,w,h,tier==4?ink:paper);
			Art($"card_backer_{theme}_t{tier}",x,y,w,h);
			// CitadelShopMod: unaffordable items wash #e70023ba at opacity 0.5, owned ones sit at 0.7.
			if(!practice && !slots.Contains(item.Key) && balance < UpgradeCost(item,slots))
			{
				Box(x,y,w,h,Pal("card.wash",new Color(.906f,0f,.137f,.729f)),2f);
				Box(x,y,w,h,new Color(0f,0f,0f,.5f),2f);
			}
			else if(slots.Contains(item.Key)) Box(x,y,w,h,new Color(0f,0f,0f,.3f),2f);
			float size=Math.Min(w-5,h-32);
			Icon(item.IconPath,x+(w-size)*.5f,y+1,size);
			if(item.Active)
			{
				Box(x,y+h-43,w,12,ink,0f);
				// The item's own activation label — Citadel_Mod_Tooltip_Active in citadel_main — not a stand-in.
				Text((item.Activation ?? "").ToUpperInvariant(),x+w/2,y+h-37,9,paper,true,700);
				// The key cap owned actives carry: the game draws the item's own slot key on its card.
				if(ItemActiveKey(pawn,slots,item.Key) is {} fire)
					Text(fire,x+w-13,y+h-37,9,Pal("active.key",accent),true,800);
			}
			string title=item.Title;
			int split=title.Length>10 ? title.LastIndexOf(' ',Math.Min(title.Length-1,14)) : -1;
			var label=tier==4?paper:ink;
			void Line(string line,float at) => Text(line,x+w/2,at,Math.Min(Size("card.name",15f),w*1.55f/Math.Max(1,line.Length)),label,true,800);
			if(split<1 && title.Contains(' ')) split=title.IndexOf(' ');
			if(split<1) Line(title,y+h-16);
			else { Line(title[..split],y+h-22); Line(title[(split+1)..],y+h-10); }
			if(slots.Contains(item.Key)) Art("purchased",x,y,21,21);
			// Citadel_Hud_Quickbuy_Index: a queued card carries its place in the queue.
			int queued = QueueIndex( pawn, item.Key );
			if ( queued > 0 )
			{
				Box(x+w-17,y,17,17,ink,0f);
				Text(queued.ToString(),x+w-8.5f,y+8.5f,10,paper,true,800);
			}
			if (inspecting && i != selected && !focus.Components.Contains(item.Key) && !focus.Upgrades.Contains(item.Key))
				Box(x,y,w,h,new Color(.08f,.06f,.06f,.46f),2f);
		}
		var cost = practice || slots.Contains(focus.Key) ? focus.Price : UpgradeCost(focus,slots);
		// Detail panel — the game's item tooltip (citadel_tooltip_mod_details) at the page's scale.
		float header = Size("header",96f);
		Box(38,18,370,header,ink,0f);
		Art($"catalog_tooltip_header_{theme}",38,18,370,header);
		bool affordable = practice || slots.Contains(focus.Key) || balance >= cost;
		var nameSize = Math.Min(Size("name",36f), 432f/Math.Max(1,focus.Title.Length));
		Text(focus.Title,59,58,nameSize,paper,false,800);
		Text(focus.Tier.ToString(),392,32,12,accent,true,800);
		if(slots.Contains(focus.Key))
			Text(OwnedLabel,59,88,Size("owned",20f),Pal("owned.label",new Color(mint.r,mint.g,mint.b,.565f)),false,800);
		else
		{
			Art("price_currency",42,80,10,17);
			Text($"{cost:N0}",59,88,Size("cost",20f),affordable?mint:Pal("cost.cantAfford",new Color(1f,.631f,.631f)),false,800);
		}
		// #StatsAppliedContainer — padding 10px 15px on #00000066, one row per applied stat.
		var rows = focus.Stats.Take(7).ToArray();
		float rowHeight = 20f;
		float statsTop = 18f + header + 8f;
		float statsHeight = Math.Max(67f, 16f + rows.Length*rowHeight);
		Box(38,statsTop,370,statsHeight,Pal("stats.bg",new Color(0f,0f,0f,.4f)),2f);
		for(int i=0;i<rows.Length;i++)
		{
			var row=StatRow.Match(rows[i]);
			string value = row.Success ? row.Groups[1].Value : "";
			string label = row.Success ? row.Groups[2].Value : rows[i];
			float at = statsTop + 8f + i*rowHeight + 10f;
			string iconKey = null;
			foreach ( var (match,key) in StatIcons )
				if ( label.Contains(match, StringComparison.OrdinalIgnoreCase) ) { iconKey = key; break; }
			if ( iconKey != null ) Art(iconKey,50,at-7.5f,15,15);
			var negative = value.StartsWith('-');
			Text(value,71,at,Size("stat.value",19f),negative?Pal("stat.negative",new Color(1f,.416f,.416f)):accent,false,800);
			Text(label,160,at,Math.Min(Size("stat.label",18f),233f/Math.Max(1,label.Length)),paper,false,700);
		}
		// The tooltip's #ModView: the item's card art, at its 125% tooltip scale, beside the stats.
		float cardY = statsTop + 8f;
		Box(304,cardY-4,87,127,new Color(0f,0f,0f,.56f),6f);
		Box(308,cardY,79,119,ink,3f);
		Art($"card_backer_{theme}_t{focus.Tier}",308,cardY,79,119);
		Icon(focus.IconPath,318.5f,cardY+8,58f);
		Text(focus.Tier.ToString(),379,cardY+12,12,accent,true,800);
		// .ModInfoLabel — #CDCDCD at 135% line height, below the stats and the card art.
		float cardBottom = cardY + 119f;
		float top = Math.Max(statsTop + statsHeight + 10f, cardBottom);
		// Label.ActivePassiveLabel: the game names the item's activation over its text, the passive italic and
		// faded (#AbilityType_Passive .ActivePassiveLabel 0.5). It is the split the description reads under.
		if(!string.IsNullOrWhiteSpace(focus.Activation))
		{
			Text(focus.Activation.ToUpperInvariant(),59,top,Size("stat.desc",18f),paper,false,700);
			top+=Size("stat.desc",18f)*1.35f;
		}
		if(!string.IsNullOrWhiteSpace(focus.Description))
		{
			var remaining=focus.Description;
			while(remaining.Length>0 && top<=374)
			{
				int end=remaining.Length<=30 ? remaining.Length : remaining.LastIndexOf(' ',30);
				if(end<=0) end=30;
				Text(remaining[..end],59,top,Size("stat.desc",18f),Pal("stat.desc",new Color(.804f,.804f,.804f)),false,500);
				remaining=remaining[end..].TrimStart();
				top+=Size("stat.desc",18f)*1.35f;
			}
		}
		// #BottomHeader — the key line under the tooltip: the game's own hint for the command the shop's
		// purchase answers to (citadel_hotkeys_tooltip_purchase_quickbuy, citadel_main).
		if(DeadlockLocalization.Hint("purchase_quickbuy") is {Length:>0} purchaseHint && top <= 366f)
		{
			var left=purchaseHint;
			while(left.Length>0 && top<=392f)
			{
				int end=left.Length<=44 ? left.Length : left.LastIndexOf(' ',44);
				if(end<=0) end=44;
				Text(left[..end],59,top,Size("hint",14f),Pal("hint",new Color(.776f,.776f,.776f,.6f)),false,500);
				left=left[end..].TrimStart();
				top+=Size("hint",14f)*1.35f;
			}
		}
		void Links(string label,string[] keys,float at)
		{
			if(keys.Length==0)return;
			Text(label,59,at,Size("component.name",14f),accent,false,800);
			float x=185;
			float disc=Size("component.icon",22f);
			foreach(var key in keys.Take(5))
				if(listings.TryGetValue(key,out var linked))
				{
					// .componentModIconContainer — offWhite&70 discs holding the component's icon.
					camera.Hud.DrawRect(R(x-disc/2,at-disc/2,disc,disc),new Color(paper.r,paper.g,paper.b,.44f),new Vector4(disc/2*scale));
					Icon(linked.IconPath,x-disc*.34f,at-disc*.34f,disc*.68f);
					x+=disc+6;
				}
		}
		Links("Upgrades from",focus.Components,409);
		Links("Upgrades to",focus.Upgrades,448);
		string status=practice ? slots.Contains(focus.Key) ? "[Enter]  Sell" :
			!ledger.FitsIn(pawn,focus.Key,focus.Components) ? "Inventory full" :
			offer==null ? "[Enter]  Equip for item value" : offer.MountedOnly&&!mounted ? "[Enter]  Equip • Hero required" :
			offer.Stats!=null ? "[Enter]  Equip • Stat bonuses" : "[Enter]  Equip free" :
			slots.Contains(focus.Key)?$"[Enter]  Sell for {Refund(pawn,focus.Key):N0} {SoulsLabel}":offer==null?"Browse only":Owned(slots,focus.Key)?"Health slot in use":
			offer.MountedOnly&&!mounted?"Requires a mounted hero":cost==focus.Price && !ledger.FitsIn(pawn,focus.Key)?"Inventory full":
			balance<cost?$"Need {cost-balance:N0} more {SoulsLabel}":offer.Stats!=null ? $"[Enter]  {BuyLabel} • Stat bonuses" : $"[Enter]  {BuyLabel}";
		// #EnterPurchasePrompt — the authored green-edged pill, its vertical gradient banded.
		bool actionable = status.StartsWith('[');
		var promptTop = Pal("prompt.bgA",new Color(.114f,.165f,.133f,.941f));
		var promptBottom = Pal("prompt.bgB",new Color(.055f,.086f,.067f,.941f));
		float corner = 5*scale;
		for(int band=0;band<4;band++)
		{
			float t=band/3f;
			var bandColor=new Color(promptTop.r+(promptBottom.r-promptTop.r)*t,promptTop.g+(promptBottom.g-promptTop.g)*t,
				promptTop.b+(promptBottom.b-promptTop.b)*t,promptTop.a+(promptBottom.a-promptTop.a)*t);
			var radius = band==0 ? new Vector4(0f,corner,0f,corner) : band==3 ? new Vector4(corner,0f,corner,0f) : Vector4.Zero;
			camera.Hud.DrawRect(R(52,485+band*10.5f,340,10.6f),bandColor,radius);
		}
		camera.Hud.DrawRect(R(52,485,340,42),new Color(0f,0f,0f,0f),new Vector4(corner),new Vector4(1.7f*scale),
			actionable?Pal("prompt.border",new Color(.498f,.878f,.627f)):new Color(paper.r,paper.g,paper.b,.12f));
		Text(status.ToUpperInvariant(),68,506,Math.Min(Size("prompt",26f),520f/Math.Max(1,status.Length)),actionable?paper:silvered,false,800);
		// #SoulAmount — shardColor beside the currency glyph; practice shows the loadout's item value.
		Art("price_currency",42,571,10,17);
		Text(practice?$"{ItemValue(pawn):N0}  ITEM VALUE":$"{balance:N0} {SoulsLabel}".ToUpperInvariant(),58,580,25,mint,false,800);
		if(!practice && cost < focus.Price)
		{
			// #ActiveTag — the chip stamping the bar when component credit discounts the focus item.
			Box(212,569,66,22,Pal("chip.bg",new Color(.094f,.094f,.094f)),2f);
			Text("BUNDLE",245,580,Size("chip",11f),Pal("chip.text",new Color(1f,.937f,.843f,.667f)),true,700);
		}
		Text($"{slots.Count} / {Capacity}",320,580,16,paper,false,700);
		for(int i=0;i<Capacity;i++)
		{
			var slot=Slot(i);
			float x=slot.Left,y=slot.Top;
			// .mod_icon_single_container — translucent rounded squares; hover keeps the class colour.
			Box(x,y,53,53,i==hoveredSlot?accent:Pal("slot.bg",new Color(0f,0f,0f,.19f)),2.5f);
			if(i>=slots.Count)continue;
			if(listings.TryGetValue(slots[i],out var equipped)) Icon(equipped.IconPath,x+2,y+2,49);
			if(i==hoveredSlot)
			{
				Box(x,y+31,53,22,ink,0f);
				string tag=practice?"SELL":$"+{Refund(pawn,slots[i]):N0}";
				Text(tag,x+26,y+42,12.5f,Pal("sell.label",Color.White),true,800);
			}
		}
		Text("Click an equipped item to sell",42,746,14,paper,false,500);
		// Citadel_Hud_Quickbuy_Instructional, over the mouse2 glyph the stylesheet draws for it.
		Text("Right-click a card to add or remove it from the quickbuy",42,764,14,paper,false,500);
		Text("[Tab]  Category       Arrow keys to browse       [B]  Back",510,859,17,paper,false,500);
	}
}

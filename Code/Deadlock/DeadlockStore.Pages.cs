using System;

namespace Deadlock;

public sealed partial class DeadlockStore
{
	[Property] public Dictionary<string,string> ShopArt { get; set; } = [];
	private MouseVisibility priorCursor;
	private static readonly string[] Sections = ["Weapon", "Vitality", "Spirit"];
	private int Columns( int tier ) => section == 0 && tier >= 3 ? (tier == 3 ? 7 : 4) : (tier % 2 == 0 ? 6 : 5);
	private static Rect TabBounds( int index, int current ) =>
		new Rect(432, 47 + index*70 + (index>current ? 104 : 0), 66, index==current ? 167 : 63);
	private static readonly Color[] Colors = [new(1,.69f,.21f), new(.72f,.9f,.27f), new(.87f,.57f,.94f)];
	private int section = 1;
	private Vector2 lastPointer;
	private readonly List<(Listing Item,Rect Card)> cards = [];
	private int cachedSection = -1;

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
		var ink = new Color(.09f,.075f,.07f);
		var paper = new Color(1,.96f,.84f);
		var mint = new Color(.46f,1,.77f);
		Vector2 P(float x,float y) => offset + new Vector2(x,y)*scale;
		Rect R(float x,float y,float w,float h) => new Rect(P(x,y),new Vector2(w,h)*scale);
		void Box(float x,float y,float w,float h,Color c) => camera.Hud.DrawRect(R(x,y,w,h),c,new Vector4(3*scale));
		void Text(string value,float x,float y,float size,Color color,bool center=false) =>
			camera.Hud.DrawText(new TextRendering.Scope(value,color,size*scale,"Inter",700),P(x,y),center?TextFlag.Center:TextFlag.LeftCenter);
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
		menuClick = false;
		bool moved = shop.IsValid() && (pointer!=lastPointer || click);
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
		var accent=Colors[section];
		camera.Hud.DrawRect(new Rect(Vector2.Zero,viewport),new Color(.018f,.023f,.03f,.7f),Vector4.Zero);
		for(int i=0;i<3;i++)
		{
			var tab=TabBounds(i,section);
			Box(tab.Left,tab.Top,76,tab.Height,i==section?Colors[i]:Colors[i]*.72f);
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
				Text($"$ {item.Price:N0}",plate.x,plate.y,tier==1?17:20,mint,true);
			}
			float x=card.Left,y=card.Top,w=card.Width,h=card.Height;
			if(i==selected) Box(x-3,y-3,w+6,h+6,Color.White);
			Box(x,y,w,h,tier==4?ink:paper);
			Art($"card_backer_{theme}_t{tier}",x,y,w,h);
			float size=Math.Min(w-5,h-32);
			Icon(item.IconPath,x+(w-size)*.5f,y+1,size);
			if(item.Active)
			{
				Box(x,y+h-43,w,12,ink);
				Text("ACTIVE",x+w/2,y+h-37,9,paper,true);
			}
			string title=item.Title;
			int split=title.Length>10 ? title.LastIndexOf(' ',Math.Min(title.Length-1,14)) : -1;
			var label=tier==4?paper:ink;
			void Line(string line,float at) => Text(line,x+w/2,at,Math.Min(11,w*1.55f/Math.Max(1,line.Length)),label,true);
			if(split<1 && title.Contains(' ')) split=title.IndexOf(' ');
			if(split<1) Line(title,y+h-16);
			else { Line(title[..split],y+h-22); Line(title[(split+1)..],y+h-10); }
			if(slots.Contains(item.Key)) Art("purchased",x,y,21,21);
			if (inspecting && i != selected && !focus.Components.Contains(item.Key) && !focus.Upgrades.Contains(item.Key))
				Box(x,y,w,h,new Color(.08f,.06f,.06f,.46f));
		}
		Box(38,18,370,525,new Color(.09f,.07f,.07f,.97f));
		Box(38,18,370,89,accent);
		Text(focus.Title,55,46,Math.Min(23,525f/focus.Title.Length),ink);
		int cost = practice || slots.Contains(focus.Key) ? focus.Price : UpgradeCost(focus,slots);
		Text($"$ {cost:N0}    /    {focus.Activation}",55,80,17,ink);
		float top=133;
		foreach(var stat in focus.Stats.Take(5))
		{
			Text(stat,55,top,Math.Min(16,536f/Math.Max(stat.Length,1)),paper);
			top+=23;
		}
		if(!string.IsNullOrWhiteSpace(focus.Description))
		{
			top+=12;
			var remaining=focus.Description;
			while(remaining.Length>0 && top<=374)
			{
				int end=remaining.Length<=40 ? remaining.Length : remaining.LastIndexOf(' ',40);
				if(end<=0) end=40;
				Text(remaining[..end],55,top,14,paper);
				remaining=remaining[end..].TrimStart();
				top+=20;
			}
		}
		void Links(string label,string[] keys,float at)
		{
			if(keys.Length==0)return;
			Text(label,55,at,13,accent);
			float x=185;
			foreach(var key in keys.Take(6))
				if(listings.TryGetValue(key,out var linked)){ Icon(linked.IconPath,x,at-15,30); x+=34; }
		}
		Links("Upgrades from",focus.Components,409);
		Links("Upgrades to",focus.Upgrades,448);
		string status=practice ? slots.Contains(focus.Key) ? "[Enter]  Sell" :
			slots.Count>=Capacity && !focus.Components.Any(key=>slots.Contains(key)) ? "Inventory full" :
			offer==null ? "[Enter]  Equip for item value" : offer.MountedOnly&&!mounted ? "[Enter]  Equip • Hero required" :
			offer.Stats!=null ? "[Enter]  Equip • Stat bonuses" : "[Enter]  Equip free" :
			slots.Contains(focus.Key)?$"[Enter]  Sell for {Refund(pawn,focus.Key):N0} {SoulsLabel}":offer==null?"Browse only":Owned(slots,focus.Key)?"Health slot in use":
			offer.MountedOnly&&!mounted?"Requires a mounted hero":slots.Count>=Capacity && cost==focus.Price?"Inventory full":
			balance<cost?$"Need {cost-balance:N0} more {SoulsLabel}":offer.Stats!=null ? $"[Enter]  {BuyLabel} • Stat bonuses" : $"[Enter]  {BuyLabel}";
		Box(52,485,340,42,ink);
		Text(status,68,506,17,mint);
		Text(practice?$"{ItemValue(pawn):N0}  Item value":$"{balance:N0} {SoulsLabel}",42,580,22,mint);
		Text($"{slots.Count} / {Capacity}",320,580,16,paper);
		for(int i=0;i<Capacity;i++)
		{
			var slot=Slot(i);
			float x=slot.Left,y=slot.Top;
			Box(x,y,53,53,i==hoveredSlot?accent:new Color(.18f,.16f,.14f,.95f));
			if(i>=slots.Count)continue;
			if(listings.TryGetValue(slots[i],out var equipped)) Icon(equipped.IconPath,x+2,y+2,49);
			if(i==hoveredSlot)
			{
				Box(x,y+31,53,22,ink);
				Text(practice?"Sell":$"+{Refund(pawn,slots[i]):N0}",x+26,y+42,14,paper,true);
			}
		}
		Text("Click an equipped item to sell",42,746,14,paper);
		Text("[Tab]  Category       Arrow keys to browse       [B]  Back",510,859,17,paper);
	}
}

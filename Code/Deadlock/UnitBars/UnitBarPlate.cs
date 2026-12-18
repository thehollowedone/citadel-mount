using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// Paints one overhead unit bar into its plate texture, reproducing Deadlock's panorama unit_status_v2
/// plate at the values the mount parses out of the game's stylesheet: the 79x18 bar and its diagonal
/// backer mask (healthbar_backer_horiz_mask_flipped, decoded from the game's VPK), the health fill, the
/// segment ticks, the lagging damage chip, the bounty pill and the numeric value chip. Coordinates are the
/// plate's CSS pixels; the texture renders them supersampled and the world billboard samples it.
/// </summary>
internal static class UnitBarPlate
{
	internal const float PlateWidth = 132, PlateHeight = 72;
	// unit_status_v2: .UnitHealthbarContainer 79x18, #UnitHealthbarInner 69x12 at (6, 3.5).
	internal const float BarLeft = 30, BarWidth = 79, BarHeight = 18;
	internal const float BarTop = 2, BarBottom = BarTop + BarHeight;
	internal const float BarCenterX = BarLeft + BarWidth * .5f, BarRight = BarLeft + BarWidth;
	internal const float FillLeft = BarLeft + 6, FillWidth = 69, FillTop = BarTop + 3.5f, FillHeight = 12;
	internal const float FillBottom = FillTop + FillHeight;
	// The player pip keeps the game's 2px overhang above and below the bar.
	const float PipLeft = 4, PipTop = 0;
	internal const int TextureScale = 3;
	// The billboard centers its texture, so the anchor tracks the bar: the bar center's offset from the texture's.
	internal const float BarCenterOffsetX = BarCenterX - PlateWidth * .5f;

	// The backer mask's quad as fractions of the element box it is stretched over: the left end is cut to
	// 39.5% height and the top edge slopes down to the right by ~5.2 degrees.
	const float EdgeX = 0.001288f, RightEdgeX = 0.998942f,
		CutTopY = 0.395256f, BottomRightY = 0.972400f, BottomLeftY = 0.977677f;

	internal static readonly Color OffWhite = new( 1f, .937f, .843f );
	internal static readonly Color OffBlack = new( .063f, .075f, .051f );
	internal static readonly Color Ink = new( .065f, .04f, .035f, .96f );
	internal static readonly Color CriticalBorder = new( .722f, .137f, .137f );
	// Fills: friend offWhite, enemy #fd4949, neutral #5befb5, spectated team1/team2.
	internal static readonly Color FillFriend = OffWhite, FillEnemy = new( .992f, .286f, .286f ),
		FillNeutral = new( .357f, .937f, .71f ), FillTeam1 = new( .906f, .714f, .349f ), FillTeam2 = new( .357f, .475f, .902f );
	// Backers: friend rgb(4,37,23), enemy/neutral offBlack #10130D, team1/team2 dark.
	internal static readonly Color BackerFriend = new( .016f, .145f, .09f ), BackerTeam1 = new( .576f, .463f, 0f ),
		BackerTeam2 = new( .255f, .337f, .627f );
	// Segment ticks, offWhite washed: friend/neutral rgb(4,37,23) a.8, enemy rgb(80,2,2) a.6.
	internal static readonly Color TickFriend = new( .016f, .145f, .09f, .8f ), TickEnemy = new( .314f, .008f, .008f, .6f ),
		TickTeam1 = new( .435f, .22f, .024f, .8f ), TickTeam2 = new( .141f, .196f, .396f, .8f );
	// Damage chips: friend #cc340a, enemy #ffe55b, neutral #f24d4d, spectated team1/team2 #ffedb8.
	internal static readonly Color DeltaFriend = new( .8f, .204f, .039f ), DeltaEnemy = new( 1f, .898f, .357f ),
		DeltaNeutral = new( .949f, .302f, .302f ), DeltaTeam = new( 1f, .929f, .722f );
	// Names: enemy #ff6a6a, neutral shardColor #99FFD6, friends at the stylesheet's brightness 0.7.
	internal static readonly Color NameEnemy = new( 1f, .416f, .416f ), NameNeutral = new( .6f, 1f, .839f ),
		NameFriend = new( .7f, .656f, .59f );
	// Numeric value chips: enemy rgb(255,160,160), neutral rgb(160,255,226).
	internal static readonly Color ValueEnemy = new( 1f, .627f, .627f ), ValueNeutral = new( .627f, 1f, .886f );

	/// <summary>Everything one plate draws this frame. A plate repaints only when its art differs.</summary>
	internal struct Art
	{
		public string Name, Value;
		public Texture Icon;
		public int Bounty, Reward;
		public float Fill, Chip, Maximum, TickStep, ValueAlpha, Wiggle, Pulse, Font, BountyFont, PillScale, Scale;
		public float TickMajor, TickMinor, TickMinorHeight;
		public Color Backer, FillColor, TickColor, DeltaColor, NameColor, ValueColor, BorderColor;
		public bool Named, Pip, Boss, Critical, Animating;

		public readonly bool Equals( Art other ) =>
			Name == other.Name && Value == other.Value && ReferenceEquals( Icon, other.Icon ) && Bounty == other.Bounty &&
			Reward == other.Reward && Fill == other.Fill && Chip == other.Chip && Maximum == other.Maximum &&
			TickStep == other.TickStep && ValueAlpha == other.ValueAlpha && Wiggle == other.Wiggle &&
			Pulse == other.Pulse && Font == other.Font && BountyFont == other.BountyFont &&
			PillScale == other.PillScale && TickMajor == other.TickMajor && TickMinor == other.TickMinor &&
			TickMinorHeight == other.TickMinorHeight && Backer == other.Backer && FillColor == other.FillColor &&
			TickColor == other.TickColor && DeltaColor == other.DeltaColor && NameColor == other.NameColor &&
			ValueColor == other.ValueColor && BorderColor == other.BorderColor && Named == other.Named &&
			Pip == other.Pip && Boss == other.Boss && Critical == other.Critical;
	}

	/// <summary>Where the unit's head anchor sits on the plate, in CSS pixels from the top: the block's bottom edge.</summary>
	internal static float AnchorY( in Art art )
	{
		if ( art.Reward > 0 ) return 54;
		if ( art.Named ) return art.Bounty > 0 ? 66 : 42;
		return art.Bounty > 0 ? 44 : BarBottom;
	}

	/// <summary>The anchor line's offset from the texture's center; the billboard's origin is its texture center.</summary>
	internal static float AnchorOffsetY( in Art art ) => AnchorY( in art ) - PlateHeight * .5f;

	internal static void Paint( Texture texture, in Art art )
	{
		using var painter = Painter.Begin( texture );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( TextureScale );
			RotateAbout( painter, new Vector2( PlateWidth * .5f, PlateHeight * .5f ), art.Wiggle );
			if ( art.Reward > 0 )
			{
				PaintReward( painter, in art );
				return;
			}
			PaintBar( painter, in art );
			PaintValue( painter, in art );
			PaintPill( painter, in art );
			PaintName( painter, in art );
		}
	}

	static void PaintBar( Painter painter, in Art art )
	{
		// Every bar layer is masked by the same diagonal quad, like the stylesheet's shared opacity mask.
		float amount = FillWidth * Math.Clamp( art.Fill, 0, 1 );
		FillClipped( painter, new Rect( BarLeft, BarTop, BarWidth, BarHeight ), art.Backer );
		if ( art.Chip > art.Fill && amount < FillWidth )
		{
			// The lagging chip shows the health the last hit removed, draining from its old edge.
			float chip = FillWidth * Math.Clamp( art.Chip, art.Fill, 1 );
			FillClipped( painter, new Rect( FillLeft + amount, FillTop, chip - amount, FillHeight ), art.DeltaColor );
		}
		if ( amount > 0 )
		{
			var fill = art.Pulse > 0 ? Color.Lerp( art.FillColor, Color.White, art.Pulse * .5f ) : art.FillColor;
			FillClipped( painter, new Rect( FillLeft, FillTop, amount, FillHeight ), fill );
		}
		if ( art.TickStep > 0 && amount > 0 && art.Maximum > 0 )
		{
			// Major ticks span the bar like the 18px lines layer does; minors rise 8px from its bottom.
			for ( int i = 1; i <= 24; i++ )
			{
				float offset = FillWidth * (i * art.TickStep / art.Maximum);
				if ( offset >= amount ) break;
				bool major = i % 5 == 0;
				float height = major ? BarHeight - 2 : art.TickMinorHeight;
				float width = Math.Min( amount - offset, major ? art.TickMajor : art.TickMinor );
				FillClipped( painter, new Rect( FillLeft + offset, BarBottom - height, width, height ), art.TickColor );
			}
		}
		// The border element's thin cap along the top edge, washed offBlack or the critical flash red.
		var tl = new Vector2( BarLeft + EdgeX * BarWidth, BarTop + CutTopY * BarHeight );
		var tr = new Vector2( BarRight, BarTop );
		Span<Vector2> band = stackalloc Vector2[4]
		{
			tl, tr, new Vector2( tr.x, tr.y + 1.5f ), new Vector2( tl.x, tl.y + 1.5f )
		};
		painter.Fill = art.BorderColor;
		painter.Polygon( band );
		if ( art.Pip )
		{
			// The player's soul pip, in the game's spot left of the bar.
			painter.Fill = Ink;
			painter.Rect( new Rect( PipLeft, PipTop, 25, 22 ), new Painter.CornerRadii( 11 ) );
			painter.Fill = art.FillColor;
			painter.Rect( new Rect( PipLeft + 7, PipTop + 6, 15, 10 ), new Painter.CornerRadii( 5 ) );
			painter.Fill = Ink;
			painter.Rect( new Rect( PipLeft + 11, PipTop + 7.5f, 7, 7 ), new Painter.CornerRadii( 3.5f ) );
		}
	}

	static void PaintValue( Painter painter, in Art art )
	{
		if ( art.ValueAlpha <= 0 || string.IsNullOrEmpty( art.Value ) ) return;
		float font = art.Boss ? 12.6f : 18;
		float right = art.Boss ? BarRight - 15 : BarRight - 10;
		float top = art.Boss ? BarTop + 5 : BarTop + 1;
		float width = art.Value.Length * font * .58f;
		var center = new Vector2( right - width * .5f, top + ( font + 6 ) * .5f );
		RotateAbout( painter, center, -3 );
		painter.TextStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 ).WithSize( font )
			.WithAlignment( TextFlag.Right | TextFlag.CenterVertically )
			.WithColor( art.ValueColor.WithAlpha( art.ValueColor.a * art.ValueAlpha ) )
			.WithShadow( OffBlack.WithAlpha( .93f ), 5, null );
		painter.Text( art.Value, new Rect( right - 80, top, 80, font + 6 ) );
		RotateAbout( painter, center, 3 );
	}

	static void PaintPill( Painter painter, in Art art )
	{
		if ( art.Bounty <= 0 || art.BountyFont <= 0 ) return;
		float disc = 40 * art.PillScale, soulW = 16 * art.PillScale, soulH = 20 * art.PillScale, pad = 8 * art.PillScale;
		int digits = 1 + (int)MathF.Log10( art.Bounty );
		float numberW = digits * art.BountyFont * .58f;
		float capsule = pad * 2 + soulW + soulW * .21f + numberW;
		float total = disc + 3 + capsule;
		float x = BarCenterX - total * .5f;
		float y = BarBottom - 4;
		// The tier disc: dark face, thin offWhite ring, the camp's difficulty icon inside.
		var discRect = new Rect( x, y, disc, disc );
		painter.Fill = new Color( OffBlack.r, OffBlack.g, OffBlack.b, .5625f );
		painter.Circle( discRect );
		painter.Stroke = Stroke.Solid( OffWhite.WithAlpha( .9f ), 2 );
		painter.Outline( discRect, new Painter.CornerRadii( disc * .5f ), 2 );
		painter.Stroke = Stroke.None;
		if ( art.Icon is { IsValid: true, IsError: false } )
			painter.Texture( art.Icon, discRect.Shrink( disc * .15f ), Color.White, FilterMode.Bilinear );
		// The bounty capsule: soul icon and the number, offBlack like the stylesheet's pill.
		var capsuleRect = new Rect( x + disc + 3, y + (disc - 20) * .5f, capsule, 20 );
		painter.Fill = new Color( OffBlack.r, OffBlack.g, OffBlack.b, .5625f );
		painter.Rect( capsuleRect, new Painter.CornerRadii( 10 ) );
		painter.Fill = NameNeutral;
		PaintSoul( painter, new Vector2( capsuleRect.Left + pad + soulW * .5f, capsuleRect.Center.y ), soulW, soulH );
		painter.TextStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 ).WithSize( art.BountyFont )
			.WithAlignment( TextFlag.Left | TextFlag.CenterVertically )
			.WithColor( OffWhite ).WithShadow( OffBlack.WithAlpha( .93f ), 5, null );
		FittedText( painter, "$ " + art.Bounty, new Rect( capsuleRect.Left + pad + soulW * 1.21f, capsuleRect.Top,
			numberW + 4, 20 ) );
	}

	// The soul icon's flame, simplified from the game's icon_soul.vsvg outline for the pill's 16x20 slot.
	static void PaintSoul( Painter painter, Vector2 center, float width, float height )
	{
		float w = width * .5f, h = height * .5f, x = center.x, y = center.y;
		Span<Vector2> flame = stackalloc Vector2[7]
		{
			new Vector2( x + w * .55f, y - h ),
			new Vector2( x + w, y - h * .1f ),
			new Vector2( x + w * .55f, y + h * .85f ),
			new Vector2( x + w * .12f, y + h ),
			new Vector2( x - w * .6f, y + h * .55f ),
			new Vector2( x - w * .35f, y - h * .15f ),
			new Vector2( x - w * .05f, y - h * .55f )
		};
		painter.Polygon( flame );
	}

	static void PaintName( Painter painter, in Art art )
	{
		if ( !art.Named || string.IsNullOrWhiteSpace( art.Name ) ) return;
		float top = art.Bounty > 0 ? 46 : 22;
		var center = new Vector2( BarCenterX, top + 10 );
		RotateAbout( painter, center, -4 );
		painter.TextStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 ).WithSize( art.Font )
			.WithAlignment( TextFlag.Center )
			.WithColor( art.NameColor ).WithShadow( OffBlack.WithAlpha( .93f ), 4, null );
		FittedText( painter, art.Name, new Rect( BarCenterX - 57, top, 114, 20 ) );
		RotateAbout( painter, center, 4 );
	}

	static void PaintReward( Painter painter, in Art art )
	{
		painter.Fill = Ink;
		painter.Rect( new Rect( BarCenterX - 37, 0, 74, 27 ), new Painter.CornerRadii( 7 ) );
		painter.TextStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 850 ).WithSize( 19 )
			.WithAlignment( TextFlag.Center )
			.WithColor( new Color( .47f, 1f, .79f ) );
		FittedText( painter, "$ " + art.Reward, new Rect( BarCenterX - 37, 0, 74, 27 ) );
		var center = new Vector2( BarCenterX, 42 );
		painter.TextStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 ).WithSize( 17 )
			.WithAlignment( TextFlag.Center )
			.WithColor( new Color( .76f, .91f, .69f ) ).WithShadow( Ink, 2, null );
		FittedText( painter, art.Name, new Rect( BarCenterX - 57, 32, 114, 20 ) );
	}

	// Rotate the drawing axes about a point; the next draws land in the rotated frame. Undo with the same
	// call and the negated angle: the sequence and its inverse multiply back to identity.
	static void RotateAbout( Painter painter, Vector2 center, float angle )
	{
		painter.Translate( center );
		painter.Rotate( angle );
		painter.Translate( -center );
	}

	// The stylesheet's text-overflow: shrink: measure the string at the styled size and drop the font until
	// it fits its slot, so a long name fades smaller instead of clipping off the plate.
	static void FittedText( Painter painter, string text, Rect rect )
	{
		var measured = painter.MeasureText( text, new Vector2( rect.Width, 9999 ) );
		if ( measured.x > rect.Width && measured.x > 0 )
			painter.TextStyle = painter.TextStyle.WithSize( MathF.Max( 7, painter.TextStyle.FontSize * rect.Width / measured.x ) );
		painter.Text( text, rect );
	}

	static readonly Vector2[] Ping = new Vector2[8], Pong = new Vector2[8], Fill = new Vector2[8];

	// A bar layer draws as the diagonal quad's intersection with its rect (Sutherland-Hodgman): the fill,
	// chip and ticks all get the same sliced left edge and sloped top the game's shared mask gives them.
	static void FillClipped( Painter painter, Rect rect, Color color )
	{
		int count = 4;
		Ping[0] = new Vector2( BarLeft + EdgeX * BarWidth, BarTop + CutTopY * BarHeight );
		Ping[1] = new Vector2( BarRight, BarTop );
		Ping[2] = new Vector2( BarLeft + RightEdgeX * BarWidth, BarTop + BottomRightY * BarHeight );
		Ping[3] = new Vector2( BarLeft + EdgeX * BarWidth, BarTop + BottomLeftY * BarHeight );
		count = ClipEdge( Ping, count, Pong, true, rect.Left, false );
		if ( count == 0 ) return;
		count = ClipEdge( Pong, count, Ping, true, rect.Right, true );
		if ( count == 0 ) return;
		count = ClipEdge( Ping, count, Pong, false, rect.Top, false );
		if ( count == 0 ) return;
		count = ClipEdge( Pong, count, Fill, false, rect.Bottom, true );
		if ( count < 3 ) return;
		painter.Fill = color;
		painter.Polygon( Fill.AsSpan( 0, count ) );
	}

	// Keep the polygon's points on one side of a vertical (horizontal) plane; keepGreater flips the side.
	static int ClipEdge( Vector2[] source, int count, Vector2[] target, bool vertical, float plane, bool keepGreater )
	{
		int kept = 0;
		for ( int i = 0; i < count; i++ )
		{
			Vector2 a = source[i], b = source[(i + 1) % count];
			float da = vertical ? a.x - plane : a.y - plane;
			float db = vertical ? b.x - plane : b.y - plane;
			if ( keepGreater ) { da = -da; db = -db; }
			bool aIn = da >= 0, bIn = db >= 0;
			if ( aIn ) target[kept++] = a;
			if ( aIn != bIn ) target[kept++] = a + (b - a) * (da / (da - db));
		}
		return Math.Min( kept, 8 );
	}
}

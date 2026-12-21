using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The hero's level as the game's spirit jar, from citadel_hud_player_level.vcss: #SoulsFrame's 60x60
/// frame art over #SoulsFill's 52x51 fill, bottom-anchored and inset 5 by 4 at 0.4 opacity, with
/// #PlayerLevelNumber's 28px count 5 in from the jar's top and left behind a 6 and a 10px black glow. The
/// jar is #PlayerLevelContainer, the souls column's first row, so it rides directly above the souls
/// counter. The fill is the level curve's own progress — where the earned souls sit between
/// m_mapLevelInfo's threshold for this level and the next — and #LevelAmount carries the boons the
/// level has paid beside its own 35x20 plate.
///
/// The fill, frame and boon arrow are the game's art; the plate is repainted only when the level or its
/// share changes, since the fill is clipped inside a baked texture.
/// </summary>
internal sealed class DeadlockPlayerLevel
{
	const int TextureScale = 2;

	// Two scenes alive at once each own a plate, so neither may reuse the other's texture name.
	static int serial;

	Texture plate;
	Texture fill;
	Texture frame;
	Texture boonArrow;
	bool tried;

	Shown shown = new() { Level = -1, Share = -1, Boons = -1 };

	static Texture Load( string path ) =>
		Texture.Load( DeadlockMounts.Path( path ), false ) is { IsValid: true, IsError: false } texture ? texture : null;

	/// <summary>
	/// The plate and the game's art, made on the first draw. A system's constructor runs for every scene
	/// the type library builds, where the render device may not be up, so the draw path is where the jar
	/// can hold one. A failed creation logs once and leaves the jar out of the frame.
	/// </summary>
	bool Ensure()
	{
		if ( tried ) return plate is { IsValid: true };
		tried = true;
		try
		{
			plate = Texture.CreateRenderTarget( $"Spirit Jar {++serial}", ImageFormat.RGBA8888,
				new Vector2( DeadlockHudStyle.PlayerLevelSize ) * TextureScale );
			fill = Load( "panorama/images/hud/core/spirit_jar_fill_png.vtex" );
			frame = Load( "panorama/images/hud/core/spirit_jar_frame_png.vtex" );
			boonArrow = Load( "panorama/images/shop/keystat_boon_arrow_png.vtex" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Spirit jar: the plate could not be made, so the jar does not draw. {e.Message}" );
		}
		return plate is { IsValid: true };
	}

	/// <summary>Releases the plate, which this object owns; the art belongs to the asset system.</summary>
	internal void Release()
	{
		plate?.Dispose();
		plate = null;
		fill = null;
		frame = null;
		boonArrow = null;
	}

	struct Shown
	{
		public int Level, Boons;
		public float Share;

		public readonly bool Equals( Shown other ) => Level == other.Level && Boons == other.Boons && Share == other.Share;
	}

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport )
	{
		if ( hero.Data is null ) return;
		if ( !Ensure() ) return;
		float scale = DeadlockHudLayout.SoulsScale( viewport );
		int souls = hero.Scene.GetSystem<DeadlockSoulLedger>()?.Earned( hero.GameObject ) ?? 0;

		var state = new Shown
		{
			Level = hero.Level,
			// A thousandth of the jar is under a pixel of fill; repainting on every soul is not.
			Share = MathF.Round( DeadlockHudStyle.LevelFill( hero.Level, souls, hero.Data.Levels ) * 200 ) / 200,
			Boons = hero.Data.BoonsAt( hero.Level )
		};
		if ( !state.Equals( shown ) )
		{
			Paint( state );
			shown = state;
		}

		var jar = DeadlockHudLayout.LevelJar( viewport );
		hud.DrawTexture( plate, jar, Color.White );

		// #PlayerLevelNumber: 28px at the jar's middle, its margins 5 in from the top and left, over a
		// 6 and a 10px black glow.
		var numberRect = new Rect( jar.Left + DeadlockHudStyle.LevelNumberInset * scale,
			jar.Top + DeadlockHudStyle.LevelNumberInset * scale, jar.Width, jar.Height );
		var number = new TextRendering.Scope( DeadlockHudText.Number( state.Level ), DeadlockHudStyle.OffWhite,
			DeadlockHudStyle.LevelNumberFont * scale, "Inter", 800 );
		hud.DrawText( new TextRendering.Scope( DeadlockHudText.Number( state.Level ), new Color( 0, 0, 0, 160f / 255f ),
			DeadlockHudStyle.LevelNumberFont * scale, "Inter", 800 ), numberRect, TextFlag.Center );
		hud.DrawText( number, numberRect, TextFlag.Center );

		// #LevelAmount: the 35x20 #ffffff30 plate with the boon arrow inside it and the count beside, then the
		// hero's own CitadelHeroImage — 46x46 at the row's ui-scale 50%, 8 in from the count, as
		// hud_gold_and_ap_container.vcss and citadel_base_styles lay it out.
		var amount = DeadlockHudLayout.LevelAmount( viewport );
		var icon = new Rect( amount.Left, amount.Top + 3 * scale, DeadlockHudStyle.LevelIconWidth * scale, amount.Height );
		hud.DrawRect( icon, DeadlockHudStyle.LevelIconPlate, new Vector4( 2 * scale ) );
		if ( boonArrow is not null )
			hud.DrawTexture( boonArrow, icon, DeadlockHudStyle.Shard.WithAlpha( .9f ) );
		var count = new TextRendering.Scope( DeadlockHudText.Number( state.Boons ), DeadlockHudStyle.OffWhite,
			DeadlockHudStyle.LevelNumberFontSmall * scale, "Inter", 700 );
		float countLeft = icon.Right + 5 * scale;
		hud.DrawText( count, new Rect( countLeft, amount.Top, amount.Right - countLeft, amount.Height ), TextFlag.LeftCenter );

		if ( Portrait( hero.Data.Name ) is { } portrait )
		{
			float side = DeadlockHudStyle.LevelPortraitSize * scale;
			hud.DrawTexture( portrait, new Rect( countLeft + count.Measure().x + DeadlockHudStyle.LevelPortraitGap * scale,
				amount.Top + (amount.Height - side) * .5f, side, side ), Color.White );
		}
	}

	// The played hero's portrait, by the m_strIconImageSmall the heroes VData gives it: the game names the
	// panorama image by the extension it was authored with, and the compiled texture keeps it in its name.
	static readonly Dictionary<string, Texture> Portraits = [];

	static Texture Portrait( string heroName )
	{
		if ( Portraits.TryGetValue( heroName, out var cached ) ) return cached;
		Portraits[heroName] = null;

		var icon = DeadlockVData.Find( "scripts/heroes.vdata" )?.Get( heroName )?.GetStringProperty( "m_strIconImageSmall" );
		const string prefix = "file://{images}/";
		if ( icon is null || !icon.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
		{
			Log.Warning( $"Spirit jar: {heroName} names no portrait (m_strIconImageSmall), so the level row draws none." );
			return null;
		}

		var path = icon[prefix.Length..];
		var dot = path.LastIndexOf( '.' );
		if ( dot > 0 ) path = $"{path[..dot]}_{path[(dot + 1)..]}";
		if ( Texture.Load( DeadlockMounts.Path( $"panorama/images/{path}.vtex" ), false ) is { IsValid: true, IsError: false } texture )
			Portraits[heroName] = texture;
		else
			Log.Warning( $"Spirit jar: the install has no panorama/images/{path}.vtex, so {heroName}'s level row draws no portrait." );
		return Portraits[heroName];
	}

	void Paint( in Shown state )
	{
		float size = DeadlockHudStyle.PlayerLevelSize;
		using var painter = Painter.Begin( plate );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( TextureScale );

			// #SoulsFill: the 52x51 fill centred in its 60-wide box, 4 down from the jar's top, 0.4
			// opaque, clipped to the share of it the level has earned.
			var area = new Rect( (size - DeadlockHudStyle.SoulsFillWidth) * .5f, DeadlockHudStyle.SoulsFillTop,
				DeadlockHudStyle.SoulsFillWidth, DeadlockHudStyle.SoulsFillHeight );
			float filled = area.Height * Math.Clamp( state.Share, 0f, 1f );
			if ( fill is not null && filled > 0f )
			{
				using ( painter.Scope() )
				{
					painter.Clip( new Rect( area.Left, area.Bottom - filled, area.Width, filled ) );
					painter.Texture( fill, area, Color.White.WithAlpha( DeadlockHudStyle.SoulsFillOpacity ), FilterMode.Bilinear );
				}
			}
			if ( frame is not null )
				painter.Texture( frame, new Rect( 0, 0, size, size ), Color.White, FilterMode.Bilinear );
		}
	}
}

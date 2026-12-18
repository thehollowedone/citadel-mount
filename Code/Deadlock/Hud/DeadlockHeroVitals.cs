using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The local hero's vitals cluster as one plate texture repainted only when its content changes,
/// laid out from hud_health.vcss_c: the 64x212 health bar with its fill texture and segment ticks,
/// the 10x75 stamina pips beside it, the whole container at the game's rotateZ(-20deg). The game's
/// own bar numbers and frame art ride elements the compiled layout XMLs do not carry as text, so
/// their placement inside the cluster is an approximation. The plate texture lives with the scene.
/// </summary>
internal sealed class DeadlockHeroVitals
{
	// hud_health: .bars_container 135x310 rotateZ(-20deg); #health_bar 64x212 margin 4 0 1 1;
	// .small_progress_bar 10x75 margin-top 3; the fill texture from the healthbar image folder.
	const float ClusterWidth = 135, ClusterHeight = 310;
	const float BarLeft = 1, BarTop = 4, BarWidth = 64, BarHeight = 212;
	const float StaminaWidth = 10, StaminaHeight = 75, StaminaTop = 3, StaminaGap = 6;
	// .progress_bar_current 24px bold, #max_health 14px semi-bold #ddddddaa.
	const float CurrentFont = 24, MaxFont = 14;
	// #healthLines .line_large 3px offBlack at 0.7; the line spacing lives in the layout XML, so the
	// bar uses the mount's every-100-health step like the overhead plates do.
	const float TickHeight = 3, TickStep = 100;
	// .healthLow #health_bar runs a 2s loop; the game's low threshold is script-driven (not in the
	// stylesheet), so the cluster reuses the unit bars' 30% critical fraction.
	const float LowFraction = .3f, LowPeriod = 2f, NumberPeriod = 1f;
	const int TextureScale = 2;

	// The rotated cluster's axis-aligned bounds: the texture draws unrotated on screen and the
	// -20 degree turn happens inside it.
	static readonly Vector2 TextureSize = new(
		ClusterWidth * .9397f + ClusterHeight * .342f,
		ClusterWidth * .342f + ClusterHeight * .9397f );

	readonly Texture plate;
	readonly Texture fill;
	Shown shown;
	bool lowShown;

	public DeadlockHeroVitals()
	{
		plate = Texture.CreateRenderTarget( "Hero Vitals", ImageFormat.RGBA8888, TextureSize * TextureScale );
		fill = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/healthbar/healthbar_fill_texture_png.vtex" ), false );
	}

	struct Shown
	{
		public int Health, Maximum, Pips;
		public float Stamina;

		public readonly bool Equals( Shown other ) => Health == other.Health && Maximum == other.Maximum &&
			Pips == other.Pips && Stamina == other.Stamina;
	}

	/// <summary>Draws the cluster in the game's bottom-left slot, just above the ability row.</summary>
	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale, float now )
	{
		// #health_and_abilities_container: left 300 with the bars right-aligned inside its 250 width;
		// the cluster's bottom clears the ability row, which the container's own margins leave loose.
		float bottom = viewport.y - 180 * scale;
		var center = new Vector2( (395 + ClusterWidth * .5f) * scale, bottom - ClusterHeight * .5f * scale );
		var state = new Shown
		{
			Health = (int)hero.Health,
			Maximum = (int)hero.MaxHealth,
			Pips = Math.Max( 1, (int)MathF.Round( hero.Data.Stamina + hero.GearStamina +
				hero.BridgeStat( "MODIFIER_VALUE_STAMINA" ) ) ),
			Stamina = hero.Stamina
		};
		bool low = hero.MaxHealth > 0 && hero.Health / hero.MaxHealth <= LowFraction && !hero.KnockedOut;
		if ( low || !state.Equals( shown ) || lowShown != low )
		{
			Paint( state, low, now );
			shown = state;
			lowShown = low;
		}
		hud.DrawTexture( plate, new Rect( center - TextureSize * .5f * scale, TextureSize * scale ), Color.White );
	}

	void Paint( in Shown state, bool low, float now )
	{
		using var painter = Painter.Begin( plate );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( TextureScale );
			var clusterCenter = new Vector2( ClusterWidth * .5f, ClusterHeight * .5f );
			RotateAbout( painter, clusterCenter, -20 );
			PaintStamina( painter, in state );
			PaintHealth( painter, in state, low, now );
		}
	}

	static void RotateAbout( Painter painter, Vector2 center, float angle )
	{
		painter.Translate( center );
		painter.Rotate( angle );
		painter.Translate( -center );
	}

	void PaintHealth( Painter painter, in Shown state, bool low, float now )
	{
		var bar = new Rect( BarLeft, BarTop, BarWidth, BarHeight );
		// #health_bar background-color #333333ea.
		painter.Fill = new Color( .2f, .2f, .2f, 234f / 255f );
		painter.Rect( bar );
		float fraction = state.Maximum > 0 ? Math.Clamp( (float)state.Health / state.Maximum, 0, 1 ) : 0;
		float fillHeight = BarHeight * fraction;
		var fillRect = new Rect( BarLeft, BarTop + BarHeight - fillHeight, BarWidth, fillHeight );
		if ( fillHeight > 0 )
		{
			// #health_bar .ProgressBarLeft: offWhite with the mounted fill texture at background-size
			// cover, then the ticks, both clipped to the fill like the stylesheet's shared mask does.
			using ( painter.Scope() )
			{
				painter.Clip( fillRect );
				painter.Fill = low ? Color.Lerp( DeadlockHudStyle.OffWhite, DeadlockHudStyle.Enemy, .5f - .5f * MathF.Cos( now / LowPeriod * MathF.PI * 2 ) ) : DeadlockHudStyle.OffWhite;
				if ( fill is { IsValid: true, IsError: false } )
					painter.Texture( fill, Cover( new Vector2( fill.Width, fill.Height ), fillRect ), Color.White, FilterMode.Bilinear );
				else
					painter.Rect( fillRect );
				// #healthLines .line_large: 3px offBlack at 0.7 over the fill.
				painter.Fill = DeadlockHudStyle.OffBlack.WithAlpha( .7f );
				for ( float at = TickStep; at < state.Maximum; at += TickStep )
				{
					float y = BarTop + BarHeight - BarHeight * at / state.Maximum;
					if ( y <= fillRect.Top ) painter.Rect( new Rect( BarLeft, y - TickHeight, BarWidth, TickHeight ) );
				}
			}
		}
		// .healthLow #health_bar_frame wash #FF410D, read as the pulsing red edge the low state shows.
		if ( low )
		{
			painter.Fill = DeadlockHudStyle.Enemy.WithAlpha( .5f - .5f * MathF.Cos( now / LowPeriod * MathF.PI * 2 ) );
			painter.Stroke = Stroke.Solid( painter.Fill, 2 );
			painter.Outline( bar, new Painter.CornerRadii( 0 ), 2 );
			painter.Stroke = Stroke.None;
		}
		// .progress_bar_current 24px bold with the 1px black offset shadow; #max_health 14px #ddddddaa.
		float numberScale = low ? 1 + .015f * (1 - MathF.Cos( now / NumberPeriod * MathF.PI * 2 )) : 1;
		var currentStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 )
			.WithSize( CurrentFont * numberScale ).WithAlignment( TextFlag.Center )
			.WithColor( Color.White ).WithShadow( new Color( .047f, .047f, .055f, 234f / 255f ), 1, null );
		var maxStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 600 )
			.WithSize( MaxFont ).WithAlignment( TextFlag.Center )
			.WithColor( new Color( 221f / 255f, 221f / 255f, 221f / 255f, 170f / 255f ) );
		painter.TextStyle = currentStyle;
		painter.Text( state.Health.ToString(), new Rect( BarLeft, BarTop + 26, BarWidth, 30 ) );
		if ( state.Maximum > 0 )
		{
			painter.TextStyle = maxStyle;
			painter.Text( $"/ {state.Maximum}", new Rect( BarLeft, BarTop + 58, BarWidth, 18 ) );
		}
	}

	static Rect Cover( Vector2 textureSize, Rect rect )
	{
		if ( textureSize.x <= 0 || textureSize.y <= 0 ) return rect;
		float scale = Math.Max( rect.Width / textureSize.x, rect.Height / textureSize.y );
		var size = textureSize * scale;
		return new Rect( rect.Center - size * .5f, size );
	}

	void PaintStamina( Painter painter, in Shown state )
	{
		float left = BarLeft + BarWidth + StaminaGap;
		for ( int i = 0; i < state.Pips; i++ )
		{
			float fill = Math.Clamp( state.Stamina - i, 0f, 1f );
			var rect = new Rect( left + i * (StaminaWidth + StaminaGap), StaminaTop, StaminaWidth, StaminaHeight );
			// The pip backer is the bar's own #333333ea and the fill its offWhite; a partial point
			// shows at the reduced opacity the game's mid-recharge pips read at.
			painter.Fill = new Color( .2f, .2f, .2f, 234f / 255f );
			painter.Rect( rect );
			if ( fill > 0 )
			{
				painter.Fill = DeadlockHudStyle.OffWhite.WithAlpha( fill >= 1 ? 1f : .45f );
				painter.Rect( new Rect( rect.Left, rect.Bottom - rect.Height * fill, rect.Width, rect.Height * fill ) );
			}
		}
	}
}

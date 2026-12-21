using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The local hero's vitals cluster as one plate texture repainted while its content or its animation
/// changes, laid out from hud_health.vcss: the 64x212 health bar with its fill texture, its segment lines
/// and its #health_bar_frame, the 10x75 stamina bars beside it, the whole container at the game's
/// rotateZ(-20deg). The frame is the game's own vsvg, drawn as the mount rasterizes it; the plate lives
/// with the scene.
/// </summary>
internal sealed class DeadlockHeroVitals
{
	const int TextureScale = 2;

	// The plate is the turned box's axis-aligned bounds, so it holds every corner of the bar and the
	// stamina strips once they are turned; DeadlockHudLayout's VitalsSize and VitalsCorners are that
	// arithmetic.

	// Two scenes alive at once each own a plate, so neither may reuse the other's texture name.
	static int serial;

	Texture plate;
	Texture fill;
	Texture frame;
	bool tried;
	bool frameMissing;
	Shown shown;
	bool lowShown;
	int drainFrom;
	float drainAt;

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
		if ( !Ensure() ) return;
		int staminaPoints = Math.Max( 1, (int)MathF.Round( hero.Data.Stamina + hero.GearStamina +
			hero.BridgeStat( "MODIFIER_VALUE_STAMINA" ) ) );
		var state = new Shown
		{
			Health = (int)hero.Health,
			Maximum = (int)hero.MaxHealth,
			Pips = staminaPoints,
			// A hundredth of a point is under a pixel of bar; repainting on every regen tick is not.
			Stamina = MathF.Round( hero.Stamina * 100 ) / 100
		};
		// A hit opens the game's healthLost drain: the slice the bar lost settles over its 1s transition.
		if ( state.Health < shown.Health && state.Maximum == shown.Maximum )
		{
			drainFrom = shown.Health;
			drainAt = now;
		}
		bool draining = drainFrom > state.Health && now - drainAt < DeadlockHudStyle.HealthDrainTime;
		bool low = hero.MaxHealth > 0 && hero.Health / hero.MaxHealth <= DeadlockHudStyle.LowFraction && !hero.KnockedOut;
		if ( low || draining || !state.Equals( shown ) || lowShown != low )
		{
			Paint( state, low, now );
			shown = state;
			lowShown = low;
		}
		hud.DrawTexture( plate, DeadlockHudLayout.Vitals( viewport, scale ), Color.White );
	}

	/// <summary>
	/// The plate and the game's fill, made on the first draw. A system's constructor runs for every scene
	/// the type library builds, where the render device may not be up, so the draw path is where the
	/// element can hold one. A failed creation logs once and leaves the cluster out of the frame.
	/// </summary>
	bool Ensure()
	{
		if ( tried ) return plate is { IsValid: true };
		tried = true;
		try
		{
			plate = Texture.CreateRenderTarget( $"Hero Vitals {++serial}", ImageFormat.RGBA8888,
				DeadlockHudLayout.VitalsSize * TextureScale );
			fill = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/healthbar/healthbar_fill_texture_png.vtex" ), false );
			frame = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/healthbar/healthbar_frame_with_regen.vsvg" ), false );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Hero vitals: the plate could not be made, so the cluster does not draw. {e.Message}" );
		}
		return plate is { IsValid: true };
	}

	/// <summary>Releases the plate, which this object owns; the fill belongs to the asset system.</summary>
	internal void Release()
	{
		plate?.Dispose();
		plate = null;
		fill = null;
	}

	void Paint( in Shown state, bool low, float now )
	{
		using var painter = Painter.Begin( plate );
		painter.Clear( Color.Transparent );
		using ( painter.Scope() )
		{
			painter.Scale( TextureScale );
			// The plate is the turned box, so the turn is about the plate's centre and the bar's own
			// centre lands on it: every corner stays inside the texture instead of being clipped.
			painter.Translate( DeadlockHudLayout.VitalsSize * .5f );
			painter.Rotate( DeadlockHudStyle.VitalsRotation );
			painter.Translate( -DeadlockHudLayout.BarsCentre );
			PaintStamina( painter, in state );
			PaintHealth( painter, in state, low, now );
		}
	}

	void PaintHealth( Painter painter, in Shown state, bool low, float now )
	{
		var bar = new Rect( DeadlockHudStyle.HealthBarLeft, DeadlockHudStyle.HealthBarTop,
			DeadlockHudStyle.HealthBarWidth, DeadlockHudStyle.HealthBarHeight );
		Bar( painter, bar, bar.Top, bar.Bottom, 1, DeadlockHudStyle.HealthBacker );

		float maximum = MathF.Max( 1, state.Maximum );
		float fraction = Math.Clamp( state.Health / maximum, 0, 1 );
		float fillHeight = bar.Height * fraction;
		// #health_bar .ProgressBarLeft: the offWhite fill under the mounted health fill texture, which the
		// sheet stretches over the filled part of the bar (background-size: cover).
		Span<Vector2> shown = stackalloc Vector2[4];
		if ( fillHeight > 0 && Band( bar, bar.Bottom - fillHeight, bar.Bottom, 1, shown ) )
		{
			painter.Fill = DeadlockHudStyle.OffWhite;
			painter.Polygon( shown );
			if ( fill is { IsValid: true, IsError: false } )
			{
				painter.Fill = fill;
				painter.Polygon( shown );
			}
		}
		PaintDrain( painter, state, now, bar );

		// #healthLines: the 3px offBlack segment lines across the whole bar, the 100s full width and
		// the 50s at .line_small's 30%. .healthLow runs them through 'vibrate', which shakes their
		// scale2d to 1.1 and back every 0.7s.
		float shake = 1 + (low ? Envelope( now / DeadlockHudStyle.HealthVibratePeriod, .3f, .1f ) : 0);
		var line = DeadlockHudStyle.OffBlack.WithAlpha( DeadlockHudStyle.HealthLineOpacity );
		for ( float at = 50; at < maximum; at += 50 )
		{
			bool large = MathF.Abs( at % 100 ) < .01f;
			float width = (large ? 1 : DeadlockHudStyle.HealthSmallLine) * shake;
			float y = bar.Bottom - bar.Height * at / maximum;
			Bar( painter, bar, y - DeadlockHudStyle.HealthLineHeight, y, width, line );
		}

		// #health_bar_frame: the game's own 68x220 frame art, washed #142304 normally and #cc340a while the
		// hero is low, pulsing over the 2s the low state's own animation runs. It is the frame's shape, not a
		// border: the stylesheet draws no edge on the bar itself.
		float pulse = .5f - .5f * MathF.Cos( now / DeadlockHudStyle.HealthLowPulsePeriod * MathF.PI * 2 );
		var frameWash = low ? Color.Lerp( DeadlockHudStyle.HealthFrame, DeadlockHudStyle.HealthDrain, pulse ) : DeadlockHudStyle.HealthFrame;
		if ( frame is { IsValid: true, IsError: false } )
			painter.Texture( frame, new Rect( bar.Left - 1, bar.Top - 2, DeadlockHudStyle.HealthFrameWidth,
				DeadlockHudStyle.HealthFrameHeight ), frameWash, FilterMode.Bilinear );
		else if ( !frameMissing )
		{
			frameMissing = true;
			Log.Warning( "Hero vitals: the install has no panorama/images/hud/healthbar/healthbar_frame_with_regen.vsvg, so the bar draws without its frame." );
		}

		// .progress_bar_current 24px bold white with the 1px #0c0c0cee shadow, #FFE3DB under a red
		// glow at low health; #max_health 14px semi-bold #ddddddaa.
		var currentStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 800 )
			.WithSize( DeadlockHudStyle.HealthCurrentFont ).WithAlignment( TextFlag.Center )
			.WithColor( low ? DeadlockHudStyle.HealthLowNumber : Color.White )
			.WithShadow( DeadlockHudStyle.HealthNumberShadow, 0, new Vector2( 1, 1 ) );
		// .healthLow .progress_bar_current swaps the hard shadow for a 5px colorEnemy glow.
		if ( low ) currentStyle = currentStyle.WithShadow( DeadlockHudStyle.Enemy.WithAlpha( .85f ), 5, Vector2.Zero );
		var maxStyle = TextStyle.Default.WithFont( "Inter", null, null ).WithWeight( 600 )
			.WithSize( DeadlockHudStyle.HealthMaxFont ).WithAlignment( TextFlag.Center )
			.WithColor( DeadlockHudStyle.HealthMaxNumber );
		// .progress_bar_numbers sits vertically centered on the bar with the #max_health column's
		// 8px right inset.
		painter.TextStyle = currentStyle;
		painter.Text( DeadlockHudText.Number( state.Health ), new Rect( bar.Left, bar.Center.y - 30, bar.Width - 8, 30 ) );
		if ( state.Maximum > 0 )
		{
			painter.TextStyle = maxStyle;
			painter.Text( DeadlockHudText.OverMaximum( state.Maximum ), new Rect( bar.Left, bar.Center.y, bar.Width - 8, 18 ) );
		}
	}

	/// <summary>
	/// #health_bar.healthLost .ProgressBarMiddle: the slice the bar just lost, #cc340a, settling to
	/// nothing over the 1s background-color transition the stylesheet declares. Both the slice and the
	/// frame of that second are the game's; its easing is not in the stylesheet.
	/// </summary>
	void PaintDrain( Painter painter, in Shown state, float now, Rect bar )
	{
		if ( drainFrom <= state.Health || state.Maximum <= 0 ) return;
		float age = now - drainAt;
		if ( age < 0 || age >= DeadlockHudStyle.HealthDrainTime ) return;
		float settled = 1 - age / DeadlockHudStyle.HealthDrainTime;
		float top = bar.Bottom - bar.Height * Math.Min( drainFrom, state.Maximum ) / state.Maximum;
		float bottom = bar.Bottom - bar.Height * state.Health / state.Maximum;
		float slice = (bottom - top) * settled;
		if ( slice <= 0 ) return;
		Bar( painter, bar, top, top + slice, 1, DeadlockHudStyle.HealthDrain );
	}

	/// <summary>
	/// One horizontal slice of the bar cut to the shared opacity-mask's wedge: the mask's left and right
	/// edges at each end of the slice, its left shoulder cutting in over the last 2.4% of the bar, and the
	/// slice's own width where the sheet's segment line ends before the mask does. False when the slice
	/// falls outside the wedge entirely.
	/// </summary>
	static bool Band( Rect bar, float top, float bottom, float width, Span<Vector2> slice )
	{
		if ( bottom <= top || width <= 0 ) return false;
		float upper = Math.Clamp( (top - bar.Top) / bar.Height, 0, 1 );
		float lower = Math.Clamp( (bottom - bar.Top) / bar.Height, 0, 1 );
		float leftTop = bar.Left + DeadlockHudStyle.HealthMaskLeftAt( upper ) * bar.Width;
		float leftBottom = bar.Left + DeadlockHudStyle.HealthMaskLeftAt( lower ) * bar.Width;
		float limit = bar.Left + width * bar.Width;
		float topRight = MathF.Min( bar.Left + DeadlockHudStyle.HealthMaskRightAt( upper ) * bar.Width, limit );
		float bottomRight = MathF.Min( bar.Left + DeadlockHudStyle.HealthMaskRightAt( lower ) * bar.Width, limit );
		if ( topRight <= leftTop && bottomRight <= leftBottom ) return false;
		slice[0] = new Vector2( leftTop, top );
		slice[1] = new Vector2( topRight, top );
		slice[2] = new Vector2( bottomRight, bottom );
		slice[3] = new Vector2( leftBottom, bottom );
		return true;
	}

	static void Bar( Painter painter, Rect bar, float top, float bottom, float width, Color color )
	{
		Span<Vector2> slice = stackalloc Vector2[4];
		if ( !Band( bar, top, bottom, width, slice ) ) return;
		painter.Fill = color;
		painter.Polygon( slice );
	}

	/// <summary>
	/// The 'vibrate' keyframes' envelope: 1, 1.03, 1.05, 1.03 back to 1 inside one period, as a share
	/// of the peak the selector scales the lines by.
	/// </summary>
	static float Envelope( float cycles, float peakAt, float peak )
	{
		float t = cycles - MathF.Floor( cycles );
		return t <= peakAt ? t / peakAt * peak : MathF.Max( 0, 1 - (t - peakAt) / (1 - peakAt) ) * peak;
	}

	/// <summary>
	/// The stamina bars: .small_progress_bar's 10x75 flowed right of the health bar with its 3px top
	/// margin and no declared gap. Each bar shows its own point's fill — the points above it full, the one
	/// under it partly up.
	/// </summary>
	void PaintStamina( Painter painter, in Shown state )
	{
		float left = DeadlockHudStyle.HealthBarLeft + DeadlockHudStyle.HealthBarWidth;
		for ( int i = 0; i < state.Pips; i++ )
		{
			var rect = new Rect( left + i * DeadlockHudStyle.StaminaWidth, DeadlockHudStyle.StaminaTop,
				DeadlockHudStyle.StaminaWidth, DeadlockHudStyle.StaminaHeight );
			painter.Fill = DeadlockHudStyle.HealthBacker;
			painter.Rect( rect );
			float value = DeadlockHudStyle.StaminaFill( state.Stamina, i );
			if ( value <= 0 ) continue;
			painter.Fill = DeadlockHudStyle.OffWhite;
			painter.Rect( new Rect( rect.Left, rect.Bottom - rect.Height * value, rect.Width, rect.Height * value ) );
		}
	}
}

using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The shield rings beside the health bar, from hud_shields.vcss with hud_health_container.vcss' own
/// placement: #BulletShieldContainer's 45px .RadialClipProgress on a #0F2100 .RadialClipBackground,
/// its 3px border courageBrightColor, its 21x23 .ShieldIcon the same colour at 0.7 and the 14px bold
/// .ShieldsCurrentValue bottom-right on a 3px offBlack spread. The ring rides inside the rotated vitals
/// box, so its centre is mapped through the plate's own turn. A spent pool keeps the plate up for the
/// rest of its window at 0.5 with the value in #cc340a, the game's .BulletShieldEmpty.
///
/// The pool is the hero's single <see cref="DeadlockHero.Barrier"/>. The game keeps a bullet pool and a
/// spirit pool apart (#BulletShieldContainer / #TechShieldContainer, courage against spirit); this
/// mount's barrier records neither, so one ring draws, it wears the bullet colour and it carries
/// #BulletShieldIcon's own mark.
/// </summary>
internal sealed class DeadlockHeroShields
{
	const int ArcSegments = 48;

	float peak;

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		float pool = hero.Barrier;
		if ( !hero.BarrierWindow )
		{
			// The modifier lapsed: the next grant starts a fresh plate, so the ring's maximum goes with it.
			peak = 0f;
			return;
		}
		if ( pool > peak ) peak = pool;

		bool empty = pool <= 0f;
		float share = peak > 0f ? Math.Clamp( pool / peak, 0f, 1f ) : 0f;
		// The empty state halves the whole container's opacity and drops the icon's wash to white; the
		// ring keeps the pool's own colour.
		float alpha = empty ? DeadlockHudStyle.ShieldEmptyOpacity : 1f;
		var tint = DeadlockHudStyle.Courage;

		var ring = DeadlockHudLayout.ShieldRing( false, false );
		var centre = DeadlockHudLayout.OnScreen( viewport, scale, ring.Center );
		float diameter = DeadlockHudStyle.ShieldRingDiameter * scale;
		float border = DeadlockHudStyle.ShieldRingBorder * scale;

		// .RadialClipBackground and the filled share of .RadialClipProgress: the clip runs from the top
		// of the circle clockwise, drawn as the heavy arc the panel leaves inside its border.
		Circle( hud, centre, diameter, DeadlockHudStyle.ShieldRingBacker.WithAlpha( alpha ) );
		if ( share > 0f )
			Arc( hud, centre, diameter * .5f - border, border * 2,
				tint.WithAlpha( .85f * alpha ), 0f, MathF.PI * 2f * share );
		Arc( hud, centre, diameter * .5f - border * .5f, border, tint.WithAlpha( alpha ), 0f, MathF.PI * 2f );

		// .ShieldIcon: the 21x23 mark at the ring's middle, washed its ring's colour at 0.7.
		ShieldMark( hud, centre, DeadlockHudStyle.ShieldIconWidth * scale, DeadlockHudStyle.ShieldIconHeight * scale,
			(empty ? DeadlockHudStyle.OffWhite : DeadlockHudStyle.Courage).WithAlpha( DeadlockHudStyle.ShieldIconOpacity * alpha ) );

		// .ShieldsCurrentValue: 14px bold, right-aligned at the ring's bottom with a 4px bottom margin,
		// #cc340a in the empty state; its rotateZ(-10deg) needs a transform the painter does not have.
		float labelHeight = DeadlockHudStyle.ShieldValueFont * scale * 1.3f;
		var label = new Rect( centre.x, centre.y + diameter * .5f - DeadlockHudStyle.ShieldValueBottom * scale - labelHeight,
			diameter * .5f - border, labelHeight );
		string amount = DeadlockHudText.Number( (int)MathF.Ceiling( pool ) );
		var value = new TextRendering.Scope( amount, empty ? DeadlockHudStyle.HealthDrain.WithAlpha( alpha ) : DeadlockHudStyle.OffWhite.WithAlpha( alpha ),
			DeadlockHudStyle.ShieldValueFont * scale, "Inter", 700 );
		var edge = new TextRendering.Scope( amount, DeadlockHudStyle.OffBlack.WithAlpha( alpha ),
			DeadlockHudStyle.ShieldValueFont * scale, "Inter", 700 );
		float shadow = DeadlockHudStyle.ShieldValueShadow * scale;
		foreach ( var offset in Spread )
			hud.DrawText( edge, new Rect( label.Position + offset * shadow, label.Size ), TextFlag.RightCenter );
		hud.DrawText( value, label, TextFlag.RightCenter );
	}

	static readonly Vector2[] Spread = [new( 1, 0 ), new( -1, 0 ), new( 0, 1 ), new( 0, -1 ), new( .7f, .7f ), new( -.7f, .7f )];

	// .BulletShieldIcon: the game's own icon_damage_force.vsvg, drawn as a contain fit inside the 21x23 box and
	// washed the ring's colour at 0.7. The mount's single barrier ring is the bullet pool's, so this is the mark
	// it wears; an install without the art says so once and the ring draws without one.
	static Texture icon;
	static bool iconTried;

	static Texture ShieldIcon()
	{
		if ( iconTried ) return icon;
		iconTried = true;
		const string path = "panorama/images/hud/core/icon_damage_force.vsvg";
		if ( Texture.Load( DeadlockMounts.Path( path ), false ) is { IsValid: true, IsError: false } loaded )
			icon = loaded;
		else
			Log.Warning( $"Shield rings: the install has no {path}, so the ring draws no mark." );
		return icon;
	}

	static void ShieldMark( HudPainter hud, Vector2 centre, float width, float height, Color color )
	{
		if ( ShieldIcon() is not { } mark ) return;
		float fit = MathF.Min( width / mark.Width, height / mark.Height );
		var size = new Vector2( mark.Width, mark.Height ) * fit;
		hud.DrawTexture( mark, new Rect( centre - size * .5f, size ), color );
	}

	static void Circle( HudPainter hud, Vector2 centre, float diameter, Color color )
		=> hud.DrawCircle( centre, new Vector2( diameter ), color );

	/// <summary>One arc, in radians from the top of the circle running clockwise, as a thick polyline.</summary>
	static void Arc( HudPainter hud, Vector2 centre, float radius, float width, Color color, float start, float end )
	{
		float sweep = end - start;
		if ( radius <= 0f || width <= 0f || MathF.Abs( sweep ) < .0001f ) return;
		int steps = Math.Max( 2, (int)MathF.Ceiling( ArcSegments * MathF.Abs( sweep ) / (MathF.PI * 2f) ) );
		var caps = new Vector4( 1, 1, 1, 1 );
		var from = At( centre, radius, start );
		for ( int i = 1; i <= steps; i++ )
		{
			var to = At( centre, radius, start + sweep * i / steps );
			hud.DrawLine( from, to, width, color, caps );
			from = to;
		}
	}

	// A quarter turn up from three o'clock is the top of the circle, which is where the clip starts.
	static Vector2 At( Vector2 centre, float radius, float angle )
		=> centre + new Vector2( MathF.Cos( angle - MathF.PI * .5f ), MathF.Sin( angle - MathF.PI * .5f ) ) * radius;
}

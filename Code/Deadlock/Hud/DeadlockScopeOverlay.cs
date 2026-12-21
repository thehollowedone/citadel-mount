using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The scope overlay, from hud_screen_effects_scope.vcss: side bars over 35% of the screen each, and
/// #scope_img a screen-height square whose art carries both the circular cut-out and the reticle. Every weapon
/// shares the one art file and differs only in the FOV behind it.
///
/// .scoped is the weapon's own state, so a weapon that cannot zoom never draws the overlay, and it snaps up
/// with the zoom rather than at the end of it.
/// </summary>
internal sealed class DeadlockScopeOverlay
{
	Texture scope;
	bool requested;

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport )
	{
		if ( !hero.ZoomHeld ) return;

		float size = viewport.y;
		float left = (viewport.x - size) * .5f;
		var mask = Color.Black.WithAlpha( DeadlockHudStyle.ScopeMaskAlpha );
		if ( left > 0f )
		{
			hud.DrawRect( new Rect( 0, 0, left, viewport.y ), mask );
			hud.DrawRect( new Rect( left + size, 0, viewport.x - left - size, viewport.y ), mask );
		}

		if ( !requested )
		{
			requested = true;
			scope = Texture.Load( DeadlockMounts.Path( "panorama/images/hud/crosshair/scope_common_psd.vtex" ), false );
		}
		if ( scope is { IsValid: true, IsError: false } )
			hud.DrawTexture( scope, new Rect( left, 0, size, size ) );
	}
}

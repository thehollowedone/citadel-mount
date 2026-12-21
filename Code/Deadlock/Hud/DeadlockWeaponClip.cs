using System;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The weapon's clip, from hud_weapon_clip.vcss: one 8x10 white cell per round on the .clip backer at 0.8
/// opacity, the reload filling it back in. hud.vcss puts the clip and its #out_of_ammo_label 200px under
/// the reticle. A reload's length is taken from the run the timer started, not restated from its duration.
/// </summary>
internal sealed class DeadlockWeaponClip
{
	float reloadTotal;
	float lastReload;
	float lowAlpha;
	readonly System.Collections.Generic.Dictionary<string, int> thresholds = [];

	// .low_ammo is the weapon's own m_nLowAmmoIndicatorThreshold from its primary weapon info. Every
	// shipped weapon leaves the field out and one writes 0, so a weapon that names none never raises it.
	int LowAmmoThreshold( string weaponKey )
	{
		if ( string.IsNullOrEmpty( weaponKey ) ) return 0;
		if ( thresholds.TryGetValue( weaponKey, out var cached ) ) return cached;
		float value = DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( weaponKey )
			?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_nLowAmmoIndicatorThreshold", 0f ) ?? 0f;
		return thresholds[weaponKey] = (int)Math.Clamp( value, 0f, 1000f );
	}

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale, float now )
	{
		int capacity = hero.LoadedCapacity;
		if ( capacity <= 0 ) return;

		if ( lastReload <= 0 && hero.ReloadTime > 0 ) reloadTotal = hero.ReloadTime;
		lastReload = hero.ReloadTime;
		if ( hero.ReloadTime <= 0 ) reloadTotal = 0;

		float filled = DeadlockHudStyle.ClipFill( hero.Remaining, capacity, hero.ReloadTime, reloadTotal ) * capacity;
		float cell = DeadlockHudStyle.ClipCellWidth * scale, height = DeadlockHudStyle.ClipCellHeight * scale;
		float gap = DeadlockHudStyle.ClipGap * scale;
		float width = capacity * cell + (capacity - 1) * gap;
		float top = viewport.y * .5f + DeadlockHudStyle.AmmoLabelOffset * scale - height - 8 * scale;
		float left = viewport.x * .5f - width * .5f;

		for ( int i = 0; i < capacity; i++ )
		{
			var cellRect = new Rect( left + i * (cell + gap), top, cell, height );
			hud.DrawRect( cellRect, DeadlockHudStyle.ClipBacker );
			if ( i < filled )
				hud.DrawRect( cellRect, Color.White.WithAlpha( DeadlockHudStyle.ClipOpacity ) );
			else if ( i == (int)filled && hero.ReloadTime > 0 )
				// The round the reload is putting back, lit by how whole it is.
				hud.DrawRect( new Rect( cellRect.Left, cellRect.Bottom - height * (filled - i), cell, height * (filled - i) ),
					Color.White.WithAlpha( DeadlockHudStyle.ClipOpacity ) );
		}

		DrawLowAmmo( hud, hero, viewport, scale );
		if ( hero.Remaining > 0 || hero.ReloadTime > 0 ) return;
		// .out_of_ammo #out_of_ammo_label: a 30px colorEnemy label behind a 10px glow, pulsing
		// '#DB0000' to '#FF9696' over the no_ammo_pulse second.
		float pulse = .5f - .5f * MathF.Cos( now * MathF.PI * 2 );
		var color = Color.Lerp( DeadlockHudStyle.AmmoPulseDark, DeadlockHudStyle.AmmoPulseLight, pulse );
		var labelRect = new Rect( viewport.x * .5f - 120 * scale, viewport.y * .5f + DeadlockHudStyle.AmmoLabelOffset * scale,
			240 * scale, DeadlockHudStyle.AmmoLabelFont * scale * 1.2f );
		var glow = new TextRendering.Scope( "OUT OF AMMO", DeadlockHudStyle.Enemy.WithAlpha( .45f ),
			DeadlockHudStyle.AmmoLabelFont * scale, "Inter", 800 );
		for ( int i = 0; i < 8; i++ )
		{
			float angle = i * MathF.PI * .25f;
			hud.DrawText( glow, labelRect.Center + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) *
				DeadlockHudStyle.AmmoLabelGlow * .5f * scale, TextFlag.Center );
		}
		hud.DrawText( new TextRendering.Scope( "OUT OF AMMO", color, DeadlockHudStyle.AmmoLabelFont * scale, "Inter", 800 ),
			labelRect, TextFlag.Center );
	}

	/// <summary>
	/// hud.vcss' #low_ammo_label: the same 30px line 200 under the reticle, #FF410D behind a 10px
	/// colorEnemyD glow, faded in over the .low_ammo state's 0.4s. It yields to OUT OF AMMO when the
	/// clip is empty.
	/// </summary>
	void DrawLowAmmo( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		bool low = hero.Remaining > 0 && hero.Remaining <= LowAmmoThreshold( hero.Primary?.Key );
		float target = low ? 1f : 0f;
		lowAlpha = Math.Clamp( lowAlpha + Math.Sign( target - lowAlpha ) * Time.Delta / .4f, 0f, 1f );
		if ( lowAlpha <= 0f ) return;

		var labelRect = new Rect( viewport.x * .5f - 120 * scale, viewport.y * .5f + DeadlockHudStyle.AmmoLabelOffset * scale,
			240 * scale, DeadlockHudStyle.AmmoLabelFont * scale * 1.2f );
		var glow = new TextRendering.Scope( "LOW AMMO", DeadlockHudStyle.Enemy.WithAlpha( .45f * lowAlpha ),
			DeadlockHudStyle.AmmoLabelFont * scale, "Inter", 800 );
		for ( int i = 0; i < 8; i++ )
		{
			float angle = i * MathF.PI * .25f;
			hud.DrawText( glow, labelRect.Center + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) *
				DeadlockHudStyle.AmmoLabelGlow * .5f * scale, TextFlag.Center );
		}
		hud.DrawText( new TextRendering.Scope( "LOW AMMO", DeadlockHudStyle.AmmoLabelLow.WithAlpha( lowAlpha ),
			DeadlockHudStyle.AmmoLabelFont * scale, "Inter", 800 ), labelRect, TextFlag.Center );
	}
}

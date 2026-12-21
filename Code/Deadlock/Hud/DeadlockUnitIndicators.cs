using System;
using System.Collections.Generic;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The enemy heroes the screen does not show, marked round the reticle the way hud.vcss'
/// .damage_offscreen entry and hud_unit_indicators_v2.vcss' distance classes draw them: a 120x120 entry
/// with its arrow on the side the enemy lies, #unit_info's 42x36 plate on a 3px rgba(139,0,0,.5) border
/// carrying the portrait and a 6px health strip, and the entry's scale and opacity taken from the
/// distance bands the sheet defines at 2000, 3000, 5000 and 10000 units.
///
/// The sheet's own @define distanceAppear 2000 and distanceAppearLOS 10000 gate an entry, so a hero
/// shows within 2000 units outright or within 10000 with a clear line to it. The C++ gate the panel also
/// runs on (damage done to the viewer, an idle timeout) is not in the sheet and the mount does not track
/// it here.
/// </summary>
internal sealed class DeadlockUnitIndicators
{
	const float Degrees = MathF.PI / 180f;

	static readonly Dictionary<string, Texture> Portraits = [];

	DeadlockSceneList<DeadlockHero> heroes;

	static Texture Portrait( string heroName )
	{
		if ( Portraits.TryGetValue( heroName, out var cached ) ) return cached;
		Portraits[heroName] = null;
		var icon = DeadlockVData.Find( "scripts/heroes.vdata" )?.Get( heroName )?.GetStringProperty( "m_strIconImageSmall" );
		const string prefix = "file://{images}/";
		if ( icon is null || !icon.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return null;
		var path = icon[prefix.Length..];
		var dot = path.LastIndexOf( '.' );
		if ( dot > 0 ) path = $"{path[..dot]}_{path[(dot + 1)..]}";
		if ( Texture.Load( DeadlockMounts.Path( $"panorama/images/{path}.vtex" ), false ) is { IsValid: true, IsError: false } texture )
			Portraits[heroName] = texture;
		return Portraits[heroName];
	}

	public void Draw( HudPainter hud, DeadlockHero hero, Vector2 viewport, float scale )
	{
		var camera = hero.Scene.Camera;
		if ( !camera.IsValid() || viewport.y <= 0 ) return;

		int team = DeadlockLaneRoutes.TeamFor( hero.GameObject );
		if ( team is not (2 or 3) ) return;

		var band = DeadlockHudLayout.Band( viewport );
		var origin = camera.WorldPosition;
		var forward = camera.WorldRotation.Forward;
		var rightward = camera.WorldRotation.Right;
		var upward = camera.WorldRotation.Up;
		float halfVertical = camera.FieldOfView * .5f * Degrees;
		float halfHorizontal = MathF.Atan( MathF.Tan( halfVertical ) * viewport.x / viewport.y );
		float reach = MathF.Min( viewport.x, viewport.y ) * .5f;

		heroes ??= new( hero.Scene );
		var others = heroes.Items;
		for ( var i = 0; i < others.Count; i++ )
		{
			var other = others[i];
			if ( !other.IsValid() || !other.Active || other == hero || other.KnockedOut || other.Data is null ) continue;
			int otherTeam = DeadlockLaneRoutes.TeamFor( other.GameObject );
			if ( otherTeam is not (2 or 3) || otherTeam == team ) continue;

			var to = other.WorldPosition + Vector3.Up * 40f - origin;
			float distance = to.Length;
			if ( distance <= 1f || distance > DeadlockHudStyle.IndicatorAppearLos ) continue;

			// In view: the entry would sit on top of the enemy's own overhead bar, so it stays away.
			float ahead = Vector3.Dot( to, forward );
			float across = Vector3.Dot( to, rightward );
			float climb = Vector3.Dot( to, upward );
			if ( ahead > 0f && MathF.Abs( MathF.Atan2( across, ahead ) ) < halfHorizontal * .92f &&
				MathF.Abs( MathF.Atan2( climb, ahead ) ) < halfVertical * .92f ) continue;

			if ( distance > DeadlockHudStyle.IndicatorAppear && !InSight( hero, other, origin ) ) continue;
			DeadlockHudStyle.IndicatorFade( distance, out float entryScale, out float alpha );
			if ( alpha <= 0f ) continue;

			// The bearing, 0 straight ahead and positive to the right, puts the entry on the ring round the
			// reticle; the clamps below keep its 120px plate inside the HUD band.
			float bearing = MathF.Atan2( across, ahead );
			var centre = new Vector2( viewport.x * .5f, viewport.y * .5f ) +
				new Vector2( MathF.Sin( bearing ), -MathF.Cos( bearing ) ) * reach;
			float size = DeadlockHudStyle.OffscreenSize * scale * entryScale;
			centre = new Vector2( Math.Clamp( centre.x, band.Left + size * .5f + 8 * scale, band.Right - size * .5f - 8 * scale ),
				Math.Clamp( centre.y, size * .5f + DeadlockHudStyle.ClipCellHeight * scale, viewport.y - size * .5f ) );

			Entry( hud, other, centre, bearing, scale * entryScale, alpha );
		}
	}

	static bool InSight( DeadlockHero hero, DeadlockHero other, Vector3 origin )
	{
		var eyes = hero.WorldPosition + Vector3.Up * (hero.StandingHeight * .6f);
		var chest = other.WorldPosition + Vector3.Up * 40f;
		var trace = hero.Scene.Trace.Ray( eyes, chest )
			.IgnoreGameObjectHierarchy( hero.GameObject )
			.WithoutTags( PassiveTags )
			.Run();
		return !trace.Hit || other.GameObject.IsDescendant( trace.GameObject ) ||
			(trace.EndPosition - chest).Length < 8f;
	}

	static readonly string[] PassiveTags = ["trigger", DeadlockHero.PassableTag];

	// .damage_offscreen: the plate, its arrow on the bearing's side, and #unit_info at its middle.
	static void Entry( HudPainter hud, DeadlockHero other, Vector2 centre, float bearing, float scale, float alpha )
	{
		float size = DeadlockHudStyle.OffscreenSize * scale;
		var plate = new Rect( centre - new Vector2( size ) * .5f, new Vector2( size ) );

		// The arrow: the sheet's chevron at the plate's edge, on the side the enemy lies.
		float reach = size * .5f;
		var tip = centre + new Vector2( MathF.Sin( bearing ), -MathF.Cos( bearing ) ) * reach;
		var away = new Vector2( MathF.Sin( bearing ), -MathF.Cos( bearing ) );
		var side = new Vector2( -away.y, away.x );
		float wing = 7 * scale;
		hud.DrawLine( tip, tip - away * wing * 1.6f + side * wing, 3 * scale, DeadlockHudStyle.Enemy.WithAlpha( alpha ), new Vector4( 1, 1, 1, 1 ) );
		hud.DrawLine( tip, tip - away * wing * 1.6f - side * wing, 3 * scale, DeadlockHudStyle.Enemy.WithAlpha( alpha ), new Vector4( 1, 1, 1, 1 ) );

		// #unit_info: 42x36 on its 3px border, the portrait at its left and the 6px health strip at its right.
		float border = 3 * scale;
		var info = new Rect( plate.Center - new Vector2( DeadlockHudStyle.OffscreenInfoWidth, DeadlockHudStyle.OffscreenInfoHeight ) * scale * .5f,
			new Vector2( DeadlockHudStyle.OffscreenInfoWidth, DeadlockHudStyle.OffscreenInfoHeight ) * scale );
		hud.DrawRect( info, DeadlockHudStyle.OffBlack.WithAlpha( .55f * alpha ) );
		hud.DrawRect( new Rect( info.Left, info.Top, info.Width, border ), DeadlockHudStyle.OffscreenBorder.WithAlpha( alpha ) );
		hud.DrawRect( new Rect( info.Left, info.Bottom - border, info.Width, border ), DeadlockHudStyle.OffscreenBorder.WithAlpha( alpha ) );
		hud.DrawRect( new Rect( info.Left, info.Top, border, info.Height ), DeadlockHudStyle.OffscreenBorder.WithAlpha( alpha ) );
		hud.DrawRect( new Rect( info.Right - border, info.Top, border, info.Height ), DeadlockHudStyle.OffscreenBorder.WithAlpha( alpha ) );

		float health = DeadlockHudStyle.OffscreenHealthWidth * scale;
		var portrait = new Rect( info.Left + border, info.Top + border, info.Width - border * 2 - health, info.Height - border * 2 );
		var icon = Portrait( other.Data.Name );
		if ( icon is not null ) hud.DrawTexture( icon, portrait, Color.White.WithAlpha( alpha ) );

		float fraction = other.MaxHealth > 0f ? Math.Clamp( other.Health / other.MaxHealth, 0f, 1f ) : 0f;
		var strip = new Rect( info.Right - border - health, info.Top + border, health, info.Height - border * 2 );
		hud.DrawRect( strip, DeadlockHudStyle.OffBlack.WithAlpha( .6f * alpha ) );
		if ( fraction > 0f )
			hud.DrawRect( new Rect( strip.Left, strip.Bottom - strip.Height * fraction, strip.Width, strip.Height * fraction ),
				DeadlockHudStyle.Enemy.WithAlpha( alpha ) );
	}
}

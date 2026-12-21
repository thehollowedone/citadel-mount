using System;
using System.Collections.Generic;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The pings as the HUD draws them: the wheel while mouse3 is held, and each raised call-out's marker in the
/// world for as long as the game keeps it.
/// </summary>
/// <remarks>
/// The wheel's numbers are <c>citadel_ui_radial_commswheel.vcss</c>'s: the radial panel is 1000px, its ring
/// runs from <c>RingInner: 0.095</c> to <c>RingOuter: 0.165</c> of that panel, the segments are 18,18,18 at
/// 0.8 with the hovered one offWhite, and the icons sit on the ring's middle. The marker's pop is
/// <c>map_ping_panel.vcss</c>' <c>ping-option-pop</c> keyframe — 0 at 60% scale, 1.15 at a tenth of the way in,
/// 1 until four fifths — stretched over the file's own <c>pingAnimationDuration: 4.5</c>. The marker's art is
/// the message's own <c>m_strIcon</c>, and its colour is the ping family's wash.
/// </remarks>
internal sealed class DeadlockPingHud
{
	// citadel_ui_radial_commswheel.vcss: @define RadialPanelSize 1000px, RingInner .095, RingOuter .165,
	// RingIconRadiusGap 22px. The panel is authored against a 1080-tall HUD like the rest of the chrome.
	private const float Panel = 1000f, RingInner = .095f, RingOuter = .165f, IconGap = 22f;
	private static readonly Color RingBack = new( 18f / 255f, 18f / 255f, 18f / 255f, .8f ); // RingBGColor

	// map_ping_panel.vcss: #option_icon 22x22, @define pingAnimationDuration 4.5.
	private const float MarkerIcon = 22f;

	private const int WedgeLines = 10;

	private readonly DeadlockSceneList<DeadlockHero> heroes;
	private readonly Dictionary<string, Texture> icons = [];

	internal DeadlockPingHud( Scene scene )
	{
		heroes = new( scene, .5f );
	}

	internal void DrawWheel( HudPainter hud, Vector2 viewport, IReadOnlyList<DeadlockPingTable.Message> ring,
		int selected, float open )
	{
		if ( ring.Count == 0 )
			return;

		float scale = viewport.y / 1080f;
		var centre = viewport * .5f;
		float inner = RingInner * Panel * scale;
		float outer = RingOuter * Panel * scale;
		// The panel fades its description in over .25s; the ring itself is up as soon as the press lands.
		float alpha = Math.Clamp( open / .25f, 0f, 1f );
		int count = ring.Count;

		for ( var i = 0; i < count; i++ )
		{
			if ( ring[i] is null ) continue;
			float from = -MathF.PI * .5f + i * MathF.PI * 2f / count - MathF.PI / count;
			float to = from + MathF.PI * 2f / count;
			Wedge( hud, centre, inner, outer, from, to, i == selected ? DeadlockHudStyle.OffWhite.WithAlpha( alpha ) : RingBack.WithAlpha( alpha ) );
		}

		float radius = (inner + outer) * .5f;
		for ( var i = 0; i < count; i++ )
		{
			var message = ring[i];
			if ( message is null ) continue;
			float angle = -MathF.PI * .5f + i * MathF.PI * 2f / count;
			var at = centre + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * radius;
			var icon = Icon( message.Icon );
			float size = (IconGap + MarkerIcon) * scale;
			var rect = new Rect( at - new Vector2( size ) * .5f, new Vector2( size ) );
			if ( icon is not null )
				hud.DrawTexture( icon, rect, DeadlockPingTable.Wash( message ).WithAlpha( alpha ) );
			else
				hud.DrawCircle( at, new Vector2( size * .5f ), DeadlockPingTable.Wash( message ).WithAlpha( alpha ) );
		}

		if ( selected >= 0 && selected < count && ring[selected] is { } chosen )
			hud.DrawText( new TextRendering.Scope( chosen.Label, DeadlockHudStyle.OffWhite.WithAlpha( alpha ),
				22 * scale, "Inter", 700 ), centre, TextFlag.Center );
	}

	/// <summary>
	/// One ring segment: the engine's HUD painter has no arc, so the band is a fan of radial strokes across
	/// the segment's span, each as wide as the arc it stands for.
	/// </summary>
	private static void Wedge( HudPainter hud, Vector2 centre, float inner, float outer, float from, float to, Color colour )
	{
		float span = (to - from) / WedgeLines;
		float width = MathF.Max( 1f, outer * span * 1.05f );
		for ( var i = 0; i <= WedgeLines; i++ )
		{
			float angle = from + i * span;
			var direction = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
			hud.DrawLine( centre + direction * inner, centre + direction * outer, width, colour, new Vector4( width * .5f ) );
		}
	}

	internal void DrawMarkers( HudPainter hud, CameraComponent camera, Vector2 viewport, IReadOnlyList<DeadlockPingRelay.Ping> pings )
	{
		if ( pings is null || pings.Count == 0 )
			return;

		float scale = viewport.y / 1080f;
		for ( var i = 0; i < pings.Count; i++ )
		{
			var ping = pings[i];
			var message = DeadlockPingTable.Find( ping.Message );
			if ( message is null || !DeadlockPingTable.ShowsMarker( message ) )
				continue;

			var anchor = Anchor( ping, message );

			float age = Time.Now - ping.At;
			if ( age < 0f || age > DeadlockPingRelay.Lifetime )
				continue;
			Pop( age / DeadlockPingRelay.Lifetime, out float grow, out float alpha );
			if ( alpha <= 0f )
				continue;

			var colour = DeadlockPingTable.Wash( message );
			var point = camera.PointToScreenNormal( anchor, out bool behind ) * viewport;
			if ( behind || point.x < 0 || point.y < 0 || point.x > viewport.x || point.y > viewport.y )
			{
				// The game's HUD ping indicator: a chevron on the screen's rim, on the ping's bearing.
				var to = anchor - camera.WorldPosition;
				float bearing = MathF.Atan2( Vector3.Dot( to, camera.WorldRotation.Right ), Vector3.Dot( to, camera.WorldRotation.Forward ) );
				var away = new Vector2( MathF.Sin( bearing ), -MathF.Cos( bearing ) );
				point = viewport * .5f + away * (MathF.Min( viewport.x, viewport.y ) * .5f);
				point = new Vector2( Math.Clamp( point.x, 16 * scale, viewport.x - 16 * scale ),
					Math.Clamp( point.y, 16 * scale, viewport.y - 16 * scale ) );
				Marker( hud, point, away, colour, message, grow * scale, alpha );
				continue;
			}

			Marker( hud, point, Vector2.Zero, colour, message, grow * scale, alpha );
		}
	}

	// "Going In", "Help", "Can Heal" and the rest of the sender's own call-outs mark the sender, not a point:
	// k_EPingMarkerInfo_ShowMarkerOnSender, found by the hero id the ping carries.
	private Vector3 Anchor( DeadlockPingRelay.Ping ping, DeadlockPingTable.Message message )
	{
		if ( !DeadlockPingTable.OnSender( message ) || ping.Sender == Guid.Empty )
			return ping.Point;

		foreach ( var hero in heroes.Items )
			if ( hero.IsValid() && hero.Active && hero.GameObject.Id == ping.Sender )
				return hero.EyePoint;
		return ping.Point;
	}

	private void Marker( HudPainter hud, Vector2 point, Vector2 facing, Color colour, DeadlockPingTable.Message message,
		float scale, float alpha )
	{
		float size = MarkerIcon * scale;
		if ( facing.LengthSquared > 0f )
		{
			float wing = 6 * scale;
			var side = new Vector2( -facing.y, facing.x );
			var tip = point + facing * size * .75f;
			hud.DrawLine( tip, tip - facing * wing * 1.8f + side * wing, 3 * scale, colour.WithAlpha( alpha ), new Vector4( 1 ) );
			hud.DrawLine( tip, tip - facing * wing * 1.8f - side * wing, 3 * scale, colour.WithAlpha( alpha ), new Vector4( 1 ) );
		}

		var icon = Icon( message.Icon );
		if ( icon is not null )
			hud.DrawTexture( icon, new Rect( point - new Vector2( size ) * .5f, new Vector2( size ) ), colour.WithAlpha( alpha ) );
		else
			hud.DrawCircle( point, new Vector2( size ), colour.WithAlpha( alpha ) );

		hud.DrawText( new TextRendering.Scope( message.Label, DeadlockHudStyle.OffWhite.WithAlpha( alpha ),
			12 * scale, "Inter", 700 ), point + new Vector2( 0, size * .5f + 8 * scale ), TextFlag.Center );
	}

	// ping-option-pop: 0 at .6 scale, 1.15 at 10% in, 1.0 from 20% to 80%, faded out by the end.
	private static void Pop( float t, out float grow, out float alpha )
	{
		if ( t < .1f )
		{
			grow = MathX.Lerp( .6f, 1.15f, t / .1f );
			alpha = t / .1f;
		}
		else if ( t < .2f )
		{
			grow = MathX.Lerp( 1.15f, 1f, (t - .1f) / .1f );
			alpha = 1f;
		}
		else if ( t < .8f )
		{
			grow = 1f;
			alpha = 1f;
		}
		else
		{
			grow = 1f;
			alpha = 1f - (t - .8f) / .2f;
		}
	}

	private Texture Icon( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return null;
		if ( icons.TryGetValue( path, out var cached ) )
			return cached;

		var texture = Texture.Load( DeadlockMounts.Path( path ), false );
		icons[path] = texture is { IsValid: true, IsError: false } ? texture : null;
		return icons[path];
	}
}

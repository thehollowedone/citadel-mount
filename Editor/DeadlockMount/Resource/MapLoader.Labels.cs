using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// point_clientui_world_panel, the in-world signs. Every panel the shipped maps author uses the
	/// hideout_in_world_label layout, one per css class the label stylesheet defines (dl_hideout's nine, plus the
	/// practice map's trip back to the hideout), so the other hideout layouts never arrive as entities: the ranked
	/// board is an info_offscreen_panorama_texture, which renders a native Panorama panel into a render attribute
	/// its target models read — s&amp;box has no Panorama to draw it with, so it stays unset — and the release-vote
	/// status is spawned by the vote these matches don't run.
	/// </summary>
	private static void BuildHideoutLabels( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		foreach ( var (panel, anchor) in entities )
		{
			if ( panel.Classname != "point_clientui_world_panel" ||
				panel.GetString( "dialog_layout_name" ) != "file://{resources}/layout/hideout/hideout_in_world_label.xml" ) continue;

			var style = panel.GetString( "css_class" );
			if ( style == "seasonal" )
			{
				// The tree owns the live gift count and the caption's lifetime.
				foreach ( var (_, owner) in entities )
					if ( owner.GetComponent<DeadlockHolidayTree>() is { } tree ) tree.LabelAnchor = anchor;
				continue;
			}
			var caption = style switch
			{
				"hideoutLabel play" => "Play",
				"hideoutLabel learn" => "Learn",
				"hideoutLabel watch" => "Watch",
				"hideoutLabel news" => "News",
				"hideoutLabel ranked" => "Ranked",
				"hideoutLabel voiceacting" => "Voice Acting",
				"hideoutLabel shop" => "Shop",
				"hideoutLabel tpSandbox" => "Training",
				"hideoutLabel tpHideout" => "Hideout",
				_ => null
			};
			if ( caption == null ) continue;

			var sign = new GameObject( anchor, true, "Hideout sign" );
			sign.NetworkMode = NetworkMode.Never;
			// Panel yaw follows the horizontal text axis. TextRenderer faces along -X.
			sign.WorldRotation = Rotation.FromYaw( anchor.WorldRotation.Yaw() + 90f );
			var text = sign.Components.Create<TextRenderer>();
			text.Billboard = panel.GetInt( "orientation" ) switch
			{
				2 => TextRenderer.BillboardMode.Always,
				1 => TextRenderer.BillboardMode.YOnly,
				_ => TextRenderer.BillboardMode.None
			};
			bool play = style == "hideoutLabel play";
			var tint = play ? new Color( .34f, 1f, .39f ) : new Color( 1f, .93f, .73f );
			// Keep the type resolution constant and fit long captions to their panel.
			float size = Math.Min( play ? 18 : 13, Math.Min( panel.GetFloat( "height" ) * .8f,
				panel.GetFloat( "width" ) / (.6f * caption.Length) ) );
			// Place the Play line against the upper edge of its tall world panel.
			// Move the caption only. The interaction anchor and other panels stay put.
			if ( play ) sign.WorldPosition = anchor.WorldPosition + Vector3.Up * Math.Max( 0, (panel.GetFloat( "height" ) - size) * .5f );
			sign.LocalScale = Vector3.One * (size / 64f);
			text.TextScope = new TextRendering.Scope( caption, tint, 64, "Inter", 800 );
		}
	}
}

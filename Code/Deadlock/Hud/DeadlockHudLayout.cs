using System;

namespace Deadlock;

/// <summary>
/// The hero HUD's geometry, read out of citadel's panorama stylesheets (hud, hud_health,
/// hud_health_container, hud_shields, citadel_hud_player_level, hud_abilities, hud_ability_icon,
/// citadel_hud_ability_button, hud_gold_and_ap_container, hud_objective_health,
/// hud_team_objective_health). Every number here is a stylesheet number in game CSS px, and the screen
/// rects multiply them by the stylesheet's own ui-scale — <see cref="DeadlockHudStyle.ChromeScale"/> for
/// the cluster, its 90% share for the ability row, 100% for the souls counter — never by a resolution
/// factor: Panorama lays the HUD out in fixed pixels, so it is the same size at 720p and at 4K. What moves
/// with the viewport is only the aspect's margin-right and the 1920-wide band the odd aspects anchor to.
/// </summary>
internal static class DeadlockHudLayout
{
	// #health_and_abilities_container: 250x380, vertical-align bottom, margin-bottom 20,
	// horizontal-align center with margin-right 1290 (16:9), ui-scale 120%. A centered Panorama panel
	// offsets by half its margin, which puts the cluster's centre at 960 - 645 = 315 on a 1920
	// viewport, and the container covers x 165..465 at its 1.2 scale.
	const float ClusterWidth = 250, ClusterHeight = 380, ClusterBottom = 20;
	// .AspectRatio16x10 and .AspectRatio21x9 swap the cluster's margin-right.
	const float MarginRight16x9 = 1290, MarginRight21x9 = 1210, MarginRight16x10 = 1030;

	// #gold_and_ap_container: 400 wide, vertical-align bottom, margin-left 20, margin-bottom 140,
	// ui-scale 100%. #hudGoldContainer: margin-left 68, margin-bottom 8, flow-children down.
	// #hudCurGoldIcon 20x36 margin 3; #hudGoldLabel 14px uppercase, margin-left 5, margin-bottom 5.
	const float SoulsLeft = 20, SoulsIndent = 68, SoulsBottom = 140, SoulsRowBottom = 8;
	const float GlyphWidth = 20, GlyphHeight = 36, GlyphMargin = 3;
	const float LabelHeight = 18, LabelMargin = 5, LabelIndent = 5;

	/// <summary>The fixed chrome's scale, which is the game's own ui-scale rule.</summary>
	public static float Scale( Vector2 viewport ) => DeadlockHudStyle.ChromeScale( viewport );

	/// <summary>
	/// .clamp_width: the 1920-wide band the gameplay HUD is laid out in. On an ultrawide viewport the
	/// screen-edge chrome anchors to this band's edges, not the screen's, the way .AspectRatio21x9
	/// collapses the game's HUD toward the middle of the display.
	/// </summary>
	public static Rect Band( Vector2 viewport )
	{
		float width = MathF.Min( viewport.x, DeadlockHudStyle.HudClampWidth );
		return new Rect( (viewport.x - width) * .5f, 0, width, viewport.y );
	}

	/// <summary>The cluster's margin-right: the aspect selects it, 16:10 and 21:9 pull it in.</summary>
	public static float ClusterMargin( Vector2 viewport )
	{
		float aspect = viewport.y > 0 ? viewport.x / viewport.y : 16f / 9f;
		if ( aspect >= 2.3f ) return MarginRight21x9;
		if ( aspect <= 1.62f ) return MarginRight16x10;
		return MarginRight16x9;
	}

	/// <summary>The health/stamina/ability container on screen.</summary>
	public static Rect Cluster( Vector2 viewport, float scale )
	{
		var band = Band( viewport );
		float root = DeadlockHudStyle.RootScale( viewport );
		float width = ClusterWidth * scale, height = ClusterHeight * scale;
		float center = band.Left + band.Width * .5f - ClusterMargin( viewport ) * root * .5f;
		float bottom = viewport.y - ClusterBottom * root;
		return new Rect( center - width * .5f, bottom - height, width, height );
	}

	/// <summary>.bars_container on screen: the rotated bar box, before the -20 degree turn.</summary>
	public static Rect Bars( Vector2 viewport, float scale )
	{
		var cluster = Cluster( viewport, scale );
		float left = ClusterWidth - DeadlockHudStyle.VitalsWidth - DeadlockHudStyle.VitalsRight;
		return new Rect( cluster.Left + left * scale, cluster.Top + DeadlockHudStyle.VitalsTop * scale,
			DeadlockHudStyle.VitalsWidth * scale, DeadlockHudStyle.VitalsHeight * scale );
	}

	/// <summary>The bar box's centre in its own CSS px, the point the turn keeps fixed.</summary>
	public static Vector2 BarsCentre => new( DeadlockHudStyle.VitalsWidth * .5f, DeadlockHudStyle.VitalsHeight * .5f );

	static readonly float CosAngle = MathF.Cos( -DeadlockHudStyle.VitalsRotation * MathF.PI / 180 );
	static readonly float SinAngle = MathF.Sin( -DeadlockHudStyle.VitalsRotation * MathF.PI / 180 );

	/// <summary>The rotated bar box's axis-aligned size, which is exactly the plate texture's size.</summary>
	public static Vector2 VitalsSize => new(
		DeadlockHudStyle.VitalsWidth * CosAngle + DeadlockHudStyle.VitalsHeight * SinAngle,
		DeadlockHudStyle.VitalsWidth * SinAngle + DeadlockHudStyle.VitalsHeight * CosAngle );

	/// <summary>The vitals plate on screen, centred on the bar box with the turn folded into its pixels.</summary>
	public static Rect Vitals( Vector2 viewport, float scale )
	{
		var bars = Bars( viewport, scale );
		var size = VitalsSize * scale;
		return new Rect( bars.Center - size * .5f, size );
	}

	/// <summary>
	/// The bar box's four corners inside the plate, in CSS px from the plate's top-left. The plate is
	/// painted turned about its own centre, so every corner has to land inside <see cref="VitalsSize"/>;
	/// a turn about any other point pushes part of the bar outside the texture and clips it.
	/// </summary>
	public static Vector2[] VitalsCorners()
	{
		var size = VitalsSize;
		var centre = size * .5f;
		var box = BarsCentre;
		Vector2 Turn( Vector2 corner )
		{
			var d = corner - box;
			return centre + new Vector2( d.x * CosAngle + d.y * SinAngle, d.y * CosAngle - d.x * SinAngle );
		}
		return [Turn( new Vector2( 0, 0 ) ), Turn( new Vector2( DeadlockHudStyle.VitalsWidth, 0 ) ),
			Turn( new Vector2( DeadlockHudStyle.VitalsWidth, DeadlockHudStyle.VitalsHeight ) ),
			Turn( new Vector2( 0, DeadlockHudStyle.VitalsHeight ) )];
	}

	/// <summary>What a stylesheet pixel inside the ability row is worth: #hud_signature's 90% share.</summary>
	public static float PlateScale( float scale ) => scale * DeadlockHudStyle.AbilityScale;

	/// <summary>The pitch between two plates: .button_container's 120px less its -5px margins.</summary>
	public static float PlatePitch( float scale ) => DeadlockHudStyle.AbilityPitch * PlateScale( scale );

	/// <summary>
	/// One ability plate on screen. #hud_signature is horizontally centered on the cluster and
	/// bottom-aligned in it, so the row's centre is the cluster's centre, not the screen's, and its
	/// bottom rides .hud_abilities' 10px margin above the cluster's.
	/// </summary>
	public static Rect Plate( Vector2 viewport, float scale, int slot )
	{
		var cluster = Cluster( viewport, scale );
		float row = PlateScale( scale );
		float width = DeadlockHudStyle.AbilityPlate * row;
		float rowWidth = DeadlockHudStyle.AbilityPitch * 4 * row;
		float bottom = cluster.Bottom - 10 * scale;
		float raise = slot is 1 or 2 ? DeadlockHudStyle.AbilityRaise * row : 0;
		return new Rect( cluster.Center.x - rowWidth * .5f + slot * PlatePitch( scale ), bottom - width - raise, width, width );
	}

	/// <summary>The ability icon's box inside a plate.</summary>
	public static Rect PlateIcon( Rect plate, float scale )
	{
		float row = PlateScale( scale );
		var size = new Vector2( DeadlockHudStyle.AbilityIcon, DeadlockHudStyle.AbilityIcon ) * row;
		return new Rect( plate.Center - size * .5f, size );
	}

	/// <summary>
	/// One rank pip above a plate: #ReadOnlyPipsContainer stacks 12x3 bars up from 3 above the plate's top
	/// edge, a rank per bar with the first rank lowest.
	/// </summary>
	public static Rect PlatePip( Rect plate, float scale, int rank )
	{
		float row = PlateScale( scale );
		float width = DeadlockHudStyle.AbilityPipWidth * row;
		float height = DeadlockHudStyle.AbilityPipHeight * row;
		float step = (DeadlockHudStyle.AbilityPipHeight + DeadlockHudStyle.AbilityPipGap * 2) * row;
		float bottom = plate.Top - DeadlockHudStyle.AbilityPipBottom * row - rank * step;
		return new Rect( plate.Center.x - width * .5f, bottom - height, width, height );
	}

	/// <summary>
	/// A repeat's button hint under a plate, on the bottom side the entries give their hints: the plate's own
	/// key pill, the same 5px inset the key pill keeps from the plate's bottom edge below it.
	/// </summary>
	public static Rect PlateHint( Rect plate, float scale, float width )
	{
		float row = PlateScale( scale );
		float height = DeadlockHudStyle.AbilityKeyHeight * row;
		float top = plate.Bottom + DeadlockHudStyle.AbilityKeyBottom * row;
		return new Rect( plate.Center.x - width * .5f, top, width, height );
	}

	/// <summary>
	/// The jar's pool bar: hud_ability_resource's .resource_container at the ability row's own 90% share,
	/// centred over the row and clear of the rank pips that stack above the plates.
	/// </summary>
	public static Rect PoolBar( Vector2 viewport, float scale )
	{
		float row = PlateScale( scale );
		var plate = Plate( viewport, scale, 0 );
		float width = DeadlockHudStyle.PoolWidth * row, height = DeadlockHudStyle.PoolHeight * row;
		// #ReadOnlyPipsContainer: four 3px pips with a 1px gap above and below each, from 3 above the plate.
		float step = (DeadlockHudStyle.AbilityPipHeight + DeadlockHudStyle.AbilityPipGap * 2) * row;
		float pips = DeadlockHudStyle.AbilityPipBottom * row + step * 4;
		float bottom = plate.Top - pips - DeadlockHudStyle.PoolGap * row;
		// The row's centre is between slots 2 and 3, 1.5 pitches right of the first plate's centre.
		return new Rect( plate.Center.x + PlatePitch( scale ) * 1.5f - width * .5f, bottom - height, width, height );
	}

	/// <summary>
	/// The souls counter's scale. #hudCurGoldIcon is styled at the stylesheet's 100%, so it takes only
	/// the HUD root's resolution factor, not the cluster's 120%.
	/// </summary>
	public static float SoulsScale( Vector2 viewport ) => DeadlockHudStyle.RootScale( viewport );

	/// <summary>#hudCurGoldIcon's row: the glyph and the 32px number, 8 above the container's bottom.</summary>
	public static Rect SoulsRow( Vector2 viewport )
	{
		float scale = SoulsScale( viewport );
		float bottom = viewport.y - (SoulsBottom + SoulsRowBottom + LabelHeight + LabelMargin) * scale;
		return new Rect( (SoulsLeft + SoulsIndent) * scale, bottom - (GlyphHeight + GlyphMargin * 2) * scale,
			240 * scale, (GlyphHeight + GlyphMargin * 2) * scale );
	}

	/// <summary>#hudCurGoldIcon: the 20x36 shard glyph, margin 3 inside its row.</summary>
	public static Rect SoulsGlyph( Vector2 viewport )
	{
		var row = SoulsRow( viewport );
		float scale = SoulsScale( viewport );
		return new Rect( row.Left + GlyphMargin * scale, row.Top + GlyphMargin * scale, GlyphWidth * scale, GlyphHeight * scale );
	}

	/// <summary>.CurrencyLabel: the 32px bold number to the right of the glyph.</summary>
	public static Rect SoulsNumber( Vector2 viewport )
	{
		var glyph = SoulsGlyph( viewport );
		float scale = SoulsScale( viewport );
		return new Rect( glyph.Right + GlyphMargin * scale, SoulsRow( viewport ).Top, 240 * scale, SoulsRow( viewport ).Height );
	}

	/// <summary>
	/// The cast bar's plate: #hud_castbars' 550 wide, centred on the HUD band, standing just above the
	/// ability row. The stylesheet anchors it only horizontally — the C++ places the row — so the mount
	/// keeps it a 12px gap over the row's plates.
	/// </summary>
	public static Rect CastBar( Vector2 viewport, float scale )
	{
		var band = Band( viewport );
		float root = DeadlockHudStyle.RootScale( viewport );
		float width = DeadlockHudStyle.CastBarWidth * root;
		float height = DeadlockHudStyle.CastBarHeight * root;
		float bottom = Plate( viewport, scale, 0 ).Top - 12 * scale;
		return new Rect( band.Left + (band.Width - width) * .5f, bottom - height, width, height );
	}

	/// <summary>
	/// A point in the vitals box's own CSS pixels on screen. The box is drawn turned -20 degrees about
	/// the plate's centre, so anything placed inside it — the shield rings — maps through that turn.
	/// </summary>
	public static Vector2 OnScreen( Vector2 viewport, float scale, Vector2 boxPoint )
	{
		var plate = Vitals( viewport, scale );
		var d = boxPoint - BarsCentre;
		return plate.Center + new Vector2( d.x * CosAngle + d.y * SinAngle, d.y * CosAngle - d.x * SinAngle ) * scale;
	}

	/// <summary>#hudGoldLabel: the 14px uppercase caption under the number, margin-bottom 5.</summary>
	public static Rect SoulsLabel( Vector2 viewport )
	{
		float scale = SoulsScale( viewport );
		float bottom = viewport.y - (SoulsBottom + SoulsRowBottom + LabelMargin) * scale;
		return new Rect( (SoulsLeft + SoulsIndent + LabelIndent) * scale, bottom - LabelHeight * scale, 120 * scale, LabelHeight * scale );
	}

	/// <summary>
	/// The spirit jar (#PlayerLevelContainer's CitadelPlayerLevel): 60x60, right-aligned in the souls
	/// container's 200-wide column and sitting directly above the souls row, since the level container
	/// is the flow's first child and the glyph row the second. It shares the counter's 100% scale.
	/// </summary>
	public static Rect LevelJar( Vector2 viewport )
	{
		float scale = SoulsScale( viewport );
		float size = DeadlockHudStyle.PlayerLevelSize * scale;
		float left = (SoulsLeft + DeadlockHudStyle.PlayerLevelColumn) * scale - size;
		return new Rect( left, SoulsRow( viewport ).Top - size, size, size );
	}

	/// <summary>#LevelAmount: 38 down from the jar's top and 35 in from the column's right edge.</summary>
	public static Rect LevelAmount( Vector2 viewport )
	{
		float scale = SoulsScale( viewport );
		var jar = LevelJar( viewport );
		float right = (SoulsLeft + DeadlockHudStyle.PlayerLevelColumn - DeadlockHudStyle.LevelAmountRight) * scale;
		float width = (DeadlockHudStyle.LevelIconWidth + 60) * scale;
		return new Rect( right - width, jar.Top + DeadlockHudStyle.LevelAmountTop * scale, width, DeadlockHudStyle.LevelIconHeight * scale );
	}

	/// <summary>
	/// The vitals plate's rect for the shields: CitadelHudShieldsContainer lives inside the same
	/// rotated .bars_container, so its pixels are painted with the vitals plate's turn.
	/// </summary>
	public static Rect Shields( Vector2 viewport, float scale ) => Vitals( viewport, scale );

	// CitadelHudShieldsContainer in the vitals box's own CSS pixels: 70x120, horizontal-align right and
	// margin-top 175 inside the 135x310 box.
	public static Rect ShieldBox() => new( DeadlockHudStyle.VitalsWidth - DeadlockHudStyle.ShieldsWidth,
		DeadlockHudStyle.ShieldsTop, DeadlockHudStyle.ShieldsWidth, DeadlockHudStyle.ShieldsHeight );

	/// <summary>
	/// The bullet ring's rect in the bar box, and the tech ring's: right-aligned with a 20px margin when
	/// it stands alone, or 45 below the bullet ring with no margin when both are up
	/// (.HasBulletShield #TechShieldContainer). Ring coordinates are point-sizes because
	/// .RadialClipProgress is a square with a radius at half its size.
	/// </summary>
	public static Rect ShieldRing( bool tech, bool both )
	{
		float diameter = DeadlockHudStyle.ShieldRingDiameter;
		float right = DeadlockHudStyle.VitalsWidth;
		if ( !tech ) return new Rect( right - DeadlockHudStyle.ShieldsWidth, DeadlockHudStyle.ShieldsTop, diameter, diameter );
		if ( both )
			return new Rect( right - diameter, DeadlockHudStyle.ShieldsTop + diameter, diameter, diameter );
		return new Rect( right - DeadlockHudStyle.ShieldTechMargin - diameter, DeadlockHudStyle.ShieldsTop, diameter, diameter );
	}

	/// <summary>
	/// The objective panel the game floats at the top of the screen (hud_objective_health.vcss): a
	/// walker's 400x75, a patron's 700x100, centred on the HUD band. The panel's own margin sits under
	/// #player_teams_container's 100 and its .team_container's 20, so a walker starts 160 from the top
	/// and a patron 140 — hud_team_objective_health.vcss' own nesting.
	/// </summary>
	public static Rect Objective( Vector2 viewport, bool titan )
	{
		var band = Band( viewport );
		float root = DeadlockHudStyle.RootScale( viewport );
		float width = (titan ? DeadlockHudStyle.ObjectiveTitanWidth : DeadlockHudStyle.ObjectiveTier2Width) * root;
		float height = (titan ? DeadlockHudStyle.ObjectiveTitanHeight : DeadlockHudStyle.ObjectiveHeight) * root;
		float top = (DeadlockHudStyle.ObjectiveTeamsTop + DeadlockHudStyle.ObjectiveTeamGap +
			(titan ? DeadlockHudStyle.ObjectiveTitanTop : DeadlockHudStyle.ObjectiveTier2Top)) * root;
		return new Rect( band.Left + (band.Width - width) * .5f, top, width, height );
	}
}

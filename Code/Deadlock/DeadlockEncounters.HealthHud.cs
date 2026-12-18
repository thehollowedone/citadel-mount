using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	readonly record struct HealthTag( GameObject Actor, Vector3 Aim, Vector3 Top, Vector2 Point, string Name,
		int Team, float Health, float Maximum, float DistanceSquared, int Reward, string Role, int Bounty );
	readonly List<HealthTag> healthTags = new();
	// MapLoader builds a temporary scene. Only serialized properties reach the playing scene.
	[Property] public Dictionary<string, bool> UnitVisibility { get; set; } = new();
	[Property] public Dictionary<string, float> UnitSizes { get; set; } = new();
	[Property] public Dictionary<string, string> CampIcons { get; set; } = new();
	[Property] public int LargeHealthThreshold { get; set; } = int.MaxValue;
	[Property] public Color EnemyNameColor { get; set; } = new( .902f, .098f, .098f );
	readonly Dictionary<string, Texture> campTextures = new();

	static string StructureRole( string classname ) => classname switch
	{
		"info_super_trooper_spawn" => "boss_tier1",
		"npc_boss_tier2" => "boss_tier2",
		"destroyable_building" => "building",
		// Base guards, sentries and objectives with separate panels have no overhead bar.
		_ => null
	};

	readonly record struct BarStyle( float Scale, bool Named, float Font, bool Visible,
		float Width, float Height, float InsetX, float InsetY, float FillWidth, float FillHeight,
		float MajorWidth, float MinorWidth, float MinorHeight );
	readonly Dictionary<string, BarStyle> barStyles = new();
	BarStyle StyleFor( string role )
	{
		if ( barStyles.TryGetValue( role, out var style ) ) return style;
		string selector = "." + role;
		string label = role.StartsWith( "neutral_", StringComparison.Ordinal ) ? ".team_neutral #name" : selector + " #name";
		var scale = UnitSizes.GetValueOrDefault( selector + " #UnitStatus:ui-scale", 100f ) / 100f;
		var named = UnitVisibility.GetValueOrDefault( label, UnitVisibility.GetValueOrDefault( "#name", role != "trooper" ) );
		var font = UnitSizes.GetValueOrDefault( label + ":font-size", UnitSizes.GetValueOrDefault( "#name:font-size", 14f ) );
		float Size( string key, float fallback ) => UnitSizes.GetValueOrDefault( key, fallback );
		float TickWidth( string key ) => Size( selector + " " + key, Size( key, 2 ) );
		float width = Math.Max( 1, Size( ".UnitHealthbarContainer:width", 79 ) );
		float height = Math.Max( 1, Size( ".UnitHealthbarContainer:height", 18 ) );
		float x = Math.Clamp( Size( "#UnitHealthbarInner:margin-left", 6 ), 0, width - 1 );
		float y = Math.Clamp( Size( "#UnitHealthbarInner:margin-top", 3.5f ), 0, height - 1 );
		float fillWidth = Math.Clamp( Size( "#UnitHealthbarInner:width", 69 ), 1, width - x );
		float fillHeight = Math.Clamp( Size( "#UnitHealthbarInner:height", 12 ), 1, height - y );
		return barStyles[role] = new( scale, named, font, UnitVisibility.GetValueOrDefault( selector + " #UnitStatus", true ),
			width, height, x, y, fillWidth, fillHeight,
			TickWidth( "#UnitHealthbarLines .line_large.line_large:width" ),
			TickWidth( "#UnitHealthbarLines .line_large.line_small:width" ),
			Math.Min( fillHeight, Size( "#UnitHealthbarLines .line_large.line_small:height", 8 ) ) );
	}

	int DrawNpcHealth( CameraComponent camera, Vector2 viewport )
	{
		healthTags.Clear();
		if ( GetComponent<DeadlockStore>()?.CoversHud == true ) return 0;
		var eye = camera.WorldPosition;
		var scale = Math.Clamp( viewport.y / 1080f, .8f, 2f );
		void Add( Component actor, ModelRenderer body, string name, int team, float health, float maximum, string role, int reward = 0 )
		{
			if ( !actor.Active || !body.IsValid() || !body.Active || body.Model is null ||
				!(health > 0 && maximum > 0) || (reward == 0 && !StyleFor( role ).Visible) ) return;
			var bounds = body.Model.Bounds;
			var aim = body.WorldTransform.PointToWorld( bounds.Center );
			var distance = eye.DistanceSquared( aim );
			if ( distance > (reward > 0 ? 850 * 850 : 2400 * 2400) ) return;
			var top = aim + Vector3.Up * (bounds.Size.z * body.WorldScale.z * .5f + 7);
			if ( body.SceneObject is { } obj && obj.Bounds.Size.z > 0 && actor is BaseNpc or DeadlockSacrifice )
				top = aim.WithZ( obj.Bounds.Maxs.z + 7 );
			var point = camera.PointToScreenNormal( top, out var behind ) * viewport;
			if ( behind || point.x < 0 || point.x > viewport.x || point.y < 0 || point.y > viewport.y ) return;
			healthTags.Add( new( actor.GameObject, aim, top, point, name, team, health, maximum, distance, reward, role,
				actor is MountedPlantNpc creature ? creature.CampBounty : 0 ) );
		}

		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc is not (DeadlockTrainee or MountedLaneTrooper or MountedPlantNpc) &&
				!npc.GetComponent<MountedTrooperAnimator>().IsValid() ) continue;
			int side = npc is MountedLaneTrooper lane ? lane.EffectiveTeam :
				npc is MountedPlantNpc ? 0 : npc.Faction == Factions.Ally ? 2 : npc.Faction == Factions.Enemy ? 3 : 0;
			var role = npc switch
			{
				DeadlockTrainee => "player",
				MountedPlantNpc plant => plant.CampTier ?? MountedPlantNpc.TierFor( plant.Profile?.Key ),
				_ => "trooper"
			};
			Add( npc, npc.Renderer, npc.DisplayName, side, npc.Health, npc.MaxHealth, role );
		}
		foreach ( var target in Scene.GetAllComponents<DeadlockPracticeTarget>() )
		{
			if ( target.Sacrifice is { Active: true, Closed: false, Hidden: false } machine )
			{
				int baseValue = Math.Clamp( machine.Reward, 0, 10000 );
				int remaining = machine.Hits >= 7 ? baseValue / 2 : baseValue - baseValue * machine.Hits / 7;
				if ( remaining > 0 ) Add( machine, target.Body, "Sinner’s Sacrifice", 0, 1, 1, "reward", remaining );
				continue;
			}
			var entity = target.GetComponent<DeadlockEntity>();
			if ( !entity.IsValid() ) continue;
			var role = StructureRole( entity.Classname );
			if ( role is null ) continue;
			string name = role switch { "boss_tier1" => "Guardian", "boss_tier2" => "Walker", _ => "Shrine" };
			int.TryParse( entity.Get( "teamnumber" ), out var team );
			Add( target, target.Body, name, team,
				(target.PhaseTwo ? target.TotalHealth : target.Capacity) - target.DamageTaken,
				target.PhaseTwo ? target.PhaseTwoHealth : target.Capacity, role );
		}

		return DrawVisibleTags( camera, scale );
	}

	int DrawVisibleTags( CameraComponent camera, float scale )
	{
		if ( healthTags.Count == 0 ) return 0;
		var eye = camera.WorldPosition;
		healthTags.Sort( static ( a, b ) => a.DistanceSquared.CompareTo( b.DistanceSquared ) );
		// A blocked center costs one sightline. Spend the spare check on the next candidate.
		const int limit = 24;
		int sightlines = limit * 2;
		int drawn = 0;
		for ( int i = 0; i < healthTags.Count && drawn < limit && sightlines >= 2; ++i )
		{
			var tag = healthTags[i];
			--sightlines;
			if ( Blocked( tag.Actor, tag.Aim ) ) continue;
			--sightlines;
			if ( Blocked( tag.Actor, tag.Top ) ) continue;
			if ( i != drawn ) healthTags[drawn] = tag;
			++drawn;
		}
		if ( drawn == 0 ) return 0;
		// Paint the nearest label last so a distant bar cannot cover it.
		int viewer = DeadlockSouls.ViewerTeam( Scene, Scene.GetSystem<DeadlockSoulLedger>() ) == 3 ? 3 : 2;
		for ( int i = drawn - 1; i >= 0; --i )
			PaintHealth( camera, healthTags[i], viewer, scale );
		return drawn;

		bool Blocked( GameObject actor, Vector3 point )
		{
			var ray = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( actor ).WithoutTags( "trigger" );
			var hit = ray.Run();
			// Only exempt the body containing the camera. In third person the
			// same body can obscure the nameplate even when the NPC is visible.
			if ( hit.StartedSolid && hit.GameObject.IsValid() )
			{
				var pawn = hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject
					?? hit.GameObject.GetComponentInParent<DeadlockHero>()?.GameObject;
				if ( pawn.IsValid() || hit.GameObject.Tags.Has( "player" ) )
					hit = ray.IgnoreGameObjectHierarchy( pawn ?? hit.GameObject ).Run();
			}
			return hit.Hit || hit.StartedSolid;
		}
	}

	void PaintHealth( CameraComponent camera, HealthTag tag, int viewer, float scale )
	{
		var ink = new Color( .065f, .04f, .035f, .96f );
		bool enemy = tag.Team == 5 - viewer;
		var fill = tag.Team == viewer ? new Color( 1, .937f, .843f ) :
			enemy ? new Color( .902f, .098f, .098f ) : new Color( 0, .49f, .49f );
		var tick = enemy ? new Color( .314f, .008f, .008f, .6f ) : new Color( .016f, .145f, .09f, .8f );
		void Box( float x, float y, float width, float height, Color color, float radius = 0 )
			=> camera.Hud.DrawRect( new Rect( tag.Point + new Vector2( x, y ) * scale,
				new Vector2( width, height ) * scale ), color, new Vector4( radius * scale ) );
		if ( tag.Reward > 0 )
		{
			Box( -37, -54, 74, 27, ink, 7 );
			camera.Hud.DrawText( new TextRendering.Scope( "$ " + tag.Reward, new Color( .47f, 1f, .79f ), 19 * scale, "Inter", 850 ),
				tag.Point + new Vector2( 0, -41 * scale ), TextFlag.Center );
			void Title( int x, int y, Color color ) => camera.Hud.DrawText(
				new TextRendering.Scope( tag.Name, color, 17 * scale, "Inter", 800 ),
				tag.Point + new Vector2( x, y - 12 ) * scale, TextFlag.Center );
			Title( -1, -1, ink );
			Title( 1, -1, ink );
			Title( -1, 1, ink );
			Title( 1, 1, ink );
			Title( 0, 0, new Color( .76f, .91f, .69f ) );
			return;
		}
		var style = StyleFor( tag.Role );
		var ticks = tag.Maximum >= LargeHealthThreshold ? StyleFor( "health_total_lg" ) : style;
		scale *= style.Scale;
		float barHeight = style.Height;
		float left = -style.Width / 2;
		float start = left + style.InsetX;
		float top = style.InsetY - barHeight;
		float amount = style.FillWidth * Math.Clamp( tag.Health / tag.Maximum, 0, 1 );
		Box( left, -barHeight, style.Width, barHeight, ink, 2 );
		Box( start, top, amount, style.FillHeight, fill );
		int step = tag.Maximum > 5000 ? 1000 : tag.Maximum > 1500 ? 500 : 100;
		for ( int i = 1; i <= 24 && i * step < tag.Health; ++i )
		{
			float offset = style.FillWidth * (i * step / tag.Maximum);
			if ( offset >= amount ) break;
			bool major = i % 5 == 0;
			float height = major ? style.FillHeight : style.MinorHeight;
			float thickness = Math.Min( amount - offset, major ? ticks.MajorWidth : ticks.MinorWidth );
			Box( start + offset, top + style.FillHeight - height, thickness, height, tick );
		}
		if ( tag.Role == "player" )
		{
			Box( left - 24, -20, 25, 22, ink, 11 );
			Box( left - 19, -14, 15, 10, fill, 5 );
			Box( left - 15, -12.5f, 7, 7, ink, 3.5f );
		}
		if ( tag.Bounty > 0 && UnitVisibility.GetValueOrDefault( ".team_neutral #NeutralBounty" ) )
		{
			float factor = UnitSizes.GetValueOrDefault( "#NeutralBounty:ui-scale", 70f ) * .01f;
			float size = UnitSizes.GetValueOrDefault( "#NeutralBounty #TierContainer:width", 40f ) * factor;
			float gap = UnitSizes.GetValueOrDefault( "#NeutralBounty #TierContainer:margin-right", 10f ) * factor;
			float font = UnitSizes.GetValueOrDefault( "#NeutralBounty Label:font-size", 24f ) * factor;
			float y = -barHeight - (style.Named ? style.Font * 1.4f : 0) - size - 2;
			if ( !campTextures.TryGetValue( tag.Role, out var icon ) && CampIcons.TryGetValue( tag.Role, out var path ) &&
				path.StartsWith( DeadlockMounts.PathPrefix + "panorama/images/", StringComparison.Ordinal ) && !path.Contains( ".." ) )
				campTextures[tag.Role] = icon = Texture.Load( path, false );
			bool showIcon = icon is { IsValid: true, IsError: false };
			float valueWidth = font * 4.5f;
			float x = -(valueWidth + (showIcon ? size + gap : 0)) * .5f;
			if ( showIcon )
			{
				Box( x, y, size, size, ink, size * .5f );
				camera.Hud.DrawTexture( icon, new Rect( tag.Point + new Vector2( x, y ) * scale, new Vector2( size, size ) * scale ) );
				x += size + gap;
			}
			Box( x, y, valueWidth, size, ink, 7 );
			camera.Hud.DrawText( new TextRendering.Scope( "$ " + tag.Bounty, new Color( .47f, 1f, .79f ), font * scale, "Inter", 800 ),
				tag.Point + new Vector2( x + valueWidth * .5f, y + size * .5f ) * scale, TextFlag.Center );
		}
		if ( !style.Named || string.IsNullOrWhiteSpace( tag.Name ) ) return;
		void Label( float x, float y, Color color ) => camera.Hud.DrawText(
			new TextRendering.Scope( tag.Name, color, style.Font * scale, "Inter", 800 ),
			tag.Point + new Vector2( x, y - barHeight - style.Font * .65f ) * scale, TextFlag.Center );
		Label( -1, -1, ink );
		Label( 1, -1, ink );
		Label( -1, 1, ink );
		Label( 1, 1, ink );
		Label( 0, 0, enemy ? EnemyNameColor : fill );
	}
}

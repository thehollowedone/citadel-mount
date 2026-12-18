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
	// unit_status_v2's health_total_lg_threshold: the tick style units with this much max health get.
	[Property] public int LargeHealthThreshold { get; set; } = 4000;
	// .enemy #name's color from the game's stylesheet.
	[Property] public Color EnemyNameColor { get; set; } = new( 1f, .416f, .416f );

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
		if ( GetComponent<DeadlockStore>()?.CoversHud == true )
		{
			unitBars?.Hide();
			return 0;
		}
		var eye = camera.WorldPosition;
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

		return DrawVisibleTags( camera );
	}

	int DrawVisibleTags( CameraComponent camera )
	{
		unitBars ??= new UnitBarPlates( this );
		if ( healthTags.Count == 0 )
		{
			unitBars.Hide();
			return 0;
		}
		// Bars are depth-tested world sprites: geometry occludes their pixels directly, so the old
		// center/top raycast gate (which hid whole bars whenever one of the two rays was blocked) and its
		// sightline budget are gone. Only the distance and on-screen culls remain.
		healthTags.Sort( static ( a, b ) => a.DistanceSquared.CompareTo( b.DistanceSquared ) );
		int drawn = Math.Min( healthTags.Count, UnitBarPlates.MaxPlates );
		int viewer = DeadlockSouls.ViewerTeam( Scene, Scene.GetSystem<DeadlockSoulLedger>() ) == 3 ? 3 : 2;
		return unitBars.Draw( camera, viewer, healthTags, drawn );
	}
}

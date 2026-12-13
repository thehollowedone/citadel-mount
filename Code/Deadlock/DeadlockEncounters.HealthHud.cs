using System;
using System.Collections.Generic;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	readonly record struct HealthTag( GameObject Actor, Vector3 Aim, Vector2 Point, string Name,
		int Team, float Health, float Maximum, float Distance, int Reward );
	readonly List<HealthTag> healthTags = new();

	int DrawNpcHealth( CameraComponent camera, Vector2 viewport )
	{
		healthTags.Clear();
		if ( GetComponent<DeadlockStore>()?.Browsing == true ) return 0;
		var eye = camera.WorldPosition;
		var scale = Math.Clamp( viewport.y / 1080f, .8f, 2f );
		void Add( Component actor, ModelRenderer body, string name, int team, float health, float maximum, int reward = 0 )
		{
			if ( !actor.Active || !body.IsValid() || !body.Active || body.Model is null ||
				!(health > 0 && maximum > 0) || string.IsNullOrWhiteSpace( name ) ) return;
			var bounds = body.Model.Bounds;
			var aim = body.WorldTransform.PointToWorld( bounds.Center );
			var distance = eye.Distance( aim );
			if ( distance > (reward > 0 ? 850 : 2400) ) return;
			var top = aim + Vector3.Up * (bounds.Size.z * body.WorldScale.z * .5f + 7);
			if ( body.SceneObject is { } obj && obj.Bounds.Size.z > 0 && actor is BaseNpc or DeadlockSacrifice )
				top = aim.WithZ( obj.Bounds.Maxs.z + 7 );
			var point = camera.PointToScreenNormal( top, out var behind ) * viewport;
			if ( behind || point.x < 0 || point.x > viewport.x || point.y < 0 || point.y > viewport.y ) return;
			healthTags.Add( new( actor.GameObject, aim, point, name, team, health, maximum, distance, reward ) );
		}

		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc is not (DeadlockTrainee or MountedLaneTrooper or MountedPlantNpc) &&
				!npc.GetComponent<MountedTrooperAnimator>().IsValid() ) continue;
			int side = npc is MountedLaneTrooper { LaneTeam: 2 or 3 } lane ? lane.LaneTeam :
				npc is MountedPlantNpc ? 0 : npc.Faction == Factions.Ally ? 2 : npc.Faction == Factions.Enemy ? 3 : 0;
			Add( npc, npc.Renderer, npc.DisplayName, side, npc.Health, npc.MaxHealth );
		}
		foreach ( var target in Scene.GetAllComponents<DeadlockPracticeTarget>() )
		{
			if ( target.Sacrifice is { Active: true, Closed: false, Hidden: false } machine )
			{
				int baseValue = Math.Clamp( machine.Reward, 0, 10000 );
				int remaining = machine.Hits >= 7 ? baseValue / 2 : baseValue - baseValue * machine.Hits / 7;
				if ( remaining > 0 ) Add( machine, target.Body, "Sinner’s Sacrifice", 0, 1, 1, remaining );
				continue;
			}
			var entity = target.GetComponent<DeadlockEntity>();
			if ( !entity.IsValid() ) continue;
			string name = entity.Classname switch
			{
				"info_super_trooper_spawn" => "Guardian",
				"npc_boss_tier2" => "Walker",
				"npc_barrack_boss" => "Watcher",
				"npc_boss_tier3" => "Patron",
				"destroyable_building" => "Shrine",
				"npc_base_defense_sentry" => "Sentry",
				_ => target.Midboss.IsValid() ? "Mid Boss" : null
			};
			if ( name is null ) continue;
			int.TryParse( entity.Get( "teamnumber" ), out var team );
			Add( target, target.Body, name, team,
				(target.PhaseTwo ? target.TotalHealth : target.Capacity) - target.DamageTaken,
				target.PhaseTwo ? target.PhaseTwoHealth : target.Capacity );
		}

		healthTags.Sort( static ( a, b ) => a.Distance.CompareTo( b.Distance ) );
		int viewer = DeadlockSouls.ViewerTeam( Scene, Scene.GetSystem<DeadlockSoulLedger>() ) == 3 ? 3 : 2;
		int drawn = 0;
		for ( int i = 0; i < Math.Min( 24, healthTags.Count ); ++i )
		{
			var tag = healthTags[i];
			var hit = Scene.Trace.Ray( eye, tag.Aim ).IgnoreGameObjectHierarchy( tag.Actor )
				.WithoutTags( "trigger", "player" ).Run();
			if ( hit.Hit || hit.StartedSolid ) continue;
			PaintHealth( camera, tag, viewer, scale );
			++drawn;
		}
		return drawn;
	}

	static void PaintHealth( CameraComponent camera, HealthTag tag, int viewer, float scale )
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
		float width = tag.Maximum > 1500 ? 146 : 98;
		float left = -width / 2;
		float amount = width * Math.Clamp( tag.Health / tag.Maximum, 0, 1 );
		Box( left - 3, -15, width + 6, 16, ink, 2 );
		Box( left, -12, amount, 10, fill );
		int step = tag.Maximum > 5000 ? 1000 : tag.Maximum > 1500 ? 500 : 100;
		for ( int i = 1; i <= 24 && i * step < tag.Health; ++i )
		{
			float height = i % 5 == 0 ? 10 : 5;
			Box( left + width * (i * step / tag.Maximum), -2 - height, 1, height, tick );
		}
		Box( left - 24, -18, 25, 22, ink, 11 );
		Box( left - 19, -12, 15, 10, fill, 5 );
		Box( left - 15, -10.5f, 7, 7, ink, 3.5f );
		void Label( float x, float y, Color color ) => camera.Hud.DrawText(
			new TextRendering.Scope( tag.Name, color, 17 * scale, "Inter", 800 ),
			tag.Point + new Vector2( x, y - 26 ) * scale, TextFlag.Center );
		Label( -1, -1, ink );
		Label( 1, -1, ink );
		Label( -1, 1, ink );
		Label( 1, 1, ink );
		Label( 0, 0, fill );
	}
}

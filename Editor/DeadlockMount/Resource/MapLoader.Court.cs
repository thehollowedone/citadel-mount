using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private GameObject _collisionRoot;
	private BBox? _worldBounds;

	private static bool IsCourtBall( MapEntity e ) =>
		e.Classname == "citadel_hideout_ball" && e.GetString( "subclass_name" ) == "citadel_basketball";

	private void BuildCourt( List<(MapEntity Entity, GameObject GameObject)> entities, Dictionary<string, GameObject> byName )
	{
		var home = entities.FirstOrDefault( x => IsCourtBall( x.Entity ) && !x.Entity.Values.ContainsKey( "_template_lump_ent_index" ) ).GameObject;
		if ( !home.IsValid() ) return;
		var data = Host.GetVData( "citadel_basketball" );
		if ( data?.GetString( "m_hModel" ) is not { Length: > 0 } path || LoadModel( path ) is not { IsError: false } model ) return;

		var baskets = new List<DeadlockCourtBall.Basket>();
		foreach ( var (graph, _) in entities )
		{
			if ( graph.Classname != "point_pulse" || graph.GetString( "graph_def" ) != "pulse/maps/prefabs/gameplay/basketball_hoop.vpulse" ||
				graph.GetString( "_entname_fixup_prefix" ) is not { Length: > 0 } prefix ) continue;
			var filter = prefix + "basketball_filter";
			if ( !entities.Any( x => x.Entity.Classname == "filter_activator_class" && x.Entity.TargetName == filter &&
				x.Entity.GetString( "filterclass" ) == "citadel_hideout_ball" && !x.Entity.GetBool( "Negated" ) ) ) continue;
			var triggers = entities.Where( x => x.Entity.Classname == "trigger_multiple" && x.Entity.GetString( "filtername" ) == filter ).ToArray();
			var goal = triggers.FirstOrDefault( x => x.Entity.TargetName == prefix + "basketball_score_trigger" ).GameObject;
			if ( !goal.IsValid() || goal.GetComponent<ModelCollider>( true ) is not { IsTrigger: true } volume ) continue;
			var template = entities.FirstOrDefault( x => x.Entity.Classname == "point_template" && x.Entity.TargetName == prefix + "basketball_template" );
			var local = entities.FirstOrDefault( x => IsCourtBall( x.Entity ) && x.Entity.Values.ContainsKey( "_template_lump_ent_index" ) &&
				x.Entity.TargetName == template.Entity?.GetString( "Template01" ) ).Entity;
			if ( local is null || !template.GameObject.IsValid() ) continue;
			baskets.Add( new()
			{
				Goal = volume,
				Boards = triggers.Where( x => x.Entity.TargetName == prefix + "basketball_backboard_trigger" )
					.Select( x => x.GameObject.GetComponent<ModelCollider>( true ) ).Where( x => x is { IsTrigger: true } ).ToArray(),
				Effect = byName.GetValueOrDefault( prefix + "basketball_score_fx" )?.GetComponent<DeadlockParticleEffect>( true ),
				Template = template.GameObject,
				Offset = ReadTransform( local ).Position
			} );
		}

		var body = new GameObject( home, false, "Court ball" );
		body.NetworkMode = NetworkMode.Object;
		var scale = Math.Clamp( data.GetFloat( "m_flModelScale", 1 ), 0.25f, 5 );
		var visual = new GameObject( body, true, "Basketball" );
		visual.LocalScale = Vector3.One * scale;
		visual.LocalPosition = -model.Bounds.Center * scale;
		visual.Components.Create<ModelRenderer>().Model = model;
		var shape = body.Components.Create<SphereCollider>();
		shape.Radius = Math.Clamp( model.Bounds.Size.x * scale * 0.5f, 4, 40 );
		shape.Elasticity = 0.78f;
		shape.Friction = 0.45f;
		shape.RollingResistance = 0.035f;
		var physics = body.Components.Create<Rigidbody>();
		physics.MassOverride = 0.65f;
		physics.EnhancedCcd = true;
		var ball = body.Components.Create<DeadlockCourtBall>();
		ball.Home = home;
		ball.CollisionRoot = _collisionRoot;
		ball.PlayBounds = _worldBounds ?? default;
		ball.Visual = visual;
		ball.Body = physics;
		ball.Shape = shape;
		ball.Baskets = baskets;
		ball.ChipAngle = data.GetFloat( "m_flPlayerLightMeleeChipAngle", 65 );
		ball.LightForce = data.GetFloat( "m_flMinPlayerLightMeleeForce", 800 );
		ball.HeavyForce = data.GetFloat( "m_flMinPlayerHeavyMeleeForce", 2400 );
		ball.InheritSpeed = data.GetFloat( "m_flInheritPlayerSpeedMultiplier", .25f );
		ball.HitScale = data.GetFloat( "m_flForceMultBullet", 2 );
		ball.Bounce = FindParticleSound( Host, data.GetString( "m_strKickSoundName", "" ) );
		ball.Heavy = FindParticleSound( Host, data.GetString( "m_strHeavyKickSoundName", "" ) );
		ball.Bank = FindParticleSound( Host, "World.Basketball.Backboard.Bounce" );
		ball.Score = FindParticleSound( Host, "World.Basketball.Field.Goal" );
		body.Enabled = true;
	}
}

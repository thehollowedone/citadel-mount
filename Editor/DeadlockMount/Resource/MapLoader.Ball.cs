using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	private void BuildPracticeBall( GameObject anchor )
	{
		var data = Host.GetVData( "citadel_hideout_ball" );
		if ( !anchor.IsValid() || data?.GetString( "m_hModel" ) is not { Length: > 0 } path ||
			LoadModel( path ) is not { IsError: false } model ) return;

		var body = new GameObject( anchor, false, "Airborne practice" );
		var mesh = new GameObject( body, true, "Ball" );
		var scale = Math.Clamp( data.GetFloat( "m_flModelScale", 1 ), 0.25f, 5 );
		mesh.LocalScale = Vector3.One * scale;
		mesh.LocalPosition = -model.Bounds.Center * scale;
		var renderer = mesh.Components.Create<ModelRenderer>();
		renderer.Model = model;
		var ball = body.Components.Create<DeadlockPracticeBall>();
		ball.Skin = renderer;
		BindBallTiers( ball, path, data );
		ball.Home = anchor;
		ball.CollisionRoot = _collisionRoot;
		ball.PlayBounds = _worldBounds ?? default;
		ball.TouchRadius = data.GetFloat( "m_flBallTouchRadius", 40 );
		ball.Radius = Math.Clamp( model.Bounds.Size.x * scale * 0.5f, 5, ball.TouchRadius );
		body.Components.Create<SphereCollider>().Radius = ball.Radius;
		var rigid = body.Components.Create<Rigidbody>();
		rigid.MassOverride = 1.2f;
		rigid.EnhancedCcd = true;
		rigid.Gravity = true;
		ball.Threshold = Math.Clamp( (int)data.GetFloat( "m_nJugglesRequiredToBeginJuggleRun", 3 ), 1, 100 );
		ball.ForceScale = data.GetFloat( "m_flForceMultBullet", 30 );
		ball.BumpScale = data.GetFloat( "m_flInheritPlayerSpeedMultiplier", 0.25f );
		ball.MinimumBump = data.GetFloat( "m_flMinPlayerBallTouchForce", 80 );
		ball.Kick = FindParticleSound( Host, data.GetString( "m_strKickSoundName", "" ) );
		ball.Arc = FindParticleSound( Host, data.GetString( "m_strBallApexSound", "" ) );
		ball.Shatter = FindParticleSound( Host, data.GetString( "m_strShatterSound", "" ) );
		ball.Explosion = data.GetString( "m_ExplosionParticle" );
		ball.Apex = data.GetString( "m_BallApexParticle" );
		ball.Landing = data.GetString( "m_JuggleRunEndParticle" );
		ball.Ambient = data.GetString( "m_AmbientParticle" );
		body.Enabled = true;
		BuildHideoutCat( anchor, ball );
	}

	private void BuildHideoutCat( GameObject anchor, DeadlockPracticeBall ball )
	{
		var data = Host.GetVData( "npc_neutral_hideout_cat" );
		if ( data?.GetString( "m_hModel" ) is not { Length: > 0 } path ||
			Host.LoadLegacyAnimatedModel( path, TextureLevel ) is not { IsError: false } model ||
			!model.TryGetData<DeadlockLegacySequences>( out var animations ) ||
			!animations.Clips.Any( x => x.Name == "sitting_pose" ) ) return;

		Vector2 Range( string key, float low, float high )
		{
			var values = data.GetFloatArray( key );
			return values is [var a, var b] && a > 0 && b >= a && float.IsFinite( b ) ? new( a, b ) : new( low, high );
		}
		var root = new GameObject( anchor, false, "Practice companion" );
		var cat = root.Components.Create<DeadlockHideoutCat>();
		cat.Ball = ball;
		cat.Lifetime = Range( "m_flLifeTime", 60, 80 );
		cat.Hits = Range( "m_iHitsToDisappear", 5, 10 );
		cat.Roam = Range( "m_flRunDistanceMax", 60, 600 );
		cat.Pause = Range( "m_flMoveAwayTime", 8, 10 );
		cat.Respawn = data.GetFloat( "m_flRespawnTime", 5 );
		cat.StartDistance = data.GetFloat( "m_flChaseDistanceStart", 350 );
		cat.EndDistance = data.GetFloat( "m_flChaseDistanceEnd", 450 );
		cat.StopDistance = data.GetFloat( "m_flChaseAtTarget", 32 );
		cat.MinimumSpeed = data.GetFloat( "m_flBallSpeedMin", 100 );
		cat.RunSpeed = data.GetFloat( "m_flRunSpeed", 320 );
		cat.WalkSpeed = data.GetFloat( "m_flWalkSpeed", 150 );
		cat.SpawnFx = data.GetString( "m_SpawnParticle" );
		cat.LeaveFx = data.GetString( "m_DestroyParticle" );
		var pet = new GameObject( root, false, "Hideout cat" );
		pet.LocalScale = Vector3.One * Range( "m_flModelScale", .6f, .6f ).x;
		cat.Skin = pet.Components.Create<SkinnedModelRenderer>();
		cat.Skin.Model = model;
		cat.Skin.UseAnimGraph = false;
		cat.Skin.Sequence.Name = "sitting_pose";
		cat.Skin.Sequence.Looping = true;
		var shape = pet.Components.Create<SphereCollider>();
		shape.Radius = data.GetFloat( "m_flTraceRadius", 30 );
		shape.Center = Vector3.Up * shape.Radius;
		shape.IsTrigger = true;
		if ( data.GetString( "m_AmbientParticle" ) is { Length: > 0 } fx && DeadlockParticleSystem.Load( fx ) is { } particle )
			pet.Components.Create<DeadlockParticleEffect>().Particle = particle;
		root.Enabled = true;
	}

	// Evaluate the installed ornament's material expressions once at each
	// threshold. Only ordinary numeric parameters cross into the scene.
	private void BindBallTiers( DeadlockPracticeBall ball, string path, KVObject data )
	{
		if ( !Host.FileExists( path + "_c" ) ) return;
		var groups = new CompiledModel( Host.ReadFile( path + "_c" ) ).MaterialGroups.ToArray();
		var materials = new Dictionary<string, CompiledMaterial>();
		var group = data.GetString( "m_ResetMaterialGroup", "default" );
		void Add( KVObject item, int count, string colors, string floats )
		{
			var name = item.GetString( "m_MaterialGroup" );
			if ( !string.IsNullOrEmpty( name ) ) group = name;
			var material = groups.FirstOrDefault( g => g.Name == group ).Materials?.FirstOrDefault();
			if ( string.IsNullOrEmpty( material ) || !Host.FileExists( material + "_c" ) ) return;
			if ( !materials.TryGetValue( material, out var source ) )
				materials[material] = source = new CompiledMaterial( Host.ReadFile( material + "_c" ) );

			var values = new Dictionary<uint, Vector4>();
			foreach ( var entry in item.GetObjects( colors ) )
			{
				var rgb = entry.GetFloatArray( "m_vColor" );
				values[DeadlockMaterialExpressions.Hash( entry.GetString( "m_strAttribute", "" ) )] =
					rgb.Length >= 3 ? new Vector4( rgb[0], rgb[1], rgb[2], 1 ) : Vector4.Zero;
			}
			foreach ( var entry in item.GetObjects( floats ) )
			{
				var f = entry.GetFloat( "m_flValue" );
				values[DeadlockMaterialExpressions.Hash( entry.GetString( "m_strAttribute", "" ) )] = new Vector4( f, f, f, f );
			}
			var tier = new DeadlockPracticeBall.Stage
			{
				Count = count, Group = group, MaterialPath = global::Deadlock.DeadlockMounts.PathPrefix + material,
				Rays = item.GetString( "m_RaysParticle", "" )
			};
			var color = item.GetFloatArray( count == 0 ? "m_vOriginalParticleColor" : "m_vParticleColor" );
			if ( color.Length >= 3 ) tier.ParticleColor = new Vector3( color[0], color[1], color[2] );
			foreach ( var (key, code) in source.DynamicParams )
			{
				if ( DeadlockMaterialExpressions.Evaluate( code, 0, h => values.TryGetValue( h, out var v ) ? v : null ) is not { } value ) continue;
				switch ( key )
				{
					case "g_vColorTint1":
						var linear = new System.Numerics.Vector3( ColorMatrices.SrgbToLinear( value.x ),
							ColorMatrices.SrgbToLinear( value.y ), ColorMatrices.SrgbToLinear( value.z ) );
						tier.Tint = ColorMatrices.Rows( ColorMatrices.Tint( linear, MaterialImporter.TintStrength,
							(int)source.GetInt( "g_nTextureColorTintMode1" ) ) ).Select( r => new Vector4( r[0], r[1], r[2], r[3] ) ).ToArray();
						break;
					case "g_vSelfIllumTint1": tier.Emission = (Vector3)value; break;
					case "g_vSelfIllumFresnelMaskTint1": tier.Edge = (Vector3)value; break;
					case "g_flSelfIllumFresnelMaskExponent1": tier.Exponent = value.x; break;
				}
			}
			ball.Stages.Add( tier );
		}
		Add( data, 0, "m_JuggleBallRenderAttributesReset", "m_JuggleBallRenderFloatsReset" );
		foreach ( var item in data.GetObjects( "m_JuggleRaysThresholds" ).OrderBy( x => x.GetFloat( "m_nJuggles" ) ) )
			if ( item.GetFloat( "m_nJuggles" ) is > 0 and < 10000 )
				Add( item, (int)item.GetFloat( "m_nJuggles" ), "m_BallRenderAttributes", "m_BallRenderFloats" );
	}
}

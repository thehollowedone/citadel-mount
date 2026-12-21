using Deadlock;
using Deadlock.Particles;
using Deadlock.Particles.Upgrade;
using ParticleKV = Deadlock.KVObject;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// Brush entities that block movement. Other brush entities are touch volumes (triggers) or markup.
	/// </summary>
	private static readonly HashSet<string> SolidBrushClasses = new( StringComparer.OrdinalIgnoreCase )
	{
		"func_brush", "func_tracktrain", "func_door", "func_door_rotating", "func_movelinear", "func_rotating",
		"func_physbox", "func_breakable", "func_wall", "func_wall_toggle", "func_button", "func_rot_button",
	};

	private static readonly HashSet<string> SpawnClasses = new( StringComparer.OrdinalIgnoreCase )
	{
		"info_player_start", "info_team_spawn", "info_player_teamspawn", "info_player_deathmatch",
	};

	/// <summary>
	/// Decode in lump order. No scene, model cache or engine objects on the worker.
	/// </summary>
	private List<MapEntity> ReadEntities( DeadlockMount mount, CompiledWorld world )
	{
		var entities = new List<MapEntity>();
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		void Load( string lumpPath )
		{
			if ( !visited.Add( lumpPath ) )
				return;

			byte[] bytes;
			try { bytes = mount.ReadFile( lumpPath + "_c" ); }
			catch ( System.IO.FileNotFoundException )
			{
				Log.Warning( $"{mapName}: entity lump '{lumpPath}' is missing." );
				return;
			}

			var lump = new EntityLump( bytes );
			if ( lump.LegacyEntities > 0 )
				Log.Warning( $"{mapName}: {lump.LegacyEntities} entities in '{lump.Name}' use the old binary key value format, which isn't read." );

			entities.AddRange( lump.Entities );

			foreach ( var child in lump.ChildLumps )
				Load( child );
		}

		foreach ( var lump in world.EntityLumps )
			Load( lump );
		return entities;
	}

	private bool _holidayCrates;

	private List<(MapEntity Entity, GameObject GameObject)> BuildEntities( List<MapEntity> entities )
	{
		_holidayCrates = MountedBreakable.HasHolidayCrates( mapName, entities );
		var root = new GameObject( true, "Entities" );
		var created = new List<(MapEntity Entity, GameObject GameObject)>( entities.Count );
		foreach ( var entity in entities )
			created.Add( (entity, CreateEntity( entity, root )) );

		// Parents are found by name once every entity exists; compiled origins are already in world space.
		var byName = created.Where( x => x.Entity.TargetName.Length > 0 ).GroupBy( x => x.Entity.TargetName, StringComparer.OrdinalIgnoreCase )
			.ToDictionary( x => x.Key, x => x.First().GameObject, StringComparer.OrdinalIgnoreCase );

		foreach ( var (entity, gameObject) in created )
		{
			if ( entity.GetString( "parentname" ) is { Length: > 0 } parentName && byName.TryGetValue( parentName, out var parent ) && parent != gameObject )
			{
				gameObject.SetParent( parent, true );
				BindEntityAttachment( entity, gameObject, parent );
			}
		}

		BindDealerTemplates( created, byName );
		BindParticleControlPoints( created, byName );
		BuildEncounters( root, created, byName );
		BuildSnow( root, created );
		BuildBases( created );
		BuildFireworks( root, created, byName );
		BuildZiplines( root, created );
		BuildClimbRopes( root, created );
		BuildFloatingHealth( created );
		BuildRegeneration( created );
		BuildPracticeRewards( created );
		// The label layout serves the hideout and the practice map alike; maps without panels loop over nothing.
		BuildHideoutLabels( created );
		if ( mapName == "dl_hideout" )
		{
			BuildPracticeBall( created.FirstOrDefault( x => x.Entity.Classname == "citadel_hideout_shootable_target_spawner" ).GameObject );
			BuildHideoutStations( created );
			BuildFamiliarHelpers( created );
		}
		BuildTrain( root, created, byName );
		BuildStorms( created );
		BuildInteractions( created, byName );
		BuildRegions( root, created );
		BuildStore( root, created );
		BuildRift( root, created );
		if ( mapName == "dl_midtown" ) BuildTunnels( created );
		BuildItemCrates( root, created );
		BindMinimap( created );

		return created;
	}

	/// <summary>
	/// The hideout authors info_citadel_familiar_helper points - where Rem's helpers stand and wander when nobody is
	/// playing him, 24 of them in dl_hideout - and this package has no helper wanderer to put on them.
	/// </summary>
	private void BuildFamiliarHelpers( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		var points = entities.Count( x => x.Entity.Classname == "info_citadel_familiar_helper" );
		if ( points > 0 )
			Log.Info( $"{mapName}: {points} info_citadel_familiar_helper points aren't placed yet: the mount has no helper wanderer." );
	}

	private void BuildClimbRopes( GameObject root, List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		if ( mapName is not ("dl_midtown" or "dl_hideout") ) return;
		var ropes = entities.Where( x => x.Entity.Classname == "citadel_trigger_climb_rope" && x.GameObject.Tags.Has( "ladder" ) )
			.Select( x => x.GameObject.GetComponent<ModelCollider>( true ) ).Where( c => c is { IsTrigger: true } ).ToList();
		if ( ropes.Count == 0 ) return;
		var climb = root.Components.Create<DeadlockClimbRopes>();
		climb.Volumes = ropes;
		if ( Host.GetVData( "citadel_ability_climb_rope" ) is not { } data ) return;
		float up = data.GetFloat( "m_flClimbSpeedUp" ), down = data.GetFloat( "m_flClimbSpeedDown" );
		float limit = data.GetFloat( "m_flClimbSpeedDownMax" ), seconds = data.GetFloat( "m_flClimbDownAccelTime" );
		if ( up is not (> 0 and <= 40) || down is not (> 0 and <= 40) ||
			!(limit >= down && limit <= 40) || seconds is not (> 0 and <= 10) ) return;
		climb.Up = up * DeadlockHeroData.UnitsPerMeter;
		climb.Down = down * DeadlockHeroData.UnitsPerMeter;
		climb.DownMax = limit * DeadlockHeroData.UnitsPerMeter;
		climb.AccelerationTime = seconds;
	}

	private GameObject CreateEntity( MapEntity entity, GameObject root )
	{
		var gameObject = new GameObject( true, entity.TargetName.Length > 0 ? entity.TargetName : entity.Classname );
		gameObject.SetParent( root, false );
		gameObject.WorldTransform = ReadTransform( entity, Host );

		var data = gameObject.Components.Create<DeadlockEntity>();
		data.Classname = entity.Classname;
		data.TargetName = entity.TargetName;

		foreach ( var (key, value) in entity.Values )
			data.KeyValues[key] = MapEntity.FormatValue( value );

		data.Outputs = entity.Connections.Select( x => new DeadlockEntityOutput
		{
			Output = x.Output,
			Target = x.Target,
			Input = x.Input,
			Parameter = x.Parameter,
			Delay = x.Delay,
			TimesToFire = x.TimesToFire,
		} ).ToList();

		switch ( entity.Classname.ToLowerInvariant() )
		{
			case "citadel_hero_release_vote_terminal":
			case "citadel_pregame_hero_draft_button":
				// Neither practice nor a lane match runs the pregame draft or release vote.
				// Keep the entity metadata without spawning the model, idle loop or hull.
				return gameObject;
			case "point_camera":
			case "point_camera_vertical_fov":
				var vertical = entity.Classname.Equals( "point_camera_vertical_fov", StringComparison.OrdinalIgnoreCase );
				var fov = entity.GetFloat( vertical ? "VerticalFOV" : "FOV", 90 );
				var near = entity.GetFloat( "ZNear", 4 );
				var far = entity.GetFloat( "ZFar", 10000 );
				var aspect = entity.GetFloat( "aspectRatio", 1 );
				if ( fov is > 0 and < 180 && near > 0 && far > near && float.IsFinite( far ) &&
					aspect > 0 && float.IsFinite( aspect ) )
				{
					var view = gameObject.Components.Create<DeadlockPointCamera>();
					view.Vertical = vertical;
					view.FieldOfView = fov;
					view.Near = near;
					view.Far = far;
					view.Aspect = entity.GetBool( "UseScreenAspectRatio" ) ? 0 : aspect;
				}
				break;

			case "env_sky":
				AddSky( entity, gameObject );
				break;

			case "light_environment":
				AddSun( entity, gameObject );
				break;

			case "post_processing_volume":
				AddPostProcessing( entity, gameObject );
				break;

			case "info_particle_system":
				AddParticleSystem( entity, gameObject );
				break;

			case "path_particle_rope":
				AddPathParticleRope( entity, gameObject );
				break;

			case "light_omni2":
			case "light_omni":
			case "light_barn":
			case "light_spot":
			case "light_rect":
				AddLight( entity, gameObject );
				break;

			case var spawn when SpawnClasses.Contains( spawn ):
				AddSpawnPoint( entity, gameObject );
				break;
		}

		// Lights can name a model for their shape, which the game doesn't draw.
		if ( !entity.Classname.StartsWith( "light_", StringComparison.OrdinalIgnoreCase ) )
			AddEntityModel( entity, gameObject );

		if ( entity.GetBool( "StartDisabled" ) )
			gameObject.Enabled = false;

		return gameObject;
	}

	/// <summary>
	/// The entity's placement, turned by the yaw its VData subclass puts on the model: the four pumpkins carry 180 so
	/// their carved face looks where the map meant to point them. A mount is what reads that entry, so the lights and
	/// cameras that only need the entity's own transform pass none and take it as written.
	/// </summary>
	private static Transform ReadTransform( MapEntity entity, DeadlockMount mount = null )
	{
		var origin = entity.GetVector( "origin", 3, [0, 0, 0] );
		var angles = entity.GetVector( "angles", 3, [0, 0, 0] );
		var scales = entity.GetVector( "scales", 3, [1, 1, 1] );

		// Older entities leave scales unset, which reads as zero.
		var scale = new Vector3(
			scales[0] != 0 ? scales[0] : 1,
			scales[1] != 0 ? scales[1] : 1,
			scales[2] != 0 ? scales[2] : 1 );

		var rotation = Rotation.From( angles[0], angles[1], angles[2] );
		if ( MountedBreakable.LocalRotation( mount, entity ) is { } local )
			rotation *= Rotation.From( local[0], local[1], local[2] );

		return new Transform( new Vector3( origin[0], origin[1], origin[2] ), rotation, scale );
	}

	/// <summary>
	/// The entity's model: its "model" key, or for VData subclassed entities (breakable props) the subclass's.
	/// </summary>
	private (string Path, float Scale) GetEntityModel( MapEntity entity ) => GetEntityModel( entity, Host );

	private static (string Path, float Scale) GetEntityModel( MapEntity entity, DeadlockMount mount )
	{
		if ( entity.GetString( "model" ) is { Length: > 0 } model )
			return (model, 1);

		var key = entity.Classname == "citadel_hideout_clock" ? entity.Classname : entity.GetString( "subclass_name" );
		if ( mount.GetVData( key ) is { } subclass && subclass.GetString( "m_hModel" ) is { Length: > 0 } subclassModel )
			return (subclassModel, subclass.GetFloat( "m_flModelScale", 1 ));

		return (null, 1);
	}

	private (string Path, float Scale) EntityModel( MapEntity entity, DeadlockMount mount )
	{
		// The court owns one moving ball. Its template copies have relative coordinates.
		if ( (mapName == "dl_midtown" && IsCourtBall( entity )) || IsPreMatchBlocker( entity ) ) return (null, 1);
		if ( _holidayCrates && entity.Classname is ("citadel_breakable_prop" or "citadel_breakable_prop_hideout")
			&& string.IsNullOrEmpty( entity.GetString( "model" ) ) && MountedBreakable.HolidayCrate( entity, mount ) is { } gift )
			return (gift.GetString( "m_hModel" ), gift.GetFloat( "m_flModelScale", 1 ));
		return GetEntityModel( entity, mount );
	}

	/// <summary>
	/// An entity's model, drawn and collided with the way its class does: props render and are solid,
	/// physics props simulate, solid brushes block, other brush models are touch volumes.
	/// </summary>
	private void AddEntityModel( MapEntity entity, GameObject gameObject )
	{
		var (path, scale) = EntityModel( entity, Host );
		if ( path is null )
			return;

		if ( LoadEntityModel( entity, path, Host ) is not { } model )
		{
			Log.Warning( $"{mapName}: {entity.Classname} '{entity.TargetName}' model '{path}' is missing." );
			return;
		}

		if ( scale != 1 )
			gameObject.WorldScale *= scale;

		var classname = entity.Classname;
		var tint = ReadRenderColor( entity );
		var skin = entity.GetString( "skin" ) is { Length: > 0 } s ? s : null;

		if ( classname is "citadel_breakable_prop" or "citadel_breakable_prop_hideout"
			&& MountedBreakable.Supports( path ) && model.Physics is { Parts.Count: > 0 } )
		{
			// The entity's override wins; otherwise the entry's own schedule applies when it says its spawn times do.
			// A persistent anchor keeps the entity's name and connections.
			var target = gameObject;
			// The entity's own subclass names its entry; two entries can share one model and only the named
			// one carries the right break behaviour and loot.
			var entry = entity.GetString( "subclass_name" );
			var delay = entity.GetFloat( "respawn_time_override", MountedBreakable.RespawnTime( Host, path, entry ) );
			if ( delay is >= 1 and <= 600 )
			{
				gameObject.Components.Create<DeadlockBreakableRespawn>().Delay = delay;
				target = new GameObject( true, "Breakable" );
				target.SetParent( gameObject, false );
			}
			DeadlockBreakableRespawn.AddStaticProp( target, model, tint, skin );
			MountedBreakable.Decorate( target, path, Host, key: entry );
			if ( target.GetComponent<ModelRenderer>() is { } renderer )
				ApplyEntityRandom( renderer );
			return;
		}

		if ( classname.StartsWith( "prop_physics", StringComparison.OrdinalIgnoreCase ) )
		{
			var prop = gameObject.Components.Create<Prop>();
			prop.Model = model;
			prop.IsStatic = false;
			prop.StartAsleep = (entity.GetInt( "spawnflags" ) & 1) != 0;
			prop.Tint = tint;
			if ( skin is not null )
				prop.MaterialGroup = skin;

			AddPassComponents( gameObject, model );
			return;
		}

		var renders = model.MeshCount > 0 && !string.Equals( entity.GetString( "rendermode" ), "kRenderNone", StringComparison.OrdinalIgnoreCase );

		if ( renders )
		{
			ModelRenderer renderer = model.BoneCount > 0
				? gameObject.Components.Create<SkinnedModelRenderer>()
				: gameObject.Components.Create<ModelRenderer>();

			renderer.Model = model;
			if ( classname == "citadel_hideout_clock" && renderer is SkinnedModelRenderer hands && Host.GetVData( classname ) is { } data )
			{
				hands.UseAnimGraph = false;
				var animator = gameObject.Components.Create<DeadlockAnimator>();
				animator.Renderer = hands;
				animator.UpdateAutomatically = false;
				var clock = gameObject.Components.Create<DeadlockHideoutClock>();
				clock.Animator = animator;
				clock.StartChime = FindParticleSound( Host, data.GetString( "m_strStartHourSound", "" ) );
				clock.HourChime = FindParticleSound( Host, data.GetString( "m_strHourSound", "" ) );
				clock.MinuteChime = FindParticleSound( Host, data.GetString( "m_strMinuteSound", "" ) );
				clock.Interval = Math.Clamp( data.GetFloat( "m_flHourChimeInterval", 2.3f ), 0.1f, 10 );
				clock.HourGlow = data.GetString( "m_HourParticle" );
				clock.MinuteGlow = data.GetString( "m_MinuteParticle" );
			}
			ApplyEntitySequence( entity, renderer );
			renderer.Tint = tint;

			if ( skin is not null )
				renderer.MaterialGroup = skin;

			if ( entity.GetBool( "disableshadows" ) )
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

			ApplyEntityRandom( renderer );
			AddPassComponents( gameObject, model );
		}

		if ( classname == "func_rotating" && (entity.GetInt( "spawnflags" ) & 1) != 0 )
		{
			var speed = entity.GetFloat( "maxspeed" );
			if ( float.IsFinite( speed ) && speed > 0 )
			{
				var flags = entity.GetInt( "spawnflags" );
				var rotor = gameObject.Components.Create<DeadlockRotor>();
				rotor.DegreesPerSecond = Math.Min( speed, 720 ) * ((flags & 2) != 0 ? -1 : 1);
				rotor.Axis = (flags & 4) != 0 ? Vector3.Forward : (flags & 8) != 0 ? Vector3.Left : Vector3.Up;
			}
			if ( !entity.GetBool( "solidbsp", true ) || (entity.GetInt( "spawnflags" ) & 64) != 0 ) return;
		}

		if ( model.Physics is not { Parts.Count: > 0 } )
			return;

		bool solid;
		bool trigger;

		if ( SolidBrushClasses.Contains( classname ) )
		{
			// func_brush Solidity: 0 toggles (starts solid), 1 is never solid, 2 is always solid.
			solid = entity.GetInt( "Solidity" ) != 1;
			trigger = false;
		}
		else if ( model.MeshCount == 0 )
		{
			// Invisible brush models of other classes are volumes things touch: triggers, nav markup, fog volumes.
			solid = true;
			trigger = true;
		}
		else
		{
			// Props: solid 0 is not solid, 6 (the default) collides with their physics model.
			solid = entity.GetInt( "solid", 6 ) != 0;
			trigger = false;
		}

		if ( !solid )
			return;

		var collider = gameObject.Components.Create<ModelCollider>();
		collider.Model = model;
		collider.Static = !gameObject.GetComponent<DeadlockRotor>().IsValid();
		collider.IsTrigger = trigger;
		// Stock Sandbox's MoveModeLadder looks for this tag on climb volumes.
		if ( trigger && classname == "citadel_trigger_climb_rope" && !entity.GetBool( "StartDisabled" ) )
			gameObject.Tags.Add( "ladder" );
	}

	/// <summary>
	/// The walls that keep heroes in their base until the match starts, which the game removes then. Maps load as
	/// they are during a match.
	/// </summary>
	private static bool IsPreMatchBlocker( MapEntity entity ) =>
		entity.Classname.Equals( "func_brush", StringComparison.OrdinalIgnoreCase )
		&& entity.TargetName.EndsWith( "spawn_block_brush", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// rendercolor (sRGB 0-255) and renderamt (0-255 alpha).
	/// </summary>
	private static Color ReadRenderColor( MapEntity entity )
	{
		var color = entity.GetVector( "rendercolor", 3, [255, 255, 255] );
		var alpha = entity.GetFloat( "renderamt", 255 );
		return new Color( color[0] / 255f, color[1] / 255f, color[2] / 255f, alpha / 255f );
	}

	/// <summary>
	/// A colour key (0-255). s&amp;box takes light and sky colours as authored, gamma space, like its own Source 2
	/// map loading does.
	/// </summary>
	private static Color ReadColor( MapEntity entity, string key, float[] fallback )
	{
		var color = entity.GetVector( key, 3, fallback );
		return new Color( color[0] / 255f, color[1] / 255f, color[2] / 255f );
	}

	private void AddSky( MapEntity entity, GameObject gameObject )
	{
		var sky = gameObject.Components.Create<SkyBox2D>();

		if ( entity.GetString( "skyname" ) is { Length: > 0 } material )
			sky.SkyMaterial = Host.LoadMaterial( material );

		var tint = entity.GetVector( "tint_color", 3, [255, 255, 255] );
		var brightness = entity.GetFloat( "brightnessscale", 1 );
		sky.Tint = new Color( tint[0] / 255f * brightness, tint[1] / 255f * brightness, tint[2] / 255f * brightness );
		sky.SkyIndirectLighting = true;
	}

	/// <summary>
	/// light_environment: the sun. Its brightness is a plain multiplier, unlike the light2 entities.
	/// </summary>
	private static void AddSun( MapEntity entity, GameObject gameObject )
	{
		if ( !IsRealtime( entity ) )
			return;

		var light = gameObject.Components.Create<DirectionalLight>();
		var brightness = entity.GetFloat( "brightness", 1 ) * entity.GetFloat( "brightnessscale", 1 );

		light.LightColor = ReadColor( entity, "color", [255, 255, 255] ) * brightness;
		light.SkyColor = ReadColor( entity, "skycolor", [0, 0, 0] ) * entity.GetFloat( "skyintensity", 1 );
		light.Shadows = entity.GetInt( "castshadows", 1 ) != 0;

		if ( entity.GetInt( "numcascades" ) is > 0 and var cascades )
			light.ShadowCascadeCount = cascades;

		ApplyLightSettings( entity, light );
	}

	/// <summary>
	/// light_omni2, light_barn and light_rect (and the older omni and spot lights) that light the world in realtime.
	/// Static lights exist in the game only through the baked lightmaps, so they get no realtime light here either.
	/// </summary>
	private static void AddLight( MapEntity entity, GameObject gameObject )
	{
		if ( !IsRealtime( entity ) )
			return;

		var classname = entity.Classname.ToLowerInvariant();
		var light2 = classname is "light_omni2" or "light_barn" or "light_rect";

		// light2 entities store brightness as an exposure value, 2^EV being the legacy brightness s&box's lights use
		// with their default inverse square attenuation.
		var brightness = (light2 ? MathF.Pow( 2, entity.GetFloat( "brightness" ) ) : entity.GetFloat( "brightness", 1 )) * entity.GetFloat( "brightnessscale", 1 );

		var color = light2 && entity.GetInt( "colormode" ) != 0
			? ColorTemperature( entity.GetFloat( "colortemperature", 6600 ) )
			: ReadColor( entity, "color", [255, 255, 255] );

		var outerAngle = classname switch
		{
			"light_omni2" => entity.GetFloat( "outer_angle", 180 ),
			"light_rect" => 90,
			_ => entity.GetFloat( "outerconeangle", entity.GetFloat( "outer_angle", 45 ) ),
		};

		var innerAngle = classname switch
		{
			"light_omni2" => entity.GetFloat( "inner_angle" ),
			"light_rect" => 0,
			_ => entity.GetFloat( "innerconeangle", entity.GetFloat( "inner_angle" ) ),
		};

		// Deadlock's shaders already receive the original light through the map's light rows.
		gameObject.Tags.Add( DeadlockParticleLights.MapLightTag );
		Light light;

		// An omni2 with a cone narrower than a full sphere lights only in front of it, like a spot light.
		if ( classname is "light_omni2" or "light_omni" && outerAngle >= 180 )
		{
			var point = gameObject.Components.Create<PointLight>();
			point.Radius = entity.GetFloat( "range", 512 );
			light = point;
		}
		else
		{
			var spot = gameObject.Components.Create<SpotLight>();
			spot.Radius = entity.GetFloat( "range", 512 );
			spot.ConeOuter = Math.Clamp( outerAngle, 0, 90 );
			spot.ConeInner = Math.Clamp( innerAngle, 0, spot.ConeOuter );
			light = spot;
		}

		light.LightColor = color * brightness;

		// A stationary light's shadows are baked: Deadlock's shaders take them from the lightmaps' shadow channels, the
		// light probes and the precomputed shadow atlas, as the game does. A realtime shadow map would re-render the
		// world for it every frame (dl_midtown has 27, reaching up to 8000 units) for nothing they read.
		light.Shadows = entity.GetInt( "castshadows", 1 ) != 0 && !HasBakedShadows( entity );

		ApplyLightSettings( entity, light );
	}

	/// <summary>
	/// Whether the light's shadows are precomputed: a static light bakes all of it, and a stationary one bakes only
	/// its shadows.
	/// </summary>
	private static bool HasBakedShadows( MapEntity entity ) => entity.GetInt( "bakedshadowindex", entity.GetInt( "bakelightindex", -1 ) ) >= 0;

	private static bool IsRealtime( MapEntity entity )
	{
		var light2 = entity.Classname is "light_omni2" or "light_barn" or "light_rect";
		var directLight = entity.GetInt( "directlight", light2 ? 2 : 1 );
		var bakedShadowIndex = entity.GetInt( "bakedshadowindex", entity.GetInt( "bakelightindex", -1 ) );

		return directLight switch
		{
			2 or 3 => true,
			1 => bakedShadowIndex >= 0,
			_ => false,
		};
	}

	private static void ApplyLightSettings( MapEntity entity, Light light )
	{
		var contribution = (Light.LightContribution)0;
		if ( entity.GetInt( "renderdiffuse", 1 ) != 0 )
			contribution |= Light.LightContribution.Diffuse;
		if ( entity.GetInt( "renderspecular", 1 ) == 1 )
			contribution |= Light.LightContribution.Specular;
		if ( entity.GetInt( "rendertransmissive", 1 ) != 0 )
			contribution |= Light.LightContribution.Transmissive;

		light.Contribution = contribution;

		if ( entity.GetInt( "fog" ) != 0 )
		{
			light.FogMode = entity.GetInt( "fogshadows", -1 ) == 0 ? Light.FogInfluence.WithoutShadows : Light.FogInfluence.Enabled;
			// Source 2 light2 stores stops relative to the light. SceneLight takes a linear multiplier.
			if ( entity.Classname is "light_barn" or "light_rect" or "light_omni2" )
			{
				var strength = MathF.Pow( 2f, entity.GetFloat( "fogstrength", 0 ) ) * entity.GetFloat( "fogscale", 1 );
				light.FogStrength = float.IsFinite( strength ) ? MathF.Max( 0, strength ) : 1;
			}
			else
				light.FogStrength = entity.GetFloat( "fogstrength", 1 );
		}
		else
		{
			light.FogMode = Light.FogInfluence.Disabled;
		}

		light.Enabled = entity.GetBool( "enabled", true );
	}

	/// <summary>
	/// path_particle_rope, midtown's hanging cables: a rope of particles along the entity's Hammer path rows (the
	/// same rows the lane tracks read), drawn by the mount's rope renderer with the game's cable albedo. The effect
	/// the entities name, particles/entity/path_particle_cable_default.vpcf, is in no shipped archive — the game
	/// draws nothing for these either — so this stands in for the cable: particles at the entity's spacing and
	/// radius, coloured by the first path node colour when one is authored. The authored path runs taut (every
	/// slack is below 1, the rest-length multiplier the rope spring reads), so the curve's own handles carry the shape.
	/// </summary>
	private void AddPathParticleRope( MapEntity entity, GameObject gameObject )
	{
		var track = ReadLaneTrack( entity.GetString( "pathNodes" ), new Transform( Vector3.Zero, Rotation.Identity ),
			$"path_particle_rope '{entity.TargetName}'" );
		if ( track is not { Points.Count: >= 2 } )
			return;

		var spacing = MathF.Max( entity.GetFloat( "particle_spacing", 32 ), 1f );
		var length = 0f;
		for ( var index = 1; index < track.Points.Count; index++ )
			length += track.Points[index - 1].Distance( track.Points[index] );

		var count = Math.Clamp( (int)MathF.Ceiling( length / spacing ) + 1, 2, 128 );

		// The one rope that authors node colours starts at this steel gray.
		var tint = new Vector3( 0.11f, 0.11f, 0.118f );
		if ( entity.Values.TryGetValue( "pathNodeColors", out var colors ) && colors is object[] { Length: > 0 } rows
			&& rows[0] is object[] { Length: >= 3 } row )
			tint = new Vector3( KVValue.ToFloat( row[0] ), KVValue.ToFloat( row[1] ), KVValue.ToFloat( row[2] ) );

		var pointList = new ParticleKV();
		pointList["_class"] = new ParticleKV( "C_INIT_PointList" );
		pointList["m_nFieldOutput"] = new ParticleKV( (int)ParticleField.Position );
		pointList["m_bPlaceAlongPath"] = new ParticleKV( true );
		pointList["m_nNumPointsAlongPath"] = new ParticleKV( count );
		pointList["m_pointList"] = ParticleKV.Array( track.Points.Select( point =>
		{
			var entry = new ParticleKV();
			entry["m_nControlPoint"] = new ParticleKV( 0 );
			entry["m_bLocalCoords"] = new ParticleKV( true );
			entry["m_vOffset"] = Vector( point );
			return entry;
		} ) );

		var color = new ParticleKV();
		color["_class"] = new ParticleKV( "C_INIT_InitVec" );
		color["m_nOutputField"] = new ParticleKV( (int)ParticleField.Color );
		color["m_InputValue"] = Vector( tint );

		var renderer = new ParticleKV();
		renderer["_class"] = new ParticleKV( "C_OP_RenderRopes" );
		renderer["m_flTextureVWorldSize"] = Number( 64 );
		var textures = ParticleKV.Array();
		textures.Add( ParticleKV.Collection( new KeyValuePair<string, ParticleKV>[]
		{
			new( "m_hTexture", new ParticleKV( RopeTexture ) ),
		} ) );
		renderer["m_vecTexturesInput"] = textures;

		var definition = new ParticleKV();
		definition["m_nBehaviorVersion"] = new ParticleKV( ParticleFormatUpgrader.LatestBehaviorVersion );

		var emitters = ParticleKV.Array();
		emitters.Add( ParticleKV.Collection( new KeyValuePair<string, ParticleKV>[]
		{
			new( "_class", new ParticleKV( "C_OP_InstantaneousEmitter" ) ),
			new( "m_nParticlesToEmit", Number( count ) ),
		} ) );
		definition["m_Emitters"] = emitters;

		var initializers = ParticleKV.Array();
		initializers.Add( pointList );
		initializers.Add( Init( ParticleField.LifeDuration, 86400 ) );
		initializers.Add( Init( ParticleField.Radius, entity.GetFloat( "radius", 4 ) ) );
		initializers.Add( color );
		definition["m_Initializers"] = initializers;

		var renderers = ParticleKV.Array();
		renderers.Add( renderer );
		definition["m_Renderers"] = renderers;

		var effect = gameObject.Components.Create<DeadlockParticleEffect>( false );
		effect.Particle = new DeadlockParticleSystem
		{
			Definition = new global::Deadlock.Particles.ParticleSystem( RopeEffect, definition, ParticleFormatUpgrader.LatestFormat ),
		};
		effect.StartActive = entity.GetBool( "start_active", true );
		effect.Enabled = true;
	}

	/// <summary>The game's cable albedo, from the white cable material its own cable renderer reads.</summary>
	private const string RopeTexture = "materials/particle/cables/white_cable_material_vmat_g_tcolor_a00ef19e.vtex";
	private const string RopeEffect = "particles/entity/path_particle_cable_default.vpcf";

	private static ParticleKV Number( float value )
	{
		var provider = new ParticleKV();
		provider["m_nType"] = new ParticleKV( "PF_TYPE_LITERAL" );
		provider["m_flLiteralValue"] = new ParticleKV( value );
		return provider;
	}

	private static ParticleKV Vector( Vector3 value )
	{
		var provider = new ParticleKV();
		provider["m_nType"] = new ParticleKV( "PVEC_TYPE_LITERAL" );
		var literal = ParticleKV.Array();
		literal.Add( new ParticleKV( value.x ) );
		literal.Add( new ParticleKV( value.y ) );
		literal.Add( new ParticleKV( value.z ) );
		provider["m_vLiteralValue"] = literal;
		return provider;
	}

	private static ParticleKV Init( ParticleField field, float value )
	{
		var initializer = new ParticleKV();
		initializer["_class"] = new ParticleKV( "C_INIT_InitFloat" );
		initializer["m_nOutputField"] = new ParticleKV( (int)field );
		initializer["m_InputValue"] = Number( value );
		return initializer;
	}

	private static void AddSpawnPoint( MapEntity entity, GameObject gameObject )
	{
		var spawn = gameObject.Components.Create<SpawnPoint>();
		int team = entity.GetInt( "teamnumber" );

		// Deadlock's teams: 2 is the Amber Hand, 3 the Sapphire Flame.
		spawn.Color = team switch
		{
			2 => new Color( 1f, 0.6f, 0.1f ),
			3 => new Color( 0.2f, 0.45f, 1f ),
			_ => spawn.Color,
		};

		// The sandbox puts a joining player on the first marker of the highest priority that nothing stands on,
		// so the priority carries the side: a pawn with no hero plays on the sandbox team, and a draw across all
		// thirteen of Midtown's markers lands a player in the other team's base, where its guardians shoot them.
		spawn.Priority = team == DeadlockLaneRoutes.SandboxTeam ? 1 : 0;
	}

	/// <summary>
	/// A blackbody colour, ported from ValveResourceFormat's approximation.
	/// </summary>
	private static Color ColorTemperature( float kelvin )
	{
		var t = kelvin / 100f;
		var red = t > 66f ? 329.69873f * MathF.Pow( t - 60f, -0.13320476f ) : 255f;
		var green = t > 66f ? 288.12216f * MathF.Pow( t - 60f, -0.075514846f ) : 99.4708f * MathF.Log( t ) - 161.11957f;
		var blue = t < 66f ? 138.51773f * MathF.Log( t - 10f ) - 305.0448f : 255f;

		static float Channel( float value ) => float.IsNaN( value ) ? 0 : Math.Clamp( value, 0, 255 ) / 255f;

		return new Color( Channel( red ), Channel( green ), Channel( blue ) );
	}
}

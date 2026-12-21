using System;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// The map's fog, on s&amp;box's Source 2 fog: env_gradient_fog's distance and height fog, env_cubemap_fog's fog
	/// coloured by the sky, and volumetric fog lit by the fog irradiance the map compiler baked, in the volumes the map
	/// gives it. The controller's scattering and indirect strength are separate camera inputs.
	/// </summary>
	private void BuildFog( IReadOnlyList<(MapEntity Entity, GameObject GameObject)> entities )
	{
		var controller = entities.Where( x => x.Entity.Classname.Equals( "env_volumetric_fog_controller", StringComparison.OrdinalIgnoreCase ) && !x.Entity.GetBool( "StartDisabled" ) )
			.OrderByDescending( x => x.Entity.GetBool( "IsMaster" ) )
			.FirstOrDefault();
		var controllerTint = Color.White;

		if ( controller.Entity is { } controllerEntity )
		{
			controllerTint = ReadColor( controllerEntity, "TintColor", [255, 255, 255] );
			var indirectEnabled = controllerEntity.GetBool( "IndirectEnabled", true );
			var fog = controller.GameObject.Components.Create<VolumetricFogController>();
			if ( indirectEnabled )
				fog.BakedFogTexture = Host.LoadTexture( controllerEntity.GetString( "fogirradiancevolume" ) );

			var cameraEffect = controller.GameObject.Components.Create<DeadlockVolumetricFog>();
			cameraEffect.DrawDistance = controllerEntity.GetFloat( "DrawDistance", 4096 );
			cameraEffect.FadeInStart = controllerEntity.GetFloat( "FadeInStart", 64 );
			cameraEffect.FadeInEnd = controllerEntity.GetFloat( "FadeInEnd", 256 );
			cameraEffect.Anisotropy = controllerEntity.GetFloat( "Anisotropy", 1 );
			cameraEffect.Scattering = controllerEntity.GetFloat( "FogStrength", 1 );
			cameraEffect.IndirectStrength = indirectEnabled ? controllerEntity.GetFloat( "IndirectStrength", 1 ) : 0;
		}

		foreach ( var (entity, gameObject) in entities )
		{
			if ( entity.GetBool( "StartDisabled" ) )
				continue;

			switch ( entity.Classname.ToLowerInvariant() )
			{
				case "env_volumetric_fog_volume":
				{
					var volume = gameObject.Components.Create<VolumetricFogVolume>();
					volume.Bounds = new BBox( ReadVector( entity, "box_mins", -64 ), ReadVector( entity, "box_maxs", 64 ) );
					volume.Strength = entity.GetFloat( "FogStrength", 1 );
					volume.FalloffExponent = entity.GetFloat( "FalloffExponent", 1 );
					volume.Color = entity.GetBool( "OverrideTintColor", entity.Has( "TintColor" ) )
						? ReadColor( entity, "TintColor", [255, 255, 255] )
						: controllerTint;
					break;
				}

				case "env_gradient_fog":
					AddGradientFog( entity, gameObject );
					break;

				case "env_cubemap_fog":
					AddCubemapFog( entity, gameObject, entities );
					break;

				case "env_fog_controller":
					AddFogController( entity, gameObject );
					break;
			}
		}
	}

	/// <summary>
	/// Fog by distance from the camera and height, the height fog running from fogstartheight to fogendheight.
	/// </summary>
	private static void AddGradientFog( MapEntity entity, GameObject gameObject )
	{
		var startHeight = entity.GetFloat( "fogstartheight" );
		var endHeight = entity.GetFloat( "fogendheight", startHeight + 1 );

		// s&box's gradient fog starts at its GameObject's height.
		var holder = new GameObject( true, "gradient fog" );
		holder.SetParent( gameObject, false );
		holder.WorldPosition = gameObject.WorldPosition.WithZ( startHeight );

		var strength = entity.GetFloat( "fogstrength", 1 );
		var color = ReadColor( entity, "fogcolor", [255, 255, 255] );

		var fog = holder.Components.Create<GradientFog>();
		fog.Color = new Color( color.r * strength, color.g * strength, color.b * strength, entity.GetFloat( "fogmaxopacity", 1 ) );
		fog.StartDistance = entity.GetFloat( "fogstart" );
		fog.EndDistance = entity.GetFloat( "fogend" );
		fog.FalloffExponent = entity.GetFloat( "fogfalloffexponent", 1 );
		fog.Height = endHeight - startHeight;
		fog.VerticalFalloffExponent = entity.GetFloat( "fogverticalexponent", 1 );
	}

	/// <summary>
	/// env_fog_controller, the classic distance fog. Spawnflags 1 marks the master, the controller players listen to
	/// at start; its fog renders only while enabled (its TurnOn input), and both shipped maps author fogenable off —
	/// their haze comes from the gradient, cubemap and volumetric fog above — so a disabled controller sets nothing.
	/// The master carries no height keys, so its band is drawn well past the map in both directions to keep the
	/// height factor out of the way. The second controller per map (the game's white blinded-state fog, driven by
	/// inputs) and the scattering, blendtobackground and locallightscale keys have no s&amp;box fog to map onto.
	/// </summary>
	private static void AddFogController( MapEntity entity, GameObject gameObject )
	{
		if ( !entity.GetBool( "fogenable" ) || (entity.GetInt( "spawnflags" ) & 1) == 0 )
			return;

		// s&box's gradient fog reads its heights off its GameObject, like AddGradientFog's holder.
		var holder = new GameObject( true, "fog controller" );
		holder.SetParent( gameObject, false );
		holder.WorldPosition = gameObject.WorldPosition - Vector3.Up * 65536;

		var fog = holder.Components.Create<GradientFog>();
		var color = ReadColor( entity, "fogcolor", [255, 255, 255] ) * entity.GetFloat( "HDRColorScale", 1 );
		fog.Color = new Color( color.r, color.g, color.b, entity.GetFloat( "fogmaxdensity", 1 ) );
		fog.StartDistance = entity.GetFloat( "fogstart" );
		fog.EndDistance = entity.GetFloat( "fogend" );
		fog.FalloffExponent = entity.GetFloat( "fogexponent", 1 );
		fog.Height = 131072;
	}

	/// <summary>
	/// Fog that fades the distance into the sky, sampled from the sky's cubemap at its exposure.
	/// </summary>
	private void AddCubemapFog( MapEntity entity, GameObject gameObject, IReadOnlyList<(MapEntity Entity, GameObject GameObject)> entities )
	{
		var fog = gameObject.Components.Create<CubemapFog>();

		// Without an explicit material s&box samples the first sky in the scene, which may belong to the host map.
		var source = entity.GetInt( "cubemapfogsource" );
		var tint = Color.White;
		string skyMaterial = null;
		if ( source == 1 )
		{
			var target = entity.GetString( "cubemapfogskyentity", "" );
			var sky = entities.FirstOrDefault( x => x.Entity.Classname.Equals( "env_sky", StringComparison.OrdinalIgnoreCase )
				&& !x.Entity.GetBool( "StartDisabled" ) && x.Entity.TargetName.Equals( target, StringComparison.OrdinalIgnoreCase ) );
			skyMaterial = sky.Entity?.GetString( "skyname" );
			if ( sky.GameObject?.Components.Get<SkyBox2D>() is { } skybox && skybox.SkyMaterial?.GetTexture( "g_tSkyTexture" ) is not null )
			{
				fog.Sky = skybox.SkyMaterial;
				tint = skybox.Tint;
			}
		}
		else if ( source == 2 )
		{
			skyMaterial = entity.GetString( "cubemapfogskymaterial" );
			if ( !string.IsNullOrEmpty( skyMaterial ) )
				fog.Sky = Host.LoadMaterial( skyMaterial );
		}

		// The sky material's exposure, which the fog sees the sky at too.
		var exposure = 1f;
		if ( !string.IsNullOrEmpty( skyMaterial ) && Host.FileExists( CompiledWorld.NormalizePath( skyMaterial ) + "_c" ) )
		{
			var material = new CompiledMaterial( Host.ReadFile( CompiledWorld.NormalizePath( skyMaterial ) + "_c" ) );
			exposure = MathF.Pow( 2, material.GetFloat( "g_flBrightnessExposureBias" ) + material.GetFloat( "g_flRenderOnlyExposureBias" ) );
		}

		fog.Tint = tint * new Color( exposure, exposure, exposure );

		// s&box takes a blur and biases the cubemap's mip by one minus it.
		fog.Blur = 1 - entity.GetFloat( "cubemapfoglodbiase" );
		fog.StartDistance = entity.GetFloat( "cubemapfogstartdistance" );
		fog.EndDistance = entity.GetFloat( "cubemapfogenddistance", 4096 );
		fog.FalloffExponent = entity.GetFloat( "cubemapfogfalloffexponent", 1 );
		fog.HeightStart = entity.GetFloat( "cubemapfogheightstart" );
		fog.HeightWidth = entity.GetFloat( "cubemapfogheightwidth" );
		fog.HeightExponent = entity.GetFloat( "cubemapfogheightexponent", 1 );
	}
}

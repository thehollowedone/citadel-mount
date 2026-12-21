using Deadlock;
using Sandbox.Volumes;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// post_processing_volume: a post process volume with Deadlock's tonemapping, bloom and vignette from its .vpost,
	/// and the exposure range the entity fixes. The master volume covers the whole map.
	/// </summary>
	private void AddPostProcessing( MapEntity entity, GameObject gameObject )
	{
		var master = entity.GetBool( "master" );
		BBox? bounds = null;
		if ( !master )
		{
			var brush = LoadModel( GetEntityModel( entity ).Path );
			if ( brush is not null )
			{
				var box = brush.MeshCount == 0 ? brush.PhysicsBounds : brush.Bounds;
				if ( box.Size.x > 0 && box.Size.y > 0 && box.Size.z > 0 )
					bounds = box;
			}

			if ( bounds is null )
				return;
		}

		var volume = gameObject.Components.Create<PostProcessVolume>();
		volume.Priority = master ? 0 : 1;
		volume.SceneVolume = bounds is { } localBounds
			? new SceneVolume { Type = SceneVolume.VolumeTypes.Box, Box = localBounds }
			: new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };

		var effect = gameObject.Components.Create<DeadlockPostProcess>();

		if ( entity.GetBool( "enableexposure", true ) )
		{
			var minimum = entity.GetFloat( "minlogexposure" );
			var maximum = MathF.Max( minimum, entity.GetFloat( "maxlogexposure" ) );
			if ( float.IsFinite( minimum ) && float.IsFinite( maximum ) )
			{
				if ( maximum > minimum )
				{
					// A localized meter can sit inside a larger fixed-exposure region.
					if ( !master )
					{
						volume.Priority = 2;
						volume.BlendDistance = 0f;
					}
					effect.AdaptiveExposureMinimum = minimum;
					effect.AdaptiveExposureMaximum = maximum;
					effect.AdaptiveExposureRate = entity.GetFloat( "exposurespeedup", 1f );
				}
				else
				{
					effect.Exposure = minimum;
				}
			}
		}

		effect.Exposure += entity.GetFloat( "exposurecompensation" );

		var path = CompiledWorld.NormalizePath( entity.GetString( "postprocessing", "" ) );
		if ( path.Length == 0 || !Host.FileExists( path + "_c" ) )
			return;

		var data = new ResourceFile( Host.ReadFile( path + "_c" ) ).ReadKeyValues( "DATA" );
		if ( data is null )
			return;

		if ( data.GetBool( "m_bHasTonemapParams" ) && data.GetObject( "m_toneMapParams" ) is { } tonemap )
		{
			effect.ExposureBias = tonemap.GetFloat( "m_flExposureBias" );
			effect.ShoulderStrength = tonemap.GetFloat( "m_flShoulderStrength" );
			effect.LinearStrength = tonemap.GetFloat( "m_flLinearStrength" );
			effect.LinearAngle = tonemap.GetFloat( "m_flLinearAngle" );
			effect.ToeStrength = tonemap.GetFloat( "m_flToeStrength" );
			effect.ToeNumerator = tonemap.GetFloat( "m_flToeNum" );
			effect.ToeDenominator = tonemap.GetFloat( "m_flToeDenom" );
			effect.WhitePoint = tonemap.GetFloat( "m_flWhitePoint" );
		}

		if ( data.GetBool( "m_bHasBloomParams" ) && data.GetObject( "m_bloomParams" ) is { } bloom )
		{
			effect.BloomMode = bloom.GetString( "m_blendMode" ) == "BLOOM_BLEND_SCREEN" ? DeadlockPostProcess.BloomBlend.Screen : DeadlockPostProcess.BloomBlend.Add;
			// Prefer the lower-energy HDR profile on maps that supply one. Preserve
			// explicit zeroes and fall back to the legacy fields on older maps.
			effect.BloomStrength = bloom.GetFloat( "m_flComputeBloomStrength", bloom.GetFloat( "m_flBloomStrength" ) );
			effect.BloomThreshold = bloom.GetFloat( "m_flComputeBloomThreshold", bloom.GetFloat( "m_flBloomThreshold", 1 ) );
			effect.BloomEffectsScale = bloom.GetFloat( "m_flComputeBloomEffectsScale", 1 );
			effect.BloomRadius = bloom.GetFloat( "m_flComputeBloomRadius", 0 );
			effect.BloomThresholdWidth = bloom.GetFloat( "m_flBloomThresholdWidth", 0.999f );

			if ( bloom.GetFloatArray( "m_flBlurWeight" ) is { Length: > 0 } weights )
				effect.BloomWeights = [.. weights];
		}
		else
		{
			effect.BloomStrength = 0;
		}

		if ( data.GetBool( "m_bHasVignetteParams" ) && data.GetObject( "m_vignetteParams" ) is { } vignette )
		{
			var center = vignette.GetFloatArray( "m_vCenter" );
			var tint = vignette.GetFloatArray( "m_vColorTint" );

			effect.VignetteStrength = vignette.GetFloat( "m_flVignetteStrength" );
			effect.VignetteCenter = center.Length >= 2 ? new Vector2( center[0], center[1] ) : Vector2.Zero;
			effect.VignetteRadius = vignette.GetFloat( "m_flRadius" );
			effect.VignetteRoundness = vignette.GetFloat( "m_flRoundness" );
			effect.VignetteFeather = vignette.GetFloat( "m_flFeather" );
			effect.VignetteTint = tint.Length >= 3 ? new Color( tint[0], tint[1], tint[2] ) : Color.White;
		}
		else
		{
			effect.VignetteStrength = 0;
		}
	}
}

using System;

namespace Deadlock;

public sealed partial class DeadlockParticleLights
{
	public const string MapLightTag = "deadlock_map_light";

	private readonly (float Distance, DeadlockParticleLightGpu Light)[] _sandboxLights = new (float, DeadlockParticleLightGpu)[16];

	// Ordinary Sandbox lights already exist in the scene. Give the mounted shaders the nearest
	// ones without creating another light, displacing particle lights or sorting the whole scene.
	private void CollectSandboxLights( Transform map, float scale )
	{
		var limit = Math.Min( MaxLights - _gpu.Count, _sandboxLights.Length );
		if ( limit <= 0 )
			return;

		var eye = Scene.Camera?.WorldPosition ?? map.Position;
		var count = 0;
		foreach ( var source in Scene.GetAllComponents<Light>() )
		{
			if ( !source.Active || source.GameObject.Tags.Has( MapLightTag ) ||
				(source.Contribution & Light.LightContribution.Diffuse) == 0 )
				continue;

			var distance = (source.WorldPosition - eye).LengthSquared;
			if ( !float.IsFinite( distance ) || (count == limit && distance >= _sandboxLights[count - 1].Distance) )
				continue;

			if ( !TrySandboxLight( source, map, scale, out var light ) )
				continue;

			var index = Math.Min( count, limit - 1 );
			while ( index > 0 && distance < _sandboxLights[index - 1].Distance )
			{
				_sandboxLights[index] = _sandboxLights[index - 1];
				index--;
			}
			_sandboxLights[index] = (distance, light);
			count = Math.Min( count + 1, limit );
		}

		for ( var i = 0; i < count; i++ )
			_gpu.Add( _sandboxLights[i].Light );
	}

	private static bool TrySandboxLight( Light source, Transform map, float scale, out DeadlockParticleLightGpu light )
	{
		light = default;
		var color = source.LightColor * source.Intensity;
		if ( !float.IsFinite( color.r + color.g + color.b ) || (color.r <= 0 && color.g <= 0 && color.b <= 0) )
			return false;

		float radius, quadratic;
		var linear = 0f;
		var constant = 0f;
		light.Fade = new Vector4( 1f, 0f, 1f, 0f );
		switch ( source )
		{
			case PointLight point:
				radius = point.Radius;
				quadratic = MathF.Max( point.Attenuation, 0f ) / 10000f;
				linear = MathF.Max( point.LinearAttenuation, 0f ) / 100f;
				constant = MathF.Max( point.ConstantAttenuation, 0f );
				break;
			// Leave cookie sampling and flashlight shadows to DeadlockFlashlights.
			case SpotLight spot when spot.Cookie is not { IsValid: true }:
				radius = spot.Radius;
				quadratic = MathF.Max( spot.Attenuation, 0f ) / 10000f;
				if ( spot.ConeOuter <= 0f || !float.IsFinite( spot.ConeOuter + spot.ConeInner ) )
					return false;

				// The shader dots the lamp's forward vector with the direction *toward* the lamp.
				var outer = MathF.Cos( spot.ConeOuter * MathF.PI / 180f );
				var inner = MathF.Cos( Math.Clamp( spot.ConeInner, 0f, spot.ConeOuter ) * MathF.PI / 180f );
				var width = MathF.Max( inner - outer, 1e-6f );
				light.Fade = new Vector4( 1f, 0f, -outer / width, -1f / width );
				light.Direction = new Vector4( map.Rotation.Inverse * source.WorldRotation.Forward, 0f );
				break;
			default:
				return false;
		}

		// Sandbox attenuation coefficients use hundreds of world units. Subtract the contribution
		// at the radius before changing distance units to map space, preserving constant lights.
		var edge = (quadratic * radius + linear) * radius + constant;
		if ( radius <= 0f || !float.IsFinite( edge ) || !float.IsFinite( radius * scale ) )
			return false;

		var bias = (quadratic > 0f || linear > 0f) && edge > 0f ? 1f / edge : 0f;
		var specular = (source.Contribution & Light.LightContribution.Specular) != 0 ? 1f : 0f;
		light.Position = new Vector4( map.PointToLocal( source.WorldPosition ), radius * scale );
		light.Color = new Vector4( color.r, color.g, color.b, specular );
		light.Falloff = new Vector4( quadratic / (scale * scale), linear / scale, constant, bias );
		return true;
	}
}

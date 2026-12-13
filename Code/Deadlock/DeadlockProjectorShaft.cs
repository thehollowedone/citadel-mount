using System;
using Deadlock.Particles.Renderers;

namespace Deadlock;

/// <summary>
/// The Watch lens is visible even with volumetric fog disabled. Draw the
/// light scattered between the lens and the measured screen as one soft,
/// depth-tested ribbon. The native spot still lights nearby Sandbox props.
/// </summary>
[Hide]
public sealed partial class DeadlockProjectorShaft : Component, Component.ExecuteInEditor
{
	[Property] public float Distance { get; set; }
	[Property] public float Radius { get; set; }

	private readonly ParticleQuadBuffer quads = new();
	private readonly RenderAttributes attributes = new();
	private SceneCustomObject shaft;
	private Material material;
	private SpotLight lamp;

	protected override void OnEnabled()
	{
		lamp = GetComponent<SpotLight>();
		if ( Distance <= 0 || Radius <= 0 || !lamp.IsValid() ) return;

		material = Material.FromShader( ParticleFunctionRenderer.ShaderPath );
		attributes.Set( "BlendMode", 1 );
		attributes.Set( "LayerCount", 0 );
		attributes.Set( "DiffuseAmount", 0f );
		attributes.Set( "SelfIllumAmount", 1f );
		attributes.Set( "GammaCorrectVertexColors", 0 );
		shaft = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw };
		shaft.Flags.CastShadows = false;
		shaft.Flags.IsOpaque = false;
		shaft.Flags.IsTranslucent = true;
		OnPreRender();
	}

	protected override void OnPreRender()
	{
		if ( shaft is null ) return;
		shaft.RenderingEnabled = lamp.IsValid() && lamp.Active && lamp.FogStrength > 0;
		shaft.Transform = WorldTransform;
		shaft.Bounds = BBox.FromPositionAndSize( WorldPosition + WorldRotation.Forward * (Distance * .5f), Distance + 2 * Radius );
	}

	protected override void OnDisabled()
	{
		shaft?.Delete();
		shaft = null;
		quads.Dispose();
	}

	private void Draw( SceneObject obj )
	{
		if ( Graphics.LayerType != SceneLayerType.Translucent || !material.IsValid() ) return;

		var start = obj.Transform.Position;
		var direction = obj.Transform.Rotation.Forward;
		var side = Vector3.Cross( direction, (Graphics.CameraTransform.Position - start).Normal );
		if ( side.LengthSquared < .0001f ) return;
		side = side.Normal;

		// A narrow hot core near the lens widens and dims towards the canvas.
		const int bands = 12;
		const int steps = 6;
		var vertices = quads.Begin( bands * steps );
		int cursor = 0;
		for ( int i = 0; i < steps; ++i )
		{
			var a = Sample( i, 0 );
			var b = Sample( i + 1, 0 );
			for ( int j = 1; j <= bands; ++j )
			{
				vertices[cursor++] = a;
				vertices[cursor++] = b;
				vertices[cursor++] = b = Sample( i + 1, j );
				vertices[cursor++] = a = Sample( i, j );
			}
		}
		quads.Draw( bands * steps, material, attributes );

		DeadlockParticleVertex Sample( int step, int band )
		{
			var t = step / (float)steps;
			var u = 2f * band / bands - 1f;
			var edge = 1 - u * u;
			return new()
			{
				Position = start + direction * (Distance * t) + side * (u * (3 + (Radius - 3) * t)),
				Color = new Vector4( 1f, .79f, .42f, .16f * edge * edge / (1 + 3 * t) )
			};
		}
	}
}

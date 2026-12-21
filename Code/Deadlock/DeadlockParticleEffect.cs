using System;
using Deadlock.Particles;
using Deadlock.Particles.Renderers;

namespace Deadlock;

/// <summary>
/// Plays a Deadlock particle system: simulates it the way the game does (a port of ValveResourceFormat's particle
/// simulation) and draws its sprites, trails and ropes with <c>deadlock_particle.shader</c>, lit by the map's
/// Deadlock lighting.
/// </summary>
/// <remarks>
/// Control point 0 is this GameObject unless <see cref="ControlPoints"/> names another. Control points follow the
/// GameObjects they're bound to, as an info_particle_system's cpoint keys make them.
/// </remarks>
[Title( "Deadlock Particle Effect" ), Category( "Deadlock" ), Icon( "auto_awesome" )]
public sealed partial class DeadlockParticleEffect : Component, Component.ExecuteInEditor
{
	/// <summary>The longest step one frame simulates, so a hitch doesn't throw particles across the map.</summary>
	private const float MaxFrameTime = 0.1f;

	/// <summary>The particle system to play, e.g. <c>mount://citadel/particles/foo.vpcf</c>.</summary>
	[Property]
	public DeadlockParticleSystem Particle
	{
		get => particle;
		set
		{
			if ( particle == value )
				return;

			particle = value;
			Restart();
		}
	}

	private DeadlockParticleSystem particle;

	/// <summary>Whether the effect plays as soon as it's enabled.</summary>
	[Property] public bool StartActive { get; set; } = true;

	/// <summary>Starts the effect over once everything it emitted has died.</summary>
	[Property] public bool Loop { get; set; }
	internal bool BurstAtAnchor { get; set; }

	/// <summary>
	/// Whether the effect draws what it simulates. Particles keep living while it is off, so switching it back on shows
	/// the effect mid-flight instead of restarting it: a lamp-lighting shaft that follows its lamp's strobe.
	/// </summary>
	internal bool Drawn { get; set; } = true;
	internal int? DirectionControlPoint { get; set; }
	internal Action<ParticleSystemSimulation> PrepareSnapshot { get; set; }
	internal Action<ParticleSystemSimulation> ApplySnapshotPose { get; set; }

	/// <summary>
	/// The GameObjects control points follow, by control point: element 0 places the whole effect and defaults to this
	/// GameObject. Unset ones stay where the system puts them.
	/// </summary>
	[Property] public List<GameObject> ControlPoints { get; set; } = [];

	/// <summary>
	/// Fixed control point values, set after the bound ones: an info_particle_system's data vector, tint colour (0 to
	/// 255) and literal positions.
	/// </summary>
	[Property] public List<DeadlockControlPointValue> ControlPointValues { get; set; } = [];

	/// <summary>Whether the effect plays in the editor's scene view too, not only in play mode.</summary>
	[Property] public bool PlayInEditor { get; set; } = true;

	private ParticleSystemSimulation simulation;
	private float nextCarve;
	private float carveAngle;
	private ParticleSystemRenderer renderer;
	private SceneCustomObject sceneObject;
	private bool playing;
	private bool draining;
	private bool started;
	private bool sleeping;
	private DeadlockSnowSurface[] snowFields;
	private Vector3 boundsMin, boundsMax;
	private bool boundsSet;
	// The render thread publishes position and orientation as one pose, including editor views.
	private readonly object viewLock = new();
	private Transform? lastCamera;

	// Set when a view draws the effect (on the render thread); like the game, an effect left undrawn for its
	// system's sleep time stops simulating until it's drawn again.
	private bool drawn;
	private float undrawnTime;

	/// <summary>Whether the effect is playing and still has something to show or emit.</summary>
	public bool IsPlaying => playing && simulation is not null && !simulation.IsFinished();

	/// <summary>Whether the effect is mid-simulation: playing, created, and not asleep for want of a draw.</summary>
	internal bool Simulating => playing && simulation is not null && !sleeping && !simulation.IsFinished();

	/// <summary>Whether the effect has come to rest: no draw for its system's sleep time, so it steps nothing.</summary>
	internal bool Sleeping => playing && sleeping;

	protected override void OnEnabled()
	{
		playing = StartActive;
		draining = false;
		undrawnTime = 0;
		started = false;
		boundsSet = false;

		sceneObject = new SceneCustomObject( Scene.SceneWorld )
		{
			RenderOverride = Render,
		};

		sceneObject.Flags.CastShadows = false;
		sceneObject.Flags.IsOpaque = true;
		sceneObject.Flags.IsTranslucent = true;

		Scene?.GetSystem<DeadlockParticleLights>()?.Track( this );
	}

	protected override void OnDisabled()
	{
		Scene?.GetSystem<DeadlockParticleLights>()?.Untrack( this );

		sceneObject?.Delete();
		sceneObject = null;

		Release();
	}

	/// <summary>
	/// Starts the effect from the beginning.
	/// </summary>
	public void Play()
	{
		Restart();
		playing = true;
	}

	/// <summary>
	/// Stops emitting; what's alive plays out, and the system's endcap runs.
	/// </summary>
	public void StopEmission()
	{
		if ( !playing || draining ) return;
		if ( simulation is null )
		{
			// A trigger can close between Play and the first simulation tick.
			playing = false;
			return;
		}

		draining = true;
		simulation.Stop();
		simulation.PlayEndCap();
	}

	/// <summary>
	/// Stops the effect and removes its particles.
	/// </summary>
	public void Stop()
	{
		playing = false;
		Release();
	}

	private void Restart()
	{
		if ( draining ) playing = false;
		draining = false;
		undrawnTime = 0;
		Release();
		started = false;
	}

	private void Release()
	{
		renderer?.Dispose();
		renderer = null;
		simulation = null;
		nextCarve = 0;
	}

	private bool ShouldRun => playing && (Game.IsPlaying || PlayInEditor);

	protected override void OnUpdate()
	{
		// Things drawing can't do itself, as it happens on the render thread.
		ParticleQuadBuffer.ReleaseOutgrown();
		ParticleFunctionRenderer.PrepareMaterial();

		if ( !ShouldRun )
		{
			if ( simulation is not null )
				Release();

			return;
		}

		// Built on the first update rather than on enable, so a scene that only loads and saves this (like the
		// mount building a map) doesn't load the system.
		if ( simulation is null && !started )
			Create();
		else if ( simulation is not null )
			PlaceControlPoints();

		if ( simulation is null )
			return;

		var frameTime = MathF.Min( Time.Delta, MaxFrameTime );

		undrawnTime = drawn ? 0f : undrawnTime + Time.Delta;
		drawn = false;
		var asleep = !draining && undrawnTime > simulation.NoDrawTimeToGoToSleep;
		sleeping = asleep;

		if ( frameTime > 0f && !asleep )
		{
			using var cost = DeadlockFrameCost.Measure( DeadlockFrameCost.Scope.Particles );

			Transform? view;
			lock ( viewLock )
				view = lastCamera;
			var camera = view ?? Scene.Camera?.WorldTransform ?? new Transform( WorldPosition, Rotation.Identity );
			var rotation = camera.Rotation;
			simulation.RenderState.CameraRotation = new System.Numerics.Quaternion( rotation.x, rotation.y, rotation.z, rotation.w );
			simulation.SetCameraPosition( camera.Position );
			simulation.Update( frameTime, Time.Now );
			ApplySnapshotPose?.Invoke( simulation );
			if ( !draining && particle?.Carver is { } carver && Time.Now >= nextCarve ) CarveSnow( carver );
			renderer.Act( camera.Position, true );
		}

		UpdateBounds();

		if ( simulation.IsFinished() )
		{
			if ( Loop && !draining )
			{
				simulation.Replay();
				nextCarve = 0;
			}
			else
				playing = false;
		}
	}

	private void Create()
	{
		started = true;

		var resource = Particle;
		if ( resource?.Definition is null )
			return;

		try
		{
			var files = new ParticleResourceFiles();
			simulation = new ParticleSystemSimulation( resource.Definition, files, ParticleLog.Instance );
			PrepareSnapshot?.Invoke( simulation );
			simulation.RenderState.BurstAtAnchor = BurstAtAnchor;
			simulation.RenderState.DirectionControlPoint = DirectionControlPoint;
			simulation.RenderState.Collision = new ParticleSceneCollision( Scene );
			simulation.RenderState.BonePose = ResolveBonePose;
			simulation.RenderState.ModelPoint = ResolveModelPoint;

			// The first update starts it, with the control points placed.
			renderer = new ParticleSystemRenderer( simulation, resource, files, ParticleLog.Instance, Scene.SceneWorld );

			// Subscribe the scene object only to the passes something in the system draws in: a card system
			// has no opaque draw, and the scene would otherwise submit it for one every frame. A system with
			// no draw renderer at all keeps the translucent callback, which is what marks it as drawn.
			var drawsOpaque = renderer.DrawsOpaque;
			var drawsTranslucent = renderer.DrawsTranslucent;
			sceneObject.Flags.IsOpaque = drawsOpaque;
			sceneObject.Flags.IsTranslucent = drawsTranslucent || !(drawsOpaque || drawsTranslucent);

			PlaceControlPoints();

			foreach ( var value in ControlPointValues )
			{
				if ( value.ControlPoint is >= 0 and < 64 )
					simulation.GetControlPoint( value.ControlPoint ).Position = value.Value;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{GameObject.Name}: particle system '{resource.ResourcePath}' failed to start: {e.Message}" );
			Release();
		}
	}

	/// <summary>
	/// Adds the lights the effect's light renderers placed at its last step.
	/// </summary>
	internal void CollectLights( List<ParticleLight> output )
	{
		if ( renderer is not null && IsPlaying )
			renderer.CollectLights( output );
	}

	private void CarveSnow( SnowCarver profile )
	{
		if ( nextCarve == 0 ) carveAngle = profile.RandomRotation ? Random.Shared.NextSingle() * MathF.Tau : 0;
		nextCarve = Time.Now + .05f;
		var cp = simulation.GetControlPoint( profile.PositionPoint );
		if ( profile.PositionPoint != 0 && cp.ChangeTime < 0 ) return;
		float radius = profile.Scale;
		if ( profile.RadiusPoint >= 0 )
		{
			var input = simulation.GetControlPoint( profile.RadiusPoint );
			if ( input.ChangeTime < 0 ) return;
			radius *= input.Position.X;
		}
		if ( !float.IsFinite( radius ) || radius <= 0 ) return;
		float angle = profile.RandomRotation ? carveAngle : MathF.Atan2( cp.Orientation.Y, cp.Orientation.X );

		// A map's snow fields outlive every effect that carves them: scan once, not once a carve.
		snowFields ??= [.. Scene.GetAllComponents<DeadlockSnowSurface>()];
		foreach ( var field in snowFields )
			if ( field.IsValid() && field.Active ) field.Carve( cp.Position, Math.Min( 512, radius ), profile, angle );
		if ( !profile.Follow ) nextCarve = float.PositiveInfinity;
	}

	private void PlaceControlPoints()
	{
		var origin = ControlPoints.Count > 0 && ControlPoints[0] is { IsValid: true } placed ? placed : GameObject;
		SetControlPoint( 0, origin.WorldTransform );

		for ( var i = 1; i < ControlPoints.Count && i < 64; i++ )
		{
			if ( ControlPoints[i] is { IsValid: true } target )
				SetControlPoint( i, target.WorldTransform );
		}
	}

	private void SetControlPoint( int index, Transform transform )
	{
		var controlPoint = simulation.GetControlPoint( index );
		controlPoint.Position = transform.Position;

		var rotation = transform.Rotation;
		controlPoint.Orientation = rotation.Forward;
		controlPoint.Rotation = System.Numerics.Quaternion.Normalize( new System.Numerics.Quaternion( rotation.x, rotation.y, rotation.z, rotation.w ) );
	}

	private void UpdateBounds()
	{
		if ( sceneObject is null )
			return;

		var local = simulation.LocalBoundingBox;
		var origin = simulation.MainControlPoint.Position;

		// Systems without bounds of their own draw from anywhere.
		var box = local.Min.X <= -1e30f || local.Max.X >= 1e30f
			? BBox.FromPositionAndSize( WorldPosition, 1e7f )
			: new BBox( local.Min + origin, local.Max + origin );

		// A bound written every frame re-sorts the object in the scene's culling structure every frame.
		if ( boundsSet && box.Mins == boundsMin && box.Maxs == boundsMax )
			return;

		boundsMin = box.Mins;
		boundsMax = box.Maxs;
		boundsSet = true;
		sceneObject.Bounds = box;
	}

	private void Render( SceneObject _ )
	{
		var pass = Graphics.LayerType switch
		{
			SceneLayerType.Translucent => ParticleRenderPass.Translucent,
			SceneLayerType.Opaque => ParticleRenderPass.Opaque,
			_ => (ParticleRenderPass?)null,
		};

		if ( pass is null || renderer is null || !Drawn )
			return;

		var camera = Graphics.CameraTransform;
		lock ( viewLock )
			lastCamera = camera;
		var view = ParticleView.FromCamera( camera, Graphics.FieldOfView );

		if ( renderer.Simulation.IsWithinDrawDistance( view.Location ) )
			drawn = true;

		renderer.Draw( view, pass.Value );
	}
}

/// <summary>
/// A control point set to a fixed value when an effect starts.
/// </summary>
public struct DeadlockControlPointValue
{
	[KeyProperty] public int ControlPoint { get; set; }
	public Vector3 Value { get; set; }
}

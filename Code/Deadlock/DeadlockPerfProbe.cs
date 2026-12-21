using System;
using Sandbox.Diagnostics;

namespace Deadlock;

/// <summary>
/// Once a second in play, logs one line of frame cost: the frame time the engine measured, the draw counters it
/// fills, how many particle systems this scene is running, and what each of the mount's own frame subsystems
/// allocated. A before/after run reads the console; the mount can't start a capture, because
/// <c>Sandbox.Diagnostics.Profiler</c> is internal.
/// </summary>
[Title( "Deadlock Frame Probe" ), Category( "Deadlock" ), Icon( "monitor_heart" )]
public sealed partial class DeadlockPerfProbe : Component
{
	/// <summary>
	/// Seconds each line covers. The line reports the mean and the worst frame in that window, so a hitch shows
	/// up as a gap between the two rather than being averaged away.
	/// </summary>
	[Property, Range( 0.25f, 30f )]
	public float Interval { get; set; } = 1;

	private float elapsed;
	private int frames;
	private double frameSum;
	private double frameMax;
	private double gpuSum;
	private long allocated;
	private readonly long[] scopeBytes = new long[DeadlockFrameCost.ScopeCount];

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying )
			return;

		var frame = PerformanceStats.FrameTime * 1000.0;
		frameSum += frame;
		frameMax = Math.Max( frameMax, frame );
		gpuSum += PerformanceStats.GpuFrametime;
		allocated += PerformanceStats.BytesAllocated;
		frames++;
		elapsed += Time.Delta;

		if ( elapsed < Interval )
			return;

		var stats = FrameStats.Current;
		int systems = 0, playing = 0, simulating = 0, sleeping = 0;
		var effects = Scene.GetSystem<DeadlockParticleLights>()?.Effects;
		if ( effects is not null )
		{
			foreach ( var effect in effects )
			{
				if ( !effect.IsValid() || !effect.Active )
					continue;

				systems++;
				if ( effect.IsPlaying )
					playing++;
				if ( effect.Simulating )
					simulating++;
				if ( effect.Sleeping )
					sleeping++;
			}
		}

		DeadlockFrameCost.Read( scopeBytes.AsSpan() );

		long perFrame = allocated / Math.Max( frames, 1 );
		long attributed = 0;
		var scopes = new System.Text.StringBuilder( 160 );
		for ( var i = 0; i < scopeBytes.Length; i++ )
		{
			if ( scopeBytes[i] == 0 )
				continue;

			long bytesPerFrame = scopeBytes[i] / Math.Max( frames, 1 );
			attributed += bytesPerFrame;
			if ( scopes.Length > 0 )
				scopes.Append( ", " );

			scopes.Append( DeadlockFrameCost.Name( (DeadlockFrameCost.Scope)i ) ).Append( ' ' )
				.Append( bytesPerFrame >= 1024 ? $"{bytesPerFrame / 1024f:F1}KB" : $"{bytesPerFrame}B" );
		}

		Log.Info( $"frame {frames} over {elapsed:F2} s: {frameSum / frames:F1} ms mean, {frameMax:F1} ms worst, " +
			$"{gpuSum / frames:F1} ms gpu, {stats.DrawCalls} draws, {stats.TrianglesRendered} triangles, " +
			$"{stats.ObjectsRendered}/{stats.ObjectsPreCull} objects, " +
			$"{systems} particle systems ({playing} playing, {simulating} simulating, {sleeping} asleep), " +
			$"{perFrame} B/frame allocated: {scopes}" +
			$", unattributed {Math.Max( 0, perFrame - attributed )} B/frame." );

		elapsed = 0;
		frames = 0;
		frameSum = 0;
		frameMax = 0;
		gpuSum = 0;
		allocated = 0;
	}
}

using System;

namespace Deadlock;

/// <summary>
/// What each per-frame subsystem allocates, in managed bytes, so a frame's garbage can be named rather
/// than guessed at. A scope is measured with <see cref="GC.GetAllocatedBytesForCurrentThread"/> across the
/// call; the frame probe reads and clears the totals once a second.
/// </summary>
internal static class DeadlockFrameCost
{
	/// <summary>The frame's work, split by the subsystem that runs it. Scopes nest where the work does.</summary>
	internal enum Scope
	{
		Hud,
		UnitBars,
		Particles,
		Lights,
		Materials,
		Count,
	}

	internal const int ScopeCount = (int)Scope.Count;

	private static readonly long[] bytes = new long[ScopeCount];

	/// <summary>Measures the caller's scope from here until the returned value is disposed.</summary>
	internal static FrameCostScope Measure( Scope scope ) => new( scope, GC.GetAllocatedBytesForCurrentThread() );

	internal static void Add( Scope scope, long delta ) => bytes[(int)scope] += delta;

	/// <summary>Each scope's bytes this window, then clears them.</summary>
	internal static void Read( Span<long> outBytes )
	{
		for ( var i = 0; i < ScopeCount; i++ )
		{
			outBytes[i] = bytes[i];
			bytes[i] = 0;
		}
	}

	internal static string Name( Scope scope ) => scope switch
	{
		Scope.Hud => "hud",
		Scope.UnitBars => "unit bars",
		Scope.Particles => "particles",
		Scope.Lights => "lights",
		Scope.Materials => "materials",
		_ => "other",
	};
}

/// <summary>
/// One scope's measurement, closed when the scope's work returns.
/// </summary>
internal readonly struct FrameCostScope : IDisposable
{
	private readonly DeadlockFrameCost.Scope scope;
	private readonly long start;

	internal FrameCostScope( DeadlockFrameCost.Scope scope, long start )
	{
		this.scope = scope;
		this.start = start;
	}

	public void Dispose() => DeadlockFrameCost.Add( scope, GC.GetAllocatedBytesForCurrentThread() - start );
}

using System;
using System.Collections.Generic;

namespace Deadlock;

public sealed partial class DeadlockSnowSurface
{
	private const int Side = 16;
	private const float RefillDelay = 12, RefillTime = 18;
	// Keep only timestamps and floor heights when the camera recycles a tile.
	// Shared edge vertices have one world key, including at negative coordinates.
	private const int HistoryLimit = 128;
	private sealed class Tracks
	{
		internal readonly (float Until, float Height, float Depth)[] Samples = new (float, float, float)[Side * Side];
		internal float Latest;
	}
	private readonly Dictionary<(int X, int Y), Tracks> history = [];

	private static (int X, int Y) Block( int x, int y ) => ((int)MathF.Floor( (float)x / Side ), (int)MathF.Floor( (float)y / Side ));
	private static int SampleIndex( int x, int y ) => (y & (Side - 1)) * Side + (x & (Side - 1));

	internal void Remember( int x, int y, float height, float until, float depth, float now )
	{
		var key = Block( x, y );
		if ( !history.TryGetValue( key, out var block ) )
		{
			if ( history.Count < HistoryLimit ) block = new Tracks();
			else
			{
				var oldest = float.MaxValue;
				(int X, int Y) victim = default;
				foreach ( var pair in history )
				{
					if ( pair.Value.Latest >= oldest ) continue;
					oldest = pair.Value.Latest;
					victim = pair.Key;
					if ( oldest <= now ) break;
				}
				block = history[victim];
				history.Remove( victim );
				Array.Clear( block.Samples );
			}
			history.Add( key, block );
		}
		block.Latest = until;
		block.Samples[SampleIndex( x, y )] = (until, height, depth);
	}

	internal static float Removed( float until, float depth, float now ) => depth * Math.Clamp( (until - now) / RefillTime, 0, 1 );

	internal int HistoryCount => history.Count;

	internal bool Recall( int x, int y, float height, float now, out float until, out float depth )
	{
		until = depth = 0;
		if ( !history.TryGetValue( Block( x, y ), out var block ) || block.Latest <= now ) return false;
		var sample = block.Samples[SampleIndex( x, y )];
		if ( sample.Until <= now || !(MathF.Abs( sample.Height - height ) < 1) ) return false;
		until = sample.Until;
		depth = sample.Depth;
		return true;
	}
}

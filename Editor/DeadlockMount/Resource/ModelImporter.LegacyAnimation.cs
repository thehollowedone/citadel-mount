using System;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class ModelImporter
{
	private void AddLegacyAnimations( ModelBuilder builder, BoneLayout skeleton )
	{
		var clips = LegacyAnimationDecoder.Read( model );
		if ( clips.Count == 0 )
			return;

		var sequences = new DeadlockLegacySequences();
		var frame = new Transform[skeleton.Order.Length];
		foreach ( var clip in clips )
		{
			var animation = builder.AddAnimation( clip.Name, clip.Fps ).WithLooping( clip.Looping );
			foreach ( var pose in clip.Frames )
			{
				for ( var i = 0; i < frame.Length; i++ )
				{
					var bone = pose[skeleton.Order[i]];
					var q = bone.Rotation;
					frame[i] = new Transform( bone.Position, new Rotation( q.X, q.Y, q.Z, q.W ), bone.Scale );
				}
				animation.AddFrame( frame.AsSpan() );
			}

			sequences.Clips.Add( new DeadlockLegacySequence
			{
				Index = clip.SequenceIndex, Name = clip.Name, FramesPerSecond = clip.Fps, Looping = clip.Looping
			} );
		}
		builder.WithData( sequences );
	}
}

using System;

namespace Deadlock;

/// <summary>Midtown's two one-shot, fixed-orientation storm descents.</summary>
[Hide]
public sealed partial class DeadlockStorm : Component
{
	public sealed class Node
	{
		[Property] public Vector3 Position { get; set; }
		[Property] public float Speed { get; set; }
	}

	[Property] public List<Node> Track { get; set; } = [];
	[Property] public DeadlockParticleEffect Glow { get; set; }
	[Property] public GameObject CaptureCloud { get; set; }
	[Property] public float CaptureDelay { get; set; }

	private float elapsed;
	private bool finished;

	protected override void OnStart()
	{
		if ( Scene.IsEditor || Track.Count < 2 ) return;
		LocalPosition = Track[0].Position;
		if ( Glow.IsValid() ) Glow.Play();
	}

	protected override void OnUpdate()
	{
		if ( !finished && !Scene.IsEditor && Track.Count >= 2 )
			Advance( Time.Delta );
	}

	private void Advance( float delta )
	{
		elapsed += delta;
		if ( elapsed >= CaptureDelay && CaptureCloud.IsValid() && CaptureCloud.Enabled )
			CaptureCloud.Enabled = false;

		var time = elapsed;
		for ( int i = 1; i < Track.Count; i++ )
		{
			var a = Track[i - 1];
			var b = Track[i];
			var distance = a.Position.Distance( b.Position );
			if ( distance <= 0 || a.Speed <= 0 || b.Speed <= 0 ) continue;

			// Approximate velocitytype=1 as speed linear in distance. Integrate
			// analytically so crossing the last, slowing segment is independent of FPS.
			var rate = (b.Speed - a.Speed) / distance;
			var duration = rate == 0 ? distance / a.Speed : MathF.Log( b.Speed / a.Speed ) / rate;
			if ( time >= duration )
			{
				time -= duration;
				continue;
			}

			var travelled = rate == 0 ? time * a.Speed : a.Speed * (MathF.Exp( rate * time ) - 1) / rate;
			LocalPosition = a.Position + (b.Position - a.Position) * Math.Clamp( travelled / distance, 0f, 1f );
			return;
		}

		LocalPosition = Track[^1].Position;
		finished = elapsed >= CaptureDelay;
	}
}

using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// A type's scene members, rescanned on a cadence instead of on every draw. Membership changes far less
/// often than the HUD draws, and what it draws is each member's live state, so a half-second-old list
/// costs a frame of membership at worst. <see cref="Sandbox.Scene.GetAllComponents{T}"/> allocates and
/// walks the scene's whole component collection per call; the HUD asks for a dozen types a frame.
/// </summary>
internal sealed class DeadlockSceneList<T> where T : Component
{
	private readonly Scene scene;
	private readonly float interval;
	private T[] items = [];
	private float next;
	private bool scanned;

	internal DeadlockSceneList( Scene scene, float interval = .5f )
	{
		this.scene = scene;
		this.interval = interval;
	}

	internal IReadOnlyList<T> Items
	{
		get
		{
			if ( !scene.IsValid() )
				return items;

			// Time.Now stops when the game is paused, so a paused frame keeps the list it has.
			if ( scanned && Time.Now < next )
				return items;

			next = Time.Now + interval;
			scanned = true;
			items = [.. scene.GetAllComponents<T>()];
		return items;
		}
	}

	/// <summary>
	/// Rescans the scene now, for a caller whose last scan found nothing it needed: a hero that appeared
	/// inside the interval is in the scene before it is in this list.
	/// </summary>
	internal void Refresh()
	{
		scanned = false;
		next = 0;
	}
}

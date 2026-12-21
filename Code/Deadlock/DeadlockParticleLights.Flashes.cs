using System;

namespace Deadlock;

public sealed partial class DeadlockParticleLights
{
	private readonly Dictionary<GameObject, float> _flashStarts = [];
	private readonly HashSet<GameObject> _seenFlashes = [];

	// Stock Sandbox flashes have a Core emitter but no scene light. Light only
	// the mounted materials, once per effect, even while its smoke lingers.
	private void CollectFlashes( Transform map, float scale )
	{
		_seenFlashes.Clear();
		var now = Time.Now;
		var remaining = 8;
		foreach ( var effect in Scene.GetAllComponents<ParticleEffect>() )
		{
			if ( !effect.Active || effect.GameObject.Name != "Core" )
				continue;

			var root = effect.GameObject.Parent;
			if ( !root.IsValid() || root.Name is not ("pistol_muzzleflash" or "rifle_muzzleflash" or "shotgun_muzzleflash")
				|| !_seenFlashes.Add( root ) )
				continue;

			_flashStarts.TryAdd( root, now );
			var fade = 1f - (now - _flashStarts[root]) / .065f;
			if ( fade <= 0 || remaining == 0 || _gpu.Count >= MaxLights || root.GetComponentInChildren<Light>().IsValid() )
				continue;

			var radius = 180f * scale;
			var brightness = 3f * fade * fade;
			_gpu.Add( new DeadlockParticleLightGpu
			{
				Position = new Vector4( map.PointToLocal( root.WorldPosition ), radius ),
				Color = new Vector4( brightness, brightness * .55f, brightness * .22f, .5f ),
				Falloff = new Vector4( 1f / (2304f * scale * scale), 0, 1, 0 ),
				Fade = new Vector4( 2f, -2f / radius, 1, 0 )
			} );
			remaining--;
		}

		foreach ( var root in _flashStarts.Keys )
			if ( !_seenFlashes.Contains( root ) )
				_flashStarts.Remove( root );
	}
}

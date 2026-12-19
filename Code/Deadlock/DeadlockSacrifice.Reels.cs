using System;

namespace Deadlock;

public sealed partial class DeadlockSacrifice
{
	private ModelRenderer reelBody;
	private readonly List<(int Slot, Material Prior, Material Copy, int Index)> reels = [];

	private void BindReels( ModelRenderer body )
	{
		ReleaseReels();
		reelBody = body;
		const string prefix = "/sinners_sacrifice_wheel_";
		for ( int slot = 0; slot < body.Materials.Count; slot++ )
		{
			var prior = body.Materials.GetOverride( slot );
			var original = prior ?? body.Materials.GetOriginal( slot );
			var name = original?.Name;
			if ( name == null ) continue;
			int start = name.IndexOf( prefix, StringComparison.OrdinalIgnoreCase );
			if ( start < 0 || start + prefix.Length >= name.Length ) continue;
			int index = char.ToLowerInvariant( name[start + prefix.Length] ) - 'a';
			if ( index is < 0 or > 2 ) continue;
			var copy = original.CreateCopy( $"VaultReel_{GameObject.Id}_{slot}" );
			body.Materials.SetOverride( slot, copy );
			reels.Add( (slot, prior, copy, index) );
		}
	}

	private void SpinReels()
	{
		// Use the host deadline so late observers see the same phase. Each strip
		// completes whole turns and returns to the original UVs at the hit window.
		float now = Time.Now;
		float duration = Math.Clamp( Duration, 2, 10 ) / (Fast ? Math.Clamp( FastSpeed, 1, 2 ) : 1);
		float window = Math.Clamp( Window, 0.1f, 1 );
		float remaining = Math.Clamp( (Deadline - now - window) / Math.Max( duration - window, .001f ), 0, 1 );
		foreach ( var reel in reels )
		{
			// The mounted pbr has no UV transforms, only scroll speeds over engine time
			// (uv + frac(speed * time)). Write the phase as a speed so the sampler sweeps
			// (3 + index) whole turns evenly across the spin and lands back on the
			// original UVs; dividing by now makes the rendered phase track remaining.
			var speed = Vector2.Zero;
			if ( remaining > 0 && now > 0 )
				speed = new Vector2( 0, (1 - remaining) * (3 + reel.Index) / now );
			reel.Copy.Set( "AlbedoScrollSpeed1", speed );
			reel.Copy.Set( "NormalAndRoughnessScrollSpeed1", speed );
			reel.Copy.Set( "SelfIllumScrollSpeed1", speed );
		}
	}

	private void ReleaseReels()
	{
		if ( reelBody.IsValid() )
			foreach ( var reel in reels )
				if ( reel.Slot < reelBody.Materials.Count && reelBody.Materials.GetOverride( reel.Slot ) == reel.Copy )
					reelBody.Materials.SetOverride( reel.Slot, reel.Prior );
		reels.Clear();
		reelBody = null;
	}
}

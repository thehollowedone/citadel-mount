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
		float duration = Math.Clamp( Duration, 2, 10 ) / (Fast ? Math.Clamp( FastSpeed, 1, 2 ) : 1);
		float window = Math.Clamp( Window, 0.1f, 1 );
		float remaining = Math.Clamp( (Deadline - Time.Now - window) / Math.Max( duration - window, .001f ), 0, 1 );
		foreach ( var reel in reels )
		{
			float turns = remaining * remaining * (3 + reel.Index);
			var transform = new Vector4( 1, 1, 0, turns - MathF.Floor( turns ) );
			reel.Copy.Set( "g_vAlbedoTransform", transform );
			reel.Copy.Set( "g_vSelfIllumTransform", transform );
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

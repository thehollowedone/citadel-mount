using System;

namespace Deadlock;

/// <summary>
/// The vault's three reels. Each wheel's strip (<c>reel_color</c>, 256x2048: the eye, scales, clover, wolf,
/// moon, claw, broom, horseshoe, candle and tooth) wraps its drum once, and the game turns it by a per-wheel
/// v offset the material's own program reads (<c>float2(0, $wheelaoffsety)</c>, <c>..._b_</c>, <c>..._c_</c>).
/// So a reel comes to rest on a symbol, not wherever a speed happened to stop.
/// </summary>
public sealed partial class DeadlockSacrifice
{
	/// <summary>
	/// Symbols in a wheel's strip. The emissive mask's glyphs run the strip's full 2048 texels in ten, one per
	/// symbol, at a pitch of about 205 texels.
	/// </summary>
	private const int Symbols = 10;

	private ModelRenderer reelBody;
	private readonly List<(int Slot, Material Prior, Material Copy, int Index)> reels = [];

	private void EnsureReels( ModelRenderer body )
	{
		if ( reelBody == body && reels.Count > 0 &&
			reels.All( reel => body.Materials.GetOverride( reel.Slot ) == reel.Copy ) ) return;
		BindReels( body );
	}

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
			if ( DeadlockMaterialExpressions.Copy( original, $"VaultReel_{GameObject.Id}_{slot}" ) is not { } copy ) continue;
			body.Materials.SetOverride( slot, copy );
			reels.Add( (slot, prior, copy, index) );
		}
	}

	private void AnimateReels( bool spinning )
	{
		// The shared arm is the only clock the peers agree on, so the phase is a function of it: 0 when the spin
		// opens, 1 at the hit window.
		float duration = Math.Clamp( Duration, 2, 10 ) / (Fast ? Math.Clamp( FastSpeed, 1, 2 ) : 1);
		float window = Math.Clamp( Window, 0.1f, 1 );
		float remaining = spinning ? Math.Clamp( (ClockLeft - window) / Math.Max( duration - window, .001f ), 0, 1 ) : 0;
		float progress = 1 - remaining;
		// A won spin settles every reel onto the jackpot face, the eye, over the closing clip.
		float delay = Math.Clamp( DestroyDelay, 0.5f, 5 );
		float settle = Won && Closed ? (ClockLeft < delay ? 1 - ClockLeft / delay : 1) : 0;
		foreach ( var reel in reels )
		{
			int landing = (Landing >> (reel.Index * 4)) & 0xF;
			if ( landing >= Symbols ) landing = 0;
			float symbol = landing * (1 - settle);
			// Whole turns and then the landing symbol: the transform is a plain uv offset, so the strip arrives
			// on one of its ten symbols rather than wherever a speed stopped.
			float phase = progress * (3 + reel.Index) + symbol / Symbols;
			phase %= 1f;
			var transform = new Vector4( 1, 1, 0, phase );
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

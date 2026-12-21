using System;

namespace Deadlock;

public sealed partial class DeadlockSacrifice
{
	[Property] public string HitEffect { get; set; }
	[Property] public string SuccessEffect { get; set; }
	[Property] public float LightRate { get; set; }

	private readonly List<(int Slot, Material Previous, Material Copy)> bulbs = [];
	private readonly List<(int Slot, Material Previous, Material Copy)> shells = [];
	private ModelRenderer litBody, shellBody;
	private SoundHandle loop, cue, click;
	private int loopIndex = -1;
	private int lightStep;
	private float retryLoop, clearBurst;
	private GameObject burst;

	private SoundHandle PlayCue( int index, float pitch = 1 )
	{
		if ( index < 0 || index >= Sounds.Count ) return null;
		var handle = DeadlockMapAudio.PlayAt( Sounds[index], WorldPosition );
		if ( handle != null ) handle.DistanceAttenuation = true;
		if ( index < Accents.Count && DeadlockMapAudio.PlayAt( Accents[index], WorldPosition ) is { } layer )
			layer.DistanceAttenuation = true;
		if ( handle != null && pitch != 1 ) handle.Pitch *= pitch;
		return handle;
	}

	private void EnterFeedback( ModelRenderer body, int stage, bool initial )
	{
		if ( Application.IsDedicatedServer ) return;
		EnsureShell( body );
		EnsureReels( body );
		// The success lights run from the spin that opens the window through the payout.
		if ( stage is >= 7 and <= 9 )
		{
			if ( litBody != body ) BindBulbs( body );
		}
		else ReleaseBulbs();

		if ( burst.IsValid() ) burst.Destroy();
		if ( !initial && stage > 0 )
		{
			voice?.Stop( .05f );
			// Vault.HitSuccess.Heavy is the fast round's payout, and the only cue the fast variant changes.
			voice = PlayCue( stage == 9 && Fast ? 19 : stage - 1 );
			// Vault.Light steps 0.05 up from 0.8 per lamp, resetting after eight: one lamp per hit.
			if ( stage <= 8 )
			{
				click?.Stop( .05f );
				click = PlayCue( 20, 1 + .0625f * (lightStep++ % 8) );
			}
			int accent = stage switch
			{
				1 => 11,
				7 => Fast ? 13 : 12,
				8 when Fast => 17,
				9 => 14,
				_ => -1
			};
			if ( accent >= 0 )
			{
				cue?.Stop( .05f );
				cue = PlayCue( accent );
			}
			string path = stage == 9 ? SuccessEffect : stage <= 7 ? HitEffect : null;
			if ( !string.IsNullOrEmpty( path ) && DeadlockParticleSystem.Load( path ) is { Definition: not null } asset )
			{
				burst = new GameObject( GameObject, true, "Vault feedback" ) { NetworkMode = NetworkMode.Never,
					LocalPosition = Vector3.Zero, LocalRotation = Rotation.Identity };
				var fx = burst.Components.Create<DeadlockParticleEffect>( false );
				fx.Particle = asset;
				fx.Loop = false;
				fx.Enabled = true;
				clearBurst = Time.Now + DestroyDelay;
			}
		}
		UpdateFeedback( stage );
	}

	/// <summary>
	/// The vault's success lights scroll the bulb material's self-illum mask, which is
	/// <c>lights_multimode_sequencer_emmisive_mask</c> (1024 texels tall, its lamp rows 64 apart): one lamp is
	/// 1/16 of it along v. The material's own program reads that offset as <c>float2($illumoffsetx, $illumoffsety)</c>,
	/// which the game sets per frame and the mount steps here.
	/// </summary>
	private const int MaskRows = 16;

	private void UpdateFeedback( int stage )
	{
		if ( Application.IsDedicatedServer ) return;
		UpdateDisplay( stage );
		AnimateReels( stage == 7 );
		if ( burst.IsValid() && Time.Now >= clearBurst ) burst.Destroy();
		int index = stage switch { 0 => 18, >= 1 and <= 6 => 15, 7 or 8 => 16, _ => -1 };
		if ( index >= Sounds.Count || (index >= 0 && Sounds[index]?.Tracks is not { Length: > 0 }) ) index = -1;
		if ( index >= 0 && (Scene.Camera is not { } camera ||
			camera.WorldPosition.DistanceSquared( WorldPosition ) > Sounds[index].Radius * Sounds[index].Radius) ) index = -1;
		if ( index != loopIndex )
		{
			loop?.Stop( .08f );
			loop = null;
			loopIndex = index;
			retryLoop = 0;
		}
		if ( index >= 0 && loop is not { IsPlaying: true } && Time.Now >= retryLoop )
		{
			loop = PlayCue( index );
			retryLoop = Time.Now + .25f;
		}
		if ( bulbs.Count == 0 ) return;
		// m_flVaultSuccessLightsScroll is the chase's rate in lamps a second, and the fast round runs it at the
		// fast round's speed. The elapsed span of the shared arm keeps every peer on the same lamp.
		float lamps = (LightRate > 0 ? LightRate : 3) * (Fast ? Math.Clamp( FastSpeed, 1, 2 ) : 1);
		float elapsed = MathF.Max( 0, ClockSpan - ClockLeft );
		float row = MathF.Floor( elapsed * lamps ) % MaskRows / MaskRows;
		foreach ( var bulb in bulbs ) bulb.Copy.Set( "g_vSelfIllumTransform", new Vector4( 1, 1, 0, row ) );
	}

	/// <summary>
	/// The game's path of an imported material, without the mount's package ident or the mip depth a map's reduced
	/// copy carries in its name (<c>..._mip2.vmat</c>).
	/// </summary>
	private static string MaterialPath( Material material )
	{
		var name = material?.Name;
		if ( name is null || !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) return name;
		name = name[..^5];
		int mip = name.LastIndexOf( "_mip", StringComparison.OrdinalIgnoreCase );
		if ( mip > 0 && int.TryParse( name.AsSpan( mip + 4 ), out _ ) ) name = name[..mip];
		return name;
	}

	private void EnsureShell( ModelRenderer body )
	{
		if ( shellBody == body && shells.Count > 0 &&
			shells.All( shell => body.Materials.GetOverride( shell.Slot ) == shell.Copy ) ) return;
		ReleaseShell();
		shellBody = body;
		for ( int slot = 0; slot < body.Materials.Count; slot++ )
		{
			var previous = body.Materials.GetOverride( slot );
			var material = previous ?? body.Materials.GetOriginal( slot );
			if ( MaterialPath( material )?.EndsWith( "/sinners_sacrifice", StringComparison.OrdinalIgnoreCase ) != true ) continue;
			if ( DeadlockMaterialExpressions.Copy( material, $"Vault_{GameObject.Id}_shell{slot}" ) is not { } copy ) continue;
			body.Materials.SetOverride( slot, copy );
			shells.Add( (slot, previous, copy) );
		}
	}

	private void BindBulbs( ModelRenderer body )
	{
		ReleaseBulbs();
		litBody = body;
		for ( int slot = 0; slot < body.Materials.Count; slot++ )
		{
			var previous = body.Materials.GetOverride( slot );
			var material = previous ?? body.Materials.GetOriginal( slot );
			if ( MaterialPath( material )?.Contains( "/sinners_sacrifice_bulbs", StringComparison.OrdinalIgnoreCase ) != true ) continue;
			// The lamp material carries the sequencer itself: its self-illum mask is
			// lights_multimode_sequencer_emmisive_mask, read through the transform the chase steps below, and its
			// brightness and tint are the game's own (10, old gold). A copy keeps the mask; the fast group's
			// material is the dimmer pair, so it comes along when the body's group changes.
			if ( DeadlockMaterialExpressions.Copy( material, $"Vault_{GameObject.Id}_bulbs{slot}" ) is not { } copy ) continue;
			body.Materials.SetOverride( slot, copy );
			bulbs.Add( (slot, previous, copy) );
		}
	}

	private void ReleaseShell()
	{
		if ( shellBody.IsValid() )
			foreach ( var shell in shells )
				if ( shell.Slot < shellBody.Materials.Count && shellBody.Materials.GetOverride( shell.Slot ) == shell.Copy )
					shellBody.Materials.SetOverride( shell.Slot, shell.Previous );
		shells.Clear();
		shellBody = null;
	}

	private void ReleaseBulbs()
	{
		if ( litBody.IsValid() )
			foreach ( var bulb in bulbs )
				if ( bulb.Slot < litBody.Materials.Count && litBody.Materials.GetOverride( bulb.Slot ) == bulb.Copy )
					litBody.Materials.SetOverride( bulb.Slot, bulb.Previous );
		bulbs.Clear();
		litBody = null;
	}
}

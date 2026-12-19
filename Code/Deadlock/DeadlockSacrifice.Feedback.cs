using System;

namespace Deadlock;

public sealed partial class DeadlockSacrifice
{
	[Property] public string HitEffect { get; set; }
	[Property] public string SuccessEffect { get; set; }
	[Property] public float LightRate { get; set; }

	private readonly List<(int Slot, Material Previous, Material Copy)> bulbs = [];
	private ModelRenderer litBody;
	private SoundHandle loop, cue;
	private int loopIndex = -1;
	private float retryLoop, clearBurst;
	private GameObject burst;

	private SoundHandle PlayCue( int index )
	{
		if ( index < 0 || index >= Sounds.Count ) return null;
		var handle = DeadlockMapAudio.PlayAt( Sounds[index], WorldPosition );
		if ( handle != null ) handle.DistanceAttenuation = true;
		return handle;
	}

	private void EnterFeedback( ModelRenderer body, int stage, bool initial )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( stage == 7 ) BindReels( body );
		else ReleaseReels();
		if ( stage is 8 or 9 )
		{
			if ( litBody != body ) BindBulbs( body );
		}
		else ReleaseBulbs();

		if ( burst.IsValid() ) burst.Destroy();
		if ( !initial && stage > 0 )
		{
			voice?.Stop( .05f );
			voice = PlayCue( stage - 1 );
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

	private void UpdateFeedback( int stage )
	{
		if ( Application.IsDedicatedServer ) return;
		UpdateDisplay( stage );
		if ( stage == 7 ) SpinReels();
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
		float remaining = Math.Max( 0, Deadline - Time.Now );
		float wave = MathF.Cos( MathF.Tau * remaining * LightRate * (Fast && stage == 8 ? FastSpeed : 1) );
		// The mounted pbr names the scale with the game's layer-1 "1" suffix.
		foreach ( var bulb in bulbs )
			bulb.Copy.Set( "SelfIllumScale1", 5f * (1f + wave) );
	}

	private void BindBulbs( ModelRenderer body )
	{
		ReleaseBulbs();
		litBody = body;
		for ( int slot = 0; slot < body.Materials.Count; slot++ )
		{
			var previous = body.Materials.GetOverride( slot );
			var material = previous ?? body.Materials.GetOriginal( slot );
			if ( material?.Name?.Contains( "/sinners_sacrifice_bulbs", StringComparison.OrdinalIgnoreCase ) != true ) continue;
			// The glass shader retains the chase pattern. During the full-row flash
			// light the same bulb meshes together using the mounted lamp tint. The native
			// create fails closed (null while the port's shaders aren't staged, where
			// there is nothing to flash), leaving the chase pattern as the whole effect.
			var copy = Material.Create( $"Vault_{GameObject.Id}_{slot}", "shaders/deadlock/pbr.shader" );
			if ( copy is null ) continue;
			// The mounted pbr spells its self-illum controls with the game's layer-1 "1" suffix (the
			// port's own shader dropped it) and keeps the glow behind F_SELF_ILLUM, which a created
			// material starts without.
			copy.SetFeature( "F_SELF_ILLUM", 1 );
			var tint = material.GetVector4( "g_vSelfIllumTint1" );
			if ( tint == Vector4.Zero ) tint = material.GetVector4( "g_vSelfIllumTint" );
			copy.Set( "SelfIllumTint1", new Vector3( tint.x, tint.y, tint.z ) );
			copy.Set( "SelfIllumAlbedoFactor1", 0f );
			copy.Set( "MaskColorTint1", false );
			copy.Set( "MaskVertexColorTint1", false );
			// A created material binds no textures, and unbound ones read as the error checkerboard.
			// The bulbs carry no self-illum mask, so a white one lights the whole bulb the way the
			// game's mask-less glow does.
			copy.Set( "Color", material.GetTexture( "g_tColor" ) );
			copy.Set( "NormalRoughness", material.GetTexture( "g_tNormalRoughness" ) );
			copy.Set( "Metalness", Texture.Black );
			copy.Set( "SelfIllumMask", Texture.White );
			copy.Set( "TintMask", Texture.White );
			body.Materials.SetOverride( slot, copy );
			bulbs.Add( (slot, previous, copy) );
		}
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

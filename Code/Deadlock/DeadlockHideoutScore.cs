using Sandbox.Audio;
using System;

namespace Deadlock;

/// <summary>
/// The hideout's score. <c>Music.Hideout</c> is a <c>citadel_music_hideout</c> stack: its stems play as one
/// 155 bpm loop from the play button, and the listener's distance to that button, plus whether they face it,
/// sets each stem's gain. The low and high stems layer in on the client's play and roster menus.
/// </summary>
[Hide]
public sealed partial class DeadlockHideoutScore : Component
{
	[Property] public DeadlockMapAudioSource Base { get; set; }
	[Property] public DeadlockMapAudioSource Fx { get; set; }
	[Property] public DeadlockMapAudioSource Build { get; set; }
	[Property] public DeadlockMapAudioSource Fireplace { get; set; }
	/// <summary>The play button's audible range, from the event's play_button_volume_min/max_distance.</summary>
	[Property] public float MinDistance { get; set; } = 150;
	[Property] public float MaxDistance { get; set; } = 550;
	/// <summary>The base effect layer's offset and facing floor, from base_fx_layer_vol_offset_db and base_fx_layer_facing_min_volume_linear.</summary>
	[Property] public float FxOffsetDb { get; set; } = -3;
	[Property] public float FxFacingFloor { get; set; } = .25f;
	[Property] public float FxVelocity { get; set; } = .25f;
	[Property] public float BaseVelocity { get; set; } = .5f;
	[Property] public float AfkFloor { get; set; } = .1f;
	/// <summary>The aoe_fortune_teller brush the play button's apparition answers to.</summary>
	[Property] public ModelCollider Volume { get; set; }
	[Property] public DeadlockParticleEffect Apparition { get; set; }

	private SoundHandle stem, accent, build, fireplace;
	private float stemGain, fxGain, nextCheck, sampledAt;
	private bool ready, inside, viewing;

	/// <summary>The fireplace button's viewing mode holds the seasonal fireplace score open.</summary>
	public bool Viewing => viewing;

	internal void PlayBuild()
	{
		if ( !ready || !Active || Application.IsDedicatedServer || Build is null ) return;
		build?.Stop();
		build = DeadlockMapAudio.PlayAt( Build, WorldPosition );
	}

	internal void SetViewing( bool on )
	{
		if ( viewing == on || !Active || Application.IsDedicatedServer ) return;
		viewing = on;
		if ( on ) fireplace = DeadlockMapAudio.PlayAt( Fireplace, WorldPosition );
		else
		{
			fireplace?.Stop( MathF.Max( 0, Fireplace?.FadeOut ?? 0 ) );
			fireplace = null;
		}
	}

	protected override void OnStart()
	{
		ready = true;
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		(stem, accent) = StartStems();
	}

	private (SoundHandle, SoundHandle) StartStems()
	{
		var baseVoice = DeadlockMapAudio.PlayAt( Base, WorldPosition );
		// One 155 bpm loop: both layers start in the same frame or the effect layer lands off the beat.
		var fxVoice = DeadlockMapAudio.PlayAt( Fx, WorldPosition );
		if ( baseVoice is { IsPlaying: true } ) baseVoice.Volume = stemGain;
		if ( fxVoice is { IsPlaying: true } ) fxVoice.Volume = fxGain;
		return (baseVoice, fxVoice);
	}

	protected override void OnUpdate()
	{
		if ( !ready || !Active || Application.IsDedicatedServer || Scene.IsEditor ) return;
		var now = Time.Now;
		if ( now >= nextCheck )
		{
			nextCheck = now + .25f;
			UpdateApparition();
		}
		// The gains move at the stack's own per-second rates, sampled faster than a frame's delta can spike.
		var delta = sampledAt == 0 ? 0 : now - sampledAt;
		if ( delta < .1f ) return;
		sampledAt = now;
		if ( delta > 1 ) delta = 1;

		if ( stem is not { IsPlaying: true } || accent is not { IsPlaying: true } ) (stem, accent) = StartStems();
		if ( stem is not { IsPlaying: true } || accent is not { IsPlaying: true } ) return;

		var listener = Scene.GetAllComponents<AudioListener>().FirstOrDefault( x => x.Active );
		var camera = Scene.Camera;
		if ( listener is null && camera is null ) return;
		var at = listener?.WorldPosition ?? camera.WorldPosition;
		var forward = (camera?.WorldRotation.Forward ?? listener.WorldRotation.Forward).WithZ( 0 ).Normal;
		var deltaPosition = (WorldPosition - at).WithZ( 0 );
		var distance = deltaPosition.Length;
		var toward = distance > 0 ? deltaPosition / distance : forward;
		var dot = forward.Dot( toward );
		var gain = Falloff( distance );
		// Inside the minimum distance the button always reads as faced; outside, the stack remaps the
		// half plane in front of the listener (dot 0..0.5) onto 0..1.
		var facing = distance <= MinDistance ? 1 : Math.Clamp( dot, 0, .5f ) * 2;
		var facingFx = distance <= MinDistance ? FxFacingFloor
			: 1 - Math.Clamp( dot, -.7f, 0 ) / -.7f * (1 - FxFacingFloor);
		// An idle listener fades towards the stack's AFK floor rather than to silence.
		stemGain = Approach( stemGain, gain * facing * AfkFloor * (Base?.Volume ?? 1), BaseVelocity * delta );
		fxGain = Approach( fxGain, gain * facingFx * AfkFloor * MathF.Pow( 10, FxOffsetDb / 20 ) * (Fx?.Volume ?? 1), FxVelocity * delta );
		if ( stem is { IsPlaying: true } voice ) voice.Volume = stemGain;
		if ( accent is { IsPlaying: true } effect ) effect.Volume = fxGain;
	}

	private static float Approach( float current, float target, float step ) =>
		current + Math.Clamp( target - current, -step, step );

	/// <summary>
	/// calc_falloff_curve at the stack's negative curve amount: full volume to the minimum distance, nothing
	/// at the maximum. The exponent the curve amount selects is not modelled.
	/// </summary>
	private float Falloff( float distance )
	{
		if ( distance <= MinDistance ) return 1;
		if ( MaxDistance <= MinDistance || distance >= MaxDistance ) return 0;
		return 1 - (distance - MinDistance) / (MaxDistance - MinDistance);
	}

	// The play button's pulse graph turns fortune_teller_fx_on on while someone stands in aoe_fortune_teller.
	private void UpdateApparition()
	{
		if ( !Apparition.IsValid() ) return;
		var present = false;
		if ( Volume is { IsValid: true, IsTrigger: true, Model: { } brush } )
		{
			void Consider( Component pawn )
			{
				if ( present || !pawn.IsValid() || !pawn.Active || pawn.Scene != Scene || !DeadlockSouls.Eligible( pawn ) ) return;
				present = brush.Bounds.Contains( Volume.WorldTransform.PointToLocal( pawn.WorldPosition ) );
			}
			foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Consider( player );
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() ) Consider( hero );
		}
		if ( present == inside ) return;
		inside = present;
		if ( present ) Apparition.Play();
		else Apparition.StopEmission();
	}

	protected override void OnDisabled()
	{
		stem?.Stop();
		accent?.Stop();
		build?.Stop();
		fireplace?.Stop();
		stem = accent = build = fireplace = null;
		stemGain = fxGain = 0;
		viewing = inside = false;
		nextCheck = sampledAt = 0;
	}
}

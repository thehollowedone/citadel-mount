using System;

namespace Deadlock;

/// <summary>Plays the Hideout toy train's positional loops and crossing cues on each listening client.</summary>
[Hide]
public sealed partial class DeadlockTrainAudio : Component
{
	[Property] public DeadlockTrain Train { get; set; }
	[Property] public DeadlockMapAudioSource Movement { get; set; }
	[Property] public DeadlockMapAudioSource Start { get; set; }
	[Property] public DeadlockMapAudioSource Whistle { get; set; }
	[Property] public DeadlockMapAudioSource Brake { get; set; }
	[Property] public DeadlockMapAudioSource Crossing { get; set; }
	[Property] public float WhistleInterval { get; set; } = 3;

	private readonly Dictionary<DeadlockMapAudioSource, SoundHandle> voices = [];
	private readonly Dictionary<DeadlockMapAudioSource, SoundHandle> fading = [];
	private readonly Dictionary<DeadlockMapAudioSource, List<SoundFile>> files = [];
	private AudioListener listener;
	private bool moving, blocked;
	private float nextWhistle, nextListenerCheck, stopRollingAt;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;
		if ( !Train.IsValid() || !Train.Active || !Train.Engine.IsValid() || !Train.Engine.Active )
		{
			StopAll();
			return;
		}

		if ( Time.Now >= nextListenerCheck )
		{
			listener = Scene.GetAllComponents<AudioListener>().FirstOrDefault( x => x.Active );
			nextListenerCheck = Time.Now + 0.25f;
		}
		var ear = listener.IsValid() && listener.Active ? listener.WorldPosition : Scene.Camera?.WorldPosition;
		if ( ear is null )
		{
			StopAll();
			return;
		}
		UpdateCues( Train.Engine.WorldPosition, ear.Value, Train.Moving, Train.Blocked, Time.Now );
	}

	private void UpdateCues( Vector3 origin, Vector3 ear, bool isMoving, bool isBlocked, float now )
	{
		var distance = origin.Distance( ear );
		// The trigger sounds the brake immediately. The mover stops shortly afterwards.
		if ( isBlocked && !blocked )
		{
			stopRollingAt = now + Train.StopDelay;
			Stop( Start );
			Play( Brake, origin, distance );
		}
		else if ( !isBlocked && blocked )
		{
			Stop( Brake );
			Play( Start, origin, distance );
		}

		// The whistle belongs to the actual start, after the crossing has cleared.
		if ( isMoving && !moving && now >= nextWhistle )
		{
			Play( Whistle, origin, distance );
			nextWhistle = now + WhistleInterval;
		}
		moving = isMoving;
		blocked = isBlocked;

		// The wheel bed starts as the crossing clears, before the engine accelerates.
		UpdateLoop( Movement, !isBlocked || (isMoving && now < stopRollingAt), origin, distance );
		UpdateLoop( Crossing, !isMoving && isBlocked, origin, distance );
		foreach ( var (source, voice) in voices )
		{
			if ( !voice.IsPlaying )
			{
				voices.Remove( source );
				continue;
			}
			voice.Position = origin;
			voice.Volume = source.Volume * source.DistanceGain( distance );
		}
	}

	private void UpdateLoop( DeadlockMapAudioSource source, bool active, Vector3 origin, float distance )
	{
		if ( source is null )
			return;
		if ( !active || source.DistanceGain( distance ) <= 0 )
			Stop( source );
		else if ( !voices.TryGetValue( source, out var handle ) || !handle.IsPlaying )
			Play( source, origin, distance );
	}

	private void Play( DeadlockMapAudioSource source, Vector3 origin, float distance )
	{
		if ( source is null )
			return;
		var volume = source.Volume * source.DistanceGain( distance );
		if ( !(volume > 0) )
			return;
		if ( !files.TryGetValue( source, out var tracks ) )
			files[source] = tracks = source.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
		if ( tracks.Count == 0 )
			return;
		if ( fading.Remove( source, out var tail ) )
			tail.Stop();
		if ( voices.Remove( source, out var old ) )
			old.Stop();
		if ( DeadlockMapAudio.Play( source, tracks, origin, volume, source.FadeIn ) is { } voice )
			voices[source] = voice;
	}

	private void Stop( DeadlockMapAudioSource source )
	{
		if ( source is not null && voices.Remove( source, out var voice ) && voice.IsPlaying )
		{
			voice.Stop( source.FadeOut );
			if ( voice.IsPlaying )
				fading[source] = voice;
		}
	}

	private void StopAll()
	{
		foreach ( var voice in voices.Values )
			voice.Stop();
		foreach ( var voice in fading.Values )
			voice.Stop();
		voices.Clear();
		fading.Clear();
	}

	protected override void OnDisabled()
	{
		StopAll();
		files.Clear();
		listener = null;
		nextWhistle = nextListenerCheck = 0;
		moving = blocked = false;
	}
}

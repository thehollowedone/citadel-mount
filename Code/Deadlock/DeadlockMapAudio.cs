using Sandbox;
using Sandbox.Audio;
using System;

namespace Deadlock;

public sealed class DeadlockAudioField
{
	[Property] public GameObject Anchor { get; set; }
	[Property] public Vector3 Min { get; set; }
	[Property] public Vector3 Max { get; set; }
	[Property] public float MaxDistance { get; set; }
	[Property] public string Stack { get; set; }
	[Property] public string Name { get; set; }
	[Property] public bool IsDsp { get; set; }
	[Property] public int MusicState { get; set; }
	[Property] public int Team { get; set; }
	public float ListenerWeight { get; internal set; }

	public float WeightAt( Vector3 position )
	{
		if ( !Anchor.IsValid() || !Anchor.Enabled ) return 0;
		var p = Anchor.WorldTransform.PointToLocal( position );
		var distance = p.Distance( Vector3.Min( Max, Vector3.Max( Min, p ) ) );
		if ( distance == 0 ) return 1;
		return MaxDistance > 0 && distance < MaxDistance ? 1 - distance / MaxDistance : 0;
	}
}

public sealed class DeadlockMapAudioSource
{
	[Property] public GameObject Anchor { get; set; }
	[Property] public string[] Tracks { get; set; } = [];
	// The event's second track, which sounds under the first at its own authored level (track_2's
	// vsnd_track_vol_offset_db against track_1's, -20 against -6 on Abrams' footstep).
	[Property] public string[] SecondTracks { get; set; } = [];
	[Property] public float SecondVolume { get; set; } = 1;
	[Property] public DeadlockBedMix Mix { get; set; }
	[Property] public DeadlockRandomAudioLayer[] RandomLayers { get; set; } = [];
	[Property] public float Volume { get; set; } = 1;
	[Property] public float PitchMin { get; set; } = 1;
	[Property] public float PitchMax { get; set; } = 1;
	[Property] public float MinDistance { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float FalloffEnd { get; set; }
	[Property] public Vector2[] FalloffDb { get; set; } = [];
	[Property] public float FadeIn { get; set; }
	[Property] public float FadeOut { get; set; }
	[Property] public float StartMin { get; set; }
	[Property] public float StartMax { get; set; }
	[Property] public bool OcclusionEnabled { get; set; } = true;
	[Property] public bool ExclusiveEffect { get; set; } = true;
	[Property] public bool InclusiveEffect { get; set; } = true;
	[Property] public bool AmbientZone { get; set; }
	[Property] public string ZoneEvent { get; set; }
	[Property] public bool Box { get; set; }
	[Property] public bool Spatial { get; set; }
	[Property] public Vector3 Min { get; set; }
	[Property] public Vector3 Max { get; set; }

	internal float DistanceGain( float distance )
	{
		if ( AmbientZone )
			return 1;
		if ( distance >= Radius )
			return 0;
		if ( FalloffDb is not { Length: > 1 } || FalloffEnd <= MinDistance )
			return 1 - Math.Clamp( (distance - MinDistance) / MathF.Max( Radius - MinDistance, 1 ), 0, 1 );

		// The event's curve is in normalized distance and dB. Client culling can shorten its audible range.
		var fraction = Math.Clamp( (distance - MinDistance) / (FalloffEnd - MinDistance), 0, 1 );
		return CurveGain( FalloffDb, fraction, 0 );
	}

	internal static float CurveGain( Vector2[] curve, float input, float offsetDb )
	{
		if ( curve is not { Length: > 0 } )
			return MathF.Pow( 10, offsetDb / 20 );
		var previous = curve[0];
		var db = previous.y;
		for ( var i = 1; i < curve.Length && input > previous.x; i++ )
		{
			var next = curve[i];
			var t = Math.Clamp( (input - previous.x) / (next.x - previous.x), 0, 1 );
			db = previous.y + (next.y - previous.y) * t;
			previous = next;
		}
		return MathF.Pow( 10, (db + offsetDb) / 20 );
	}
}

public sealed class DeadlockBedMix
{
	[Property] public bool ByHeight { get; set; }
	[Property] public float MinHeight { get; set; }
	[Property] public float MaxHeight { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float MainOffsetDb { get; set; }
	[Property] public Vector2[] MainCurveDb { get; set; } = [];
	[Property] public DeadlockBedStem[] Layers { get; set; } = [];
}

public sealed class DeadlockBedStem
{
	[Property] public string[] Tracks { get; set; } = [];
	[Property] public Vector2[] CurveDb { get; set; } = [];
	[Property] public float OffsetDb { get; set; }
}

public sealed class DeadlockRandomAudioLayer
{
	[Property] public string[] Tracks { get; set; } = [];
	[Property] public float IntervalMin { get; set; }
	[Property] public float IntervalMax { get; set; }
	[Property] public float Volume { get; set; } = 1;
	[Property] public float GainMinDb { get; set; }
	[Property] public float GainMaxDb { get; set; }
	[Property] public float Fade { get; set; }
}

/// <summary>Plays ambience attached to a mounted map while the scene is running.</summary>
public sealed partial class DeadlockMapAudio : Component
{
	[Property] public List<DeadlockMapAudioSource> Sources { get; set; } = [];
	[Property] public List<DeadlockAudioField> Fields { get; set; } = [];
	private Mixer _obscured;

	private void SampleFields( Vector3? position )
	{
		foreach ( var field in Fields )
			field.ListenerWeight = position.HasValue ? field.WeightAt( position.Value ) : 0;
	}

	private float EffectGain( DeadlockMapAudioSource source, Vector3 origin, out Mixer target )
	{
		target = null;
		if ( !source.Spatial || !(source.ExclusiveEffect || source.InclusiveEffect) ) return 1;
		foreach ( var field in Fields )
		{
			if ( !field.IsDsp || field.Name != "obscured" ) continue;
			bool emitter = field.WeightAt( origin ) > 0;
			bool listener = field.ListenerWeight > 0;
			bool crossing = emitter != listener;
			if ( crossing ? !source.ExclusiveEffect : !listener || !source.InclusiveEffect ) continue;

			// Approximate the wet path on a private child bus. Never filter the whole game.
			if ( _obscured is null )
			{
				var parent = Mixer.FindMixerByName( "Game" ) ?? Mixer.Master;
				if ( parent is null ) return 1;
				_obscured = parent.AddChild();
				_obscured.Name = "Mounted obscured ambience";
				_obscured.AddProcessor( new LowPassProcessor { Frequency = 2400 } );
			}
			target = _obscured;
			return crossing ? 0.25f : 1;
		}
		return 1;
	}
	public int PlayingCount => _playing.Values.Count( x => x.IsPlaying ) + PlayingRandomLayers + PlayingBedLayers;
	public int PlayingBedLayers => _mixes.Values.Sum( x => x.Voices.Count( h => h?.IsPlaying == true ) );
	public int PlayingRandomLayers => _randomPlayback.Values.Count( x => x.Current?.IsPlaying == true );

	private readonly Dictionary<DeadlockMapAudioSource, SoundHandle> _playing = new();
	private readonly Dictionary<DeadlockMapAudioSource, MixState> _mixes = new();
	private readonly Dictionary<(DeadlockMapAudioSource Source, DeadlockRandomAudioLayer Layer), RandomPlayback> _randomPlayback = new();
	private readonly HashSet<SoundHandle> _fadingOut = new();
	private readonly HashSet<DeadlockMapAudioSource> _unplayable = new();
	private float _timeUntilUpdate;
	private DeadlockMapAudioSource _zone;

	private sealed class MixState
	{
		public float Value;
		public SoundHandle[] Voices;
	}

	private sealed class RandomPlayback
	{
		public List<string> RemainingTracks { get; } = [];
		public string LastTrack { get; set; }
		public float TriggerTime { get; set; }
		public SoundHandle Current { get; set; }
		public float Gain { get; set; } = 1;

		public string Pick( string[] tracks )
		{
			if ( RemainingTracks.Count == 0 )
				RemainingTracks.AddRange( tracks );

			var index = Random.Shared.Next( RemainingTracks.Count );
			if ( RemainingTracks.Count > 1 && RemainingTracks[index] == LastTrack )
				index = (index + 1 + Random.Shared.Next( RemainingTracks.Count - 1 )) % RemainingTracks.Count;

			LastTrack = RemainingTracks[index];
			RemainingTracks.RemoveAt( index );
			return LastTrack;
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || (_timeUntilUpdate -= Time.Delta) > 0 )
			return;
		var elapsed = 0.15f - _timeUntilUpdate;
		_timeUntilUpdate = 0.15f;
		_fadingOut.RemoveWhere( x => !x.IsPlaying );

		var listener = Scene.GetAllComponents<AudioListener>().FirstOrDefault( x => x.Active );
		var camera = Scene.Camera;
		if ( listener is null && camera is null )
		{
			SampleFields( null );
			_zone = null;
			foreach ( var source in Sources )
				Stop( source );
			return;
		}
		var position = listener?.WorldPosition ?? camera.WorldPosition;
		SampleFields( position );
		var height = WorldTransform.PointToLocal( position ).z;

		DeadlockMapAudioSource zone = null;
		var zoneDistance = float.PositiveInfinity;
		foreach ( var source in Sources )
		{
			if ( !source.AmbientZone || source.Anchor is not { IsValid: true, Enabled: true } )
				continue;
			var distance = (source.Anchor.WorldPosition - position).Length;
			if ( (source.Radius < 0 || distance <= source.Radius) && distance < zoneDistance )
			{
				zone = source;
				zoneDistance = distance;
			}
		}

		// Adjacent soundscape markers can select the same listener-relative loop.
		// Preserve the playing voice before the old marker's cleanup would fade it.
		if ( zone != _zone && zone?.ZoneEvent is { Length: > 0 } name && name == _zone?.ZoneEvent &&
			_playing.Remove( _zone, out var voice ) && voice.IsPlaying )
			_playing[zone] = voice;
		_zone = zone;

		foreach ( var source in Sources )
		{
			if ( source.Anchor is not { IsValid: true, Enabled: true } || (source.AmbientZone && source.Anchor != zone?.Anchor) )
			{
				Stop( source );
				continue;
			}

			var origin = source.Anchor.WorldPosition;
			if ( source.Box )
			{
				var transform = source.Anchor.WorldTransform;
				var local = transform.PointToLocal( position );
				local = Vector3.Min( Vector3.Max( local, source.Min ), source.Max );
				origin = transform.PointToWorld( local );
			}
			var distance = (origin - position).Length;
			var gain = source.DistanceGain( distance );
			if ( gain <= 0 )
			{
				Stop( source );
				continue;
			}

			gain *= EffectGain( source, origin, out var bus );
			UpdateBed( source, origin, source.Volume * gain, distance, height, elapsed );
			if ( _obscured is not null )
			{
				if ( _playing.TryGetValue( source, out var main ) ) Route( main, bus );
				if ( _mixes.TryGetValue( source, out var mix ) )
					foreach ( var stem in mix.Voices ) Route( stem, bus );
			}
			foreach ( var layer in source.RandomLayers )
			{
				UpdateRandomLayer( source, layer, origin, source.Volume * gain * layer.Volume );
				if ( _obscured is not null && _randomPlayback.TryGetValue( (source, layer), out var random ) )
					Route( random.Current, bus );
			}
		}
	}

	private void Route( SoundHandle voice, Mixer bus )
	{
		if ( voice is null || voice.TargetMixer == bus ) return;
		if ( bus is not null || voice.TargetMixer == _obscured ) voice.TargetMixer = bus;
	}

	private void UpdateBed( DeadlockMapAudioSource source, Vector3 origin, float volume, float distance, float height, float elapsed )
	{
		if ( source.Tracks.Length == 0 || _unplayable.Contains( source ) )
			return;

		var mix = source.Mix;
		var target = mix?.ByHeight == true
			? Math.Clamp( (height - mix.MinHeight) / MathF.Max( mix.MaxHeight - mix.MinHeight, 1 ), 0, 1 )
			: distance;
		MixState state = null;
		if ( mix is not null && _mixes.TryGetValue( source, out state ) )
		{
			var step = MathF.Max( 0, mix.Speed * elapsed );
			state.Value += Math.Clamp( target - state.Value, -step, step );
		}
		var input = state?.Value ?? target;
		var mainVolume = mix is null ? volume : volume * DeadlockMapAudioSource.CurveGain( mix.MainCurveDb, input, mix.MainOffsetDb );
		List<SoundFile>[] layers = null;
		float start = 0;
		// A stolen soundscape voice can leave a stationary listener in silence.
		// Only retry ambient beds. Point events may intentionally play once.
		if ( !_playing.TryGetValue( source, out var handle ) || (source.AmbientZone && !handle.IsPlaying) )
		{
			_playing.Remove( source );
			static List<SoundFile> Load( string[] paths ) => paths.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
			var tracks = Load( source.Tracks );
			if ( tracks.Count == 0 )
			{
				_unplayable.Add( source );
				return;
			}
			// Resolve every loop before starting any of them. Loading from the VPK between
			// starts can shift the timing of the musical layers in the Hideout.
			layers = mix?.Layers.Select( x => Load( x.Tracks ) ).ToArray();
			// Pick once per event, so distance and rooftop layers share the same playback time.
			start = Between( source.StartMin, source.StartMax );
			handle = Play( source, tracks, origin, mainVolume, source.FadeIn, start: start );
			if ( handle is null )
				return;
			_playing.Add( source, handle );
		}
		handle.Position = origin;
		handle.Volume = mainVolume;
		if ( mix is null ) return;

		if ( state is null )
			_mixes[source] = state = new() { Value = target, Voices = new SoundHandle[mix.Layers.Length] };
		for ( var i = 0; i < state.Voices.Length; i++ )
		{
			var layer = mix.Layers[i];
			var gain = volume * DeadlockMapAudioSource.CurveGain( layer.CurveDb, input, layer.OffsetDb );
			if ( layers?[i] is { Count: > 0 } tracks )
				state.Voices[i] = Play( source, tracks, origin, gain, source.FadeIn, start: start );
			if ( state.Voices[i] is not { } voice ) continue;
			voice.Position = origin;
			voice.Volume = gain;
		}
	}

	private void UpdateRandomLayer( DeadlockMapAudioSource source, DeadlockRandomAudioLayer layer, Vector3 origin, float volume )
	{
		if ( layer.Tracks.Length == 0 )
			return;

		var key = (source, layer);
		if ( !_randomPlayback.TryGetValue( key, out var state ) )
			_randomPlayback[key] = state = new RandomPlayback();

		if ( Time.Now >= state.TriggerTime )
		{
			state.TriggerTime = Time.Now + layer.IntervalMin + Random.Shared.NextSingle() * (layer.IntervalMax - layer.IntervalMin);
			var track = SoundFile.Load( state.Pick( layer.Tracks ) );
			var gainDb = Between( layer.GainMinDb, layer.GainMaxDb );
			var gain = MathF.Pow( 10, gainDb / 20 );
			if ( track is { IsValidForPlayback: true } && Play( source, [track], origin, volume * gain, layer.Fade ) is { } handle )
			{
				FadeOut( state.Current, layer.Fade );
				state.Current = handle;
				state.Gain = gain;
			}
		}

		if ( state.Current is { IsPlaying: true } current )
		{
			current.Position = origin;
			current.Volume = volume * state.Gain;
		}
	}

	private static float Between( float min, float max ) => min == max ? min : min + Random.Shared.NextSingle() * (max - min);

	internal static SoundHandle PlayAt( DeadlockMapAudioSource source, Vector3 at, float? pitch = null )
	{
		if ( source?.Tracks is not { Length: > 0 } || Application.IsDedicatedServer ) return null;
		var files = source.Tracks.Select( SoundFile.Load ).Where( t => t is { IsValid: true } ).ToList();
		return files.Count > 0 ? Play( source, files, at, source.Volume, source.FadeIn, pitch: pitch ) : null;
	}

	/// <summary>
	/// The same voice, held on <paramref name="emitter"/>: a cue a body makes travels with that body rather than
	/// sounding from wherever it was standing when the cue started.
	/// </summary>
	internal static SoundHandle PlayAt( DeadlockMapAudioSource source, GameObject emitter, Vector3 at, float? pitch = null )
	{
		var handle = PlayAt( source, at, pitch );
		Follow( handle, emitter, at );
		return handle;
	}

	/// <summary>
	/// Puts a voice on a body. The engine rewrites the handle's world transform from the parent every frame
	/// (<see cref="SoundHandle.FollowParent"/>), on the main thread ahead of the mixer, so nothing here writes a
	/// position per frame or reaches across the audio thread. The voice keeps the body's position and its
	/// distance from the listener, so it stays a 3D source; a parent that goes away stops the follow rather than
	/// silencing the rest of the cue.
	/// </summary>
	private static void Follow( SoundHandle handle, GameObject emitter, Vector3 at )
	{
		if ( handle is not { IsPlaying: true } || emitter is not { IsValid: true } )
			return;

		// The point the caller asked for, held in the body's own space: the muzzle sits at the muzzle, the chest
		// at the chest, and both turn with the body.
		handle.LocalTransform = new Transform( emitter.WorldTransform.PointToLocal( at ) );
		handle.Parent = emitter;
		handle.FollowParent = true;
	}

	internal static SoundHandle Play( DeadlockMapAudioSource source, List<SoundFile> tracks, Vector3 origin, float volume, float fade, float pitchScale = 1, float start = 0, float? pitch = null )
	{
		var handle = Sound.Play( new SoundEvent
		{
			Sounds = tracks,
			OcclusionEnabled = source.Spatial && source.OcclusionEnabled,
			ReverbEnabled = source.Spatial,
			AirAbsorption = source.Spatial,
			DistanceAttenuation = false,
			Doppler = false,
			Volume = volume,
			Pitch = pitch ?? Between( source.PitchMin, source.PitchMax ) * pitchScale,
		}, origin, Math.Max( 0, fade ) );
		if ( handle is not { IsPlaying: true } )
			return null;

		handle.SpacialBlend = source.Spatial ? 1 : 0;
		// Shorter loops (e.g. the shipyard) can end before the largest authored offset.
		if ( start > 0 && float.IsFinite( start ) && tracks.Count == 1 && tracks[0].Duration > 0 )
			handle.Time = start % tracks[0].Duration;
		return handle;
	}

	/// <summary>
	/// One more voice of an event the caller already played: <paramref name="tracks"/> in place of the event's own
	/// samples, at the event's level times <paramref name="offsetDb"/>, through the same falloff and occlusion. A
	/// surface under a footstep is a layer of that step, not an event of its own, so it takes the step's numbers.
	/// </summary>
	internal static SoundHandle PlayLayer( DeadlockMapAudioSource of, string[] tracks, float offsetDb, Vector3 at )
		=> PlayLayer( of, tracks, offsetDb, null, at );

	/// <summary>The same layer, held on the body the event it layers belongs to.</summary>
	internal static SoundHandle PlayLayer( DeadlockMapAudioSource of, string[] tracks, float offsetDb, GameObject emitter, Vector3 at )
	{
		if ( of is null || tracks is not { Length: > 0 } || Application.IsDedicatedServer )
			return null;

		return PlayCue( new DeadlockMapAudioSource
		{
			Tracks = tracks,
			Volume = of.Volume * MathF.Pow( 10, Math.Clamp( offsetDb, -60, 12 ) / 20 ),
			PitchMin = of.PitchMin,
			PitchMax = of.PitchMax,
			MinDistance = of.MinDistance,
			Radius = of.Radius,
			FalloffEnd = of.FalloffEnd,
			FalloffDb = of.FalloffDb,
			FadeIn = of.FadeIn,
			OcclusionEnabled = of.OcclusionEnabled,
			ExclusiveEffect = of.ExclusiveEffect,
			InclusiveEffect = of.InclusiveEffect,
			Spatial = of.Spatial,
		}, emitter, at, out _ );
	}

	// The mount fills this while it is loaded: an event name like "Abrams.Charge.Cast" to the
	// cue its .vsndevts describe, so gameplay code can play any mounted event by name.
	internal static Func<string, DeadlockMapAudioSource> ResolveEvent;

	/// <summary>
	/// Whether an event is a one-shot. The game's loop events (a channel's <c>m_strChannelLoopSound</c>, a
	/// projectile's <c>.Lp</c>) sound until something stops them, so a one-shot play of one would never stop.
	/// </summary>
	internal static bool IsOneShot( string eventName )
		=> !string.IsNullOrWhiteSpace( eventName ) &&
			!eventName.EndsWith( "Loop", StringComparison.OrdinalIgnoreCase ) &&
			!eventName.EndsWith( ".Lp", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// One event voice at a point, attenuated and pitched the way the event's own .vsndevts describes, unlike the
	/// beds that manage their own falloff. Null when the mount names no such event, or none of its samples loaded.
	/// </summary>
	internal static SoundHandle PlayEvent( string eventName, Vector3 at, bool report = true )
		=> Cue( eventName, report ) is { } cue ? PlayCue( cue, at ) : null;

	/// <summary>
	/// One event voice on a body: the same cue as <see cref="PlayEvent(string, Vector3, bool)"/>, held on
	/// <paramref name="emitter"/> so it follows the body that produced it. A world position is still right for a
	/// source that does not move, an impact on a wall or a pad.
	/// </summary>
	internal static SoundHandle PlayEvent( string eventName, GameObject emitter, Vector3 at, bool report = true )
		=> Cue( eventName, report ) is { } cue ? PlayCue( cue, emitter, at, out _ ) : null;

	/// <summary>
	/// A loop the caller keeps: a channel's hum, a throw's flight. It plays until <see cref="DeadlockSoundVoice.Stop"/>,
	/// which fades out over the event's own authored fade.
	/// </summary>
	internal static DeadlockSoundVoice PlayEventLoop( string eventName, Vector3 at, bool report = true )
		=> Cue( eventName, report ) is { } cue && PlayCue( cue, null, at, out var second ) is { } handle
			? new DeadlockSoundVoice( handle, cue.FadeOut, second ) : null;

	/// <summary>The same held loop, on the body the cast or the summoned body it belongs to.</summary>
	internal static DeadlockSoundVoice PlayEventLoop( string eventName, GameObject emitter, Vector3 at, bool report = true )
		=> Cue( eventName, report ) is { } cue && PlayCue( cue, emitter, at, out var second ) is { } handle
			? new DeadlockSoundVoice( handle, cue.FadeOut, second ) : null;

	// An event name that resolves to no samples is a sound the game names and the mount cannot play. Recorded
	// once per name so a cue played every frame names itself once rather than once a frame.
	private static readonly HashSet<string> missingCues = new( StringComparer.OrdinalIgnoreCase );
	private static readonly object missingCuesLock = new();

	// A hero or ability whose VData names no cue for a step still runs that step: an empty name is a missing
	// sound, not a reason to throw out of the gameplay call that asked for it. A name the mount was asked for and
	// could not answer is different, and is named once so a silent cast or step has a reason in the log.
	private static DeadlockMapAudioSource Cue( string eventName, bool report )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) || Application.IsDedicatedServer || ResolveEvent is not { } resolve )
			return null;

		if ( resolve( eventName ) is { Tracks.Length: > 0 } cue )
			return cue;

		if ( report )
		{
			bool first;
			lock ( missingCuesLock )
				first = missingCues.Add( eventName );
			if ( first )
				Log.Warning( $"Deadlock audio: no mounted sound event '{eventName}' gives this cue any samples, so it plays nothing." );
		}
		return null;
	}

	private static SoundHandle PlayCue( DeadlockMapAudioSource cue, Vector3 at )
		=> PlayCue( cue, null, at, out _ );

	// Both of an event's tracks share one pitch, the way the game plays them as one sound. The second track rides the
	// cue path only: a component that holds its own handle through PlayAt has nowhere to keep a second voice.
	private static SoundHandle PlayCue( DeadlockMapAudioSource cue, GameObject emitter, Vector3 at, out SoundHandle second )
	{
		second = null;
		var pitch = Between( cue.PitchMin, cue.PitchMax );
		var handle = PlayAt( cue, at, pitch );
		if ( handle is not null && cue.SecondTracks is { Length: > 0 } && cue.SecondVolume > 0f )
		{
			var tracks = cue.SecondTracks.Select( SoundFile.Load ).Where( t => t is { IsValid: true } ).ToList();
			if ( tracks.Count > 0 )
				second = Play( cue, tracks, at, cue.Volume * cue.SecondVolume, cue.FadeIn, pitch: pitch );
		}
		Follow( handle, emitter, at );
		Follow( second, emitter, at );
		if ( handle is null || !cue.Spatial )
			return handle;

		Attenuate( handle, cue );
		Attenuate( second, cue );
		return handle;
	}

	private static void Attenuate( SoundHandle handle, DeadlockMapAudioSource cue )
	{
		if ( handle is null ) return;
		handle.DistanceAttenuation = true;
		if ( cue.Radius > 0f )
			handle.Distance = cue.Radius;

		// The event authors its falloff in dB over normalized distance (volume_falloff_curve_db); the engine wants
		// the same shape as a 0-1 gain curve.
		if ( cue.FalloffDb is { Length: > 1 } curve )
		{
			var gain = new Curve();
			foreach ( var point in curve )
				gain.AddPoint( Math.Clamp( point.x, 0f, 1f ), MathF.Pow( 10, point.y / 20f ) );
			handle.Falloff = gain;
		}
		else if ( cue.MinDistance > 0f && cue.Radius > 0f )
			handle.MinDistance = MathF.Min( cue.MinDistance, cue.Radius );
	}

	private void Stop( DeadlockMapAudioSource source )
	{
		if ( _playing.Remove( source, out var handle ) )
			FadeOut( handle, source.FadeOut );
		if ( _mixes.Remove( source, out var mix ) )
			foreach ( var voice in mix.Voices )
				FadeOut( voice, source.FadeOut );
		foreach ( var layer in source.RandomLayers )
		{
			if ( _randomPlayback.Remove( (source, layer), out var state ) )
				FadeOut( state.Current, source.FadeOut );
		}
	}

	private void FadeOut( SoundHandle handle, float seconds )
	{
		if ( handle is not { IsPlaying: true } )
			return;

		handle.Stop( Math.Max( 0, seconds ) );
		if ( seconds > 0 && handle.IsPlaying )
			_fadingOut.Add( handle );
	}

	protected override void OnDisabled()
	{
		foreach ( var handle in _playing.Values )
			handle.Stop();
		foreach ( var mix in _mixes.Values )
			foreach ( var voice in mix.Voices )
				voice?.Stop();
		foreach ( var state in _randomPlayback.Values )
			state.Current?.Stop();
		foreach ( var handle in _fadingOut )
			handle.Stop();
		_playing.Clear();
		_mixes.Clear();
		_randomPlayback.Clear();
		_fadingOut.Clear();
		_unplayable.Clear();
		SampleFields( null );
		_obscured?.Destroy();
		_obscured = null;
		_zone = null;
		_timeUntilUpdate = 0;
	}
}

/// <summary>
/// A cue gameplay holds open, like a channel's hum or a throw's flight: it rides its emitter and stops with the
/// fade the event itself authors.
/// </summary>
public sealed class DeadlockSoundVoice
{
	private readonly SoundHandle handle;
	private readonly SoundHandle second;
	private readonly float fadeOut;

	internal DeadlockSoundVoice( SoundHandle handle, float fadeOut, SoundHandle second = null )
	{
		this.handle = handle;
		this.fadeOut = fadeOut;
		this.second = second;
	}

	public void Stop()
	{
		if ( second is { IsPlaying: true } )
			second.Stop( MathF.Max( 0f, fadeOut ) );
		if ( handle is { IsPlaying: true } )
			handle.Stop( MathF.Max( 0f, fadeOut ) );
	}

	/// <summary>Whether the cue is still sounding, which a layer with no exit time is held by.</summary>
	internal bool IsPlaying => handle is { IsPlaying: true };

	/// <summary>Where the event has played to, for a state that resumes rather than restarts.</summary>
	internal float Time
	{
		get => handle is { IsPlaying: true } ? handle.Time : 0;
		set
		{
			if ( handle is { IsPlaying: true } && float.IsFinite( value ) && value >= 0 )
				handle.Time = value;
		}
	}

	/// <summary>Stops on a fade the caller sets, which is shorter than the event's own for an interrupt.</summary>
	internal void Stop( float fade )
	{
		if ( handle is { IsPlaying: true } )
			handle.Stop( MathF.Max( 0f, fade ) );
	}
}

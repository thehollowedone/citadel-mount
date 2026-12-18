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

	internal static SoundHandle PlayAt( DeadlockMapAudioSource source, Vector3 at )
	{
		if ( source?.Tracks is not { Length: > 0 } || Application.IsDedicatedServer ) return null;
		var files = source.Tracks.Select( SoundFile.Load ).Where( t => t is { IsValid: true } ).ToList();
		return files.Count > 0 ? Play( source, files, at, source.Volume, source.FadeIn ) : null;
	}

	internal static SoundHandle Play( DeadlockMapAudioSource source, List<SoundFile> tracks, Vector3 origin, float volume, float fade, float pitchScale = 1, float start = 0 )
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
			Pitch = Between( source.PitchMin, source.PitchMax ) * pitchScale,
		}, origin, Math.Max( 0, fade ) );
		if ( handle is not { IsPlaying: true } )
			return null;

		handle.SpacialBlend = source.Spatial ? 1 : 0;
		// Shorter loops (e.g. the shipyard) can end before the largest authored offset.
		if ( start > 0 && float.IsFinite( start ) && tracks.Count == 1 && tracks[0].Duration > 0 )
			handle.Time = start % tracks[0].Duration;
		return handle;
	}

	// The mount fills this while it is loaded: an event name like "Abrams.Charge.Cast" to the
	// cue its .vsndevts describe, so gameplay code can play any mounted event by name.
	internal static Func<string, DeadlockMapAudioSource> ResolveEvent;

	// One-shot event playback, positioned like the teleport cues: distance attenuation on,
	// unlike the beds that manage their own falloff.
	internal static SoundHandle PlayEvent( string eventName, Vector3 at )
	{
		if ( Application.IsDedicatedServer || ResolveEvent?.Invoke( eventName ) is not { Tracks.Length: > 0 } cue )
			return null;
		var handle = PlayAt( cue, at );
		if ( handle is not null ) handle.DistanceAttenuation = true;
		return handle;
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

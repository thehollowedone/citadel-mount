using System;

namespace Deadlock.Particles.Renderers;

/// <summary>Plays a mounted map event once per particle, on the main thread.</summary>
internal sealed class RenderParticleSound( ParticleDefinitionParser parse, DeadlockMapAudioSource source )
	: ParticleFunctionRenderer( parse )
{
	private const int MaxVoices = 12;
	private readonly int _reference = parse.Int32( "m_nCPReference", -1 );
	private readonly ParticleField _volume = parse.ParticleField( "m_nVolumeField", ParticleField.Alpha );
	private readonly ParticleField _pitch = parse.ParticleField( "m_nPitchField", ParticleField.AlphaAlternate );
	private readonly float _volumeScale = parse.Float( "m_flVolumeScale", 1 );
	private readonly float _pitchScale = parse.Float( "m_flPitchScale", 100 ) / 100;
	private readonly Dictionary<int, SoundHandle> _voices = [];
	private readonly HashSet<int> _live = [];
	private List<SoundFile> _tracks;
	private int _seed = -1;
	private int _lastId = -1;

	public static RenderParticleSound TryCreate( ParticleDefinitionParser parse, DeadlockParticleSystem resource )
	{
		var name = parse.Data.GetStringProperty( "m_pszSoundName" );
		if ( string.IsNullOrWhiteSpace( name ) || resource?.LoadParticleSound?.Invoke( name ) is not { } source )
			return null;
		return new( parse, source );
	}

	public override void Act( ParticleCollection particles, ParticleSystemState state )
	{
		if ( Application.IsDedicatedServer )
			return;

		// A replay resets the emission counter. A normal restart preserves existing particles.
		if ( _seed != state.Random.Seed )
		{
			Hide();
			_seed = state.Random.Seed;
			_lastId = -1;
		}

		_live.Clear();
		foreach ( ref var particle in particles.Current )
			_live.Add( particle.UniqueParticleId );
		foreach ( var (id, handle) in _voices )
		{
			if ( _live.Contains( id ) && handle.IsPlaying )
				continue;
			handle.Stop();
			_voices.Remove( id );
		}

		var previous = _lastId;
		foreach ( ref var particle in particles.Current )
		{
			var id = particle.UniqueParticleId;
			_lastId = Math.Max( _lastId, id );
			var position = _reference >= 0 ? state.GetControlPoint( _reference ).Position : particle.Position;
			var distance = System.Numerics.Vector3.Distance( position, state.CameraPosition );
			var volume = source.Volume * source.DistanceGain( distance ) * _volumeScale * particle.GetScalar( _volume );
			if ( !float.IsFinite( volume ) || volume <= 0 )
			{
				if ( _voices.Remove( id, out var silent ) )
					silent.Stop();
				continue;
			}

			if ( _voices.TryGetValue( id, out var current ) )
			{
				current.Position = position;
				current.Volume = volume;
				continue;
			}
			// A finished or culled one-shot must not replay while its particle survives.
			var pitch = _pitchScale * particle.GetScalar( _pitch );
			if ( id <= previous || _voices.Count >= MaxVoices || !float.IsFinite( pitch ) || pitch <= 0 )
				continue;

			_tracks ??= source.Tracks.Select( SoundFile.Load ).Where( x => x is { IsValid: true } ).ToList();
			if ( _tracks.Count > 0 && DeadlockMapAudio.Play( source, _tracks, position, volume, 0, pitch ) is { } voice )
				_voices.Add( id, voice );
		}
	}

	public override void Draw( ParticleCollection particles, ParticleSystemState state, in ParticleView view ) { }

	public override void Hide()
	{
		foreach ( var handle in _voices.Values )
			handle.Stop();
		_voices.Clear();
	}

	public override void Dispose()
	{
		Hide();
		base.Dispose();
	}
}

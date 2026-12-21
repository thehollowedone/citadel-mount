using System;

namespace Deadlock.Particles.Renderers;

/// <summary>Places mounted models emitted outside the particle pass.</summary>
internal sealed class RenderSceneModels( ParticleDefinitionParser parse, SceneWorld world, Model[] variants, float[] cumulative, Material material,
	DeadlockLegacySequence[] clips )
	: ParticleFunctionRenderer( parse )
{
	private readonly List<SceneModel>[] _instances = variants.Select( _ => new List<SceneModel>() ).ToArray();
	private readonly int[] _used = new int[variants.Length];
	private readonly INumberProvider _renderFilter = parse.NumberProvider( "m_flRenderFilter", new LiteralNumberProvider( 1 ) );
	private readonly bool _ignoreRadius = parse.Boolean( "m_bIgnoreRadius", false );
	private readonly bool _suppressTint = parse.Boolean( "m_bSuppressTint", false );
	private readonly bool _ventSteam = parse.Data.GetStringProperty( "m_hOverrideMaterial" ) == "materials/effects/vent_steam_01.vmat";
	private readonly bool _castShadows = !parse.Boolean( "m_bDisableShadows", false ) && !parse.Boolean( "m_bDoNotDrawInParticlePass", false );
	private readonly ParticleField _sequenceField = (ParticleField)parse.Int32( "m_nAnimationField", 13 );
	private readonly ParticleField _frameField = (ParticleField)parse.Int32( "m_nManualFrameField", 8 );
	private readonly bool _manualFrame = parse.Boolean( "m_bManualAnimFrame", false );
	private readonly bool _forceLoop = parse.Boolean( "m_bForceLoopingAnimation", false );
	private readonly string _explicitSequence = parse.Data.GetStringProperty( "m_SequenceName" );
	private readonly IVectorProvider _rotationOffset = parse.VectorProvider( "m_vecLocalRotation", null );
	private readonly IVectorProvider _localOffset = parse.VectorProvider( "m_vecLocalOffset", null );
	private readonly List<ControlPoint> _points = [];
	private readonly ShellBindings _shell = ShellBindings.Read( parse );
	private Dictionary<SceneModel, ShellInstance> _shells;
	private readonly INumberProvider _animationRate = parse.NumberProvider( "m_flAnimationRate", new LiteralNumberProvider( 30 ) );

	// The outer skin uses particle fields to cut holes through to the emissive core.
	// A shared material cannot hold these values: airborne and dropped souls coexist.
	private sealed record ShellBindings( ParticleField Threshold, ParticleField U, ParticleField V )
	{
		public static ShellBindings Read( ParticleDefinitionParser parse )
		{
			if ( parse.Data.GetStringProperty( "m_hOverrideMaterial" ) != "materials/models/particle/generic_soul_orb_shell.vmat" )
				return null;
			ParticleField? threshold = null, u = null, v = null;
			foreach ( var entry in parse.Array( "m_MaterialVars" ) )
			{
				if ( !entry.Data.ContainsKey( "m_nVariableField" ) ) continue;
				var field = entry.ParticleField( "m_nVariableField" );
				switch ( entry.Data.GetStringProperty( "m_strVariable" ) )
				{
					case "$ALPHATEST": threshold = field; break;
					case "$SCROLLX": u = field; break;
					case "$SCROLLY": v = field; break;
				}
			}
			return threshold.HasValue && u.HasValue && v.HasValue ? new( threshold.Value, u.Value, v.Value ) : null;
		}
	}

	private sealed class ShellInstance( Material copy )
	{
		private float cutoff = float.NaN;
		private Vector2 scroll = new( float.NaN, float.NaN );

		public void Apply( ShellBindings fields, ref Particle particle )
		{
			float value = particle.GetScalar( fields.Threshold );
			if ( value is >= 0 and <= 1 && value != cutoff )
				copy.Set( "g_flAlphaTestReference", cutoff = value );
			var speed = new Vector2( particle.GetScalar( fields.U ), particle.GetScalar( fields.V ) );
			if ( float.IsFinite( speed.x ) && float.IsFinite( speed.y ) && speed != scroll )
				copy.Set( "g_vAlbedoScrollSpeed", scroll = speed );
		}
	}

	public static RenderSceneModels TryCreate( ParticleDefinitionParser parse, DeadlockParticleSystem resource, SceneWorld world )
	{
		var animated = parse.Boolean( "m_bAnimated", false );
		if ( parse.Boolean( "m_bOnlyRenderInEffectsWaterPass", false ) )
			return null;

		var models = parse.Array( "m_ModelList" );
		if ( models.Length == 0 || (animated && models.Length != 1) ) return null;
		var variants = new List<Model>();
		var cumulative = new List<float>();
		float total = 0;
		foreach ( var entry in models )
		{
			float weight = entry.Float( "m_flRelativeProbabilityOfSpawn", 1 );
			if ( !float.IsFinite( weight ) || weight <= 0 ||
				entry.Data.GetStringProperty( "m_model" ) is not { Length: > 0 } path ) continue;
			var model = animated ? resource?.LoadLegacyAnimatedModel?.Invoke( path ) : Model.Load( MountedPath( path ) );
			if ( model is not { IsValid: true, IsError: false } ) continue;
			variants.Add( model );
			cumulative.Add( total += weight );
		}
		if ( variants.Count == 0 || !float.IsFinite( total ) ) return null;

		var materialPath = parse.Data.GetStringProperty( "m_hOverrideMaterial" );
		var material = string.IsNullOrEmpty( materialPath ) ? null : Sandbox.Material.Load( MountedPath( materialPath ) );
		if ( !string.IsNullOrEmpty( materialPath ) && !material.IsValid() )
			return null;

		DeadlockLegacySequence[] clips = [];
		if ( animated )
		{
			if ( !variants[0].TryGetData<DeadlockLegacySequences>( out var metadata ) || metadata.Clips.Count == 0 )
				return null;
			clips = [.. metadata.Clips];
		}

		return new( parse, world, variants.ToArray(), cumulative.ToArray(), material, clips );
	}

	public void BindSequences( ParticleSystemSimulation simulation ) => simulation.BindModelSequences( _sequenceField, clips );

	public override void Simulate( ParticleCollection particles, ParticleSystemState state )
	{
		// Act normally runs after child simulation. Children that sample a model
		// at birth need its pose in the parent simulation callback instead.
		if ( state.FirstModelPoint < 0 || GetOperatorRunStrength( state ) <= 0 )
		{
			ReleasePoints( 0 );
			return;
		}
		PlaceModels( particles, state );
	}

	public override void Act( ParticleCollection particles, ParticleSystemState state )
	{
		if ( state.FirstModelPoint < 0 ) PlaceModels( particles, state );
	}

	private void ReleasePoints( int keep )
	{
		while ( _points.Count > keep )
		{
			_points[^1].BoundModel = null;
			_points.RemoveAt( _points.Count - 1 );
		}
	}

	private void PlaceModels( ParticleCollection particles, ParticleSystemState state )
	{
		int published = 0;
		Array.Clear( _used );
		foreach ( ref var particle in particles.Current )
		{
			if ( _renderFilter.NextNumber( ref particle, state ) <= 0 )
				continue;

			var scale = (_ignoreRadius ? 1f : particle.Radius) * RadiusScale.NextNumber( ref particle, state );
			var alpha = particle.Alpha * AlphaScale.NextNumber( ref particle, state );
			if ( !float.IsFinite( scale ) || scale <= 0 || !float.IsFinite( alpha ) || alpha <= 0 )
				continue;

			var angles = particle.Rotation * (180f / MathF.PI);
			var rotation = Rotation.From( angles.Y, angles.X, angles.Z );
			if ( _rotationOffset is not null )
			{
				var offset = _rotationOffset.NextVector( ref particle, state );
				rotation *= Rotation.From( offset.X, offset.Y, offset.Z );
			}
			var transform = new Transform( particle.Position, rotation, scale );
			if ( _localOffset is not null && state.FirstModelPoint >= 0 )
				transform.Position += rotation * (Vector3)_localOffset.NextVector( ref particle, state );
			// A particle keeps its model when older particles disappear and the buffer compacts.
			int variant = 0;
			if ( variants.Length > 1 )
			{
				uint key = unchecked( (uint)particle.ParticleId * 2654435769u );
				float pick = (key >> 8) * (1f / 16777216f) * cumulative[^1];
				while ( variant + 1 < variants.Length && pick >= cumulative[variant] ) variant++;
			}
			var pool = _instances[variant];
			int slot = _used[variant]++;
			if ( slot == pool.Count )
			{
				var instance = new SceneModel( world, variants[variant], transform );
				instance.Flags.CastShadows = _castShadows;
				if ( clips.Length > 0 )
					instance.UseAnimGraph = false;
				if ( material.IsValid() && _shell is not null )
				{
					var copy = material.CreateCopy( "Soul shell" );
					(_shells ??= []).Add( instance, new ShellInstance( copy ) );
					instance.SetMaterialOverride( copy );
				}
				else if ( material.IsValid() )
					instance.SetMaterialOverride( material );
				if ( OnlyRenderInEffectsBloomPass )
				{
					// RenderOptions is provided by a renderer. This one never enters the scene.
					var options = new ModelRenderer().RenderOptions;
					options.Game = false;
					options.Bloom = true;
					options.Apply( instance );
				}
				pool.Add( instance );
			}

			var sceneModel = pool[slot];
			if ( _shells is not null && _shells.TryGetValue( sceneModel, out var shell ) )
				shell.Apply( _shell, ref particle );
			sceneModel.Transform = transform;
			var color = _suppressTint ? System.Numerics.Vector3.One : particle.Color * ColorScale.NextVector( ref particle, state );
			// The post-process pass decodes the shared effects layer at 64x.
			// Keep this beam separate from the low-alpha model in the main view.
			if ( OnlyRenderInEffectsBloomPass )
				color /= DeadlockPostProcess.BloomLayerRange;
			if ( _ventSteam )
			{
				// Avoid a solid veil when the camera enters an overlapping group.
				float t = Math.Clamp( (System.Numerics.Vector3.Distance( particle.Position, state.CameraPosition ) - 24) / 120, 0, 1 );
				alpha *= .08f + .92f * t * t * (3 - 2 * t);
			}
			sceneModel.ColorTint = new Color( color.X, color.Y, color.Z, Math.Clamp( alpha, 0, 1 ) );
			sceneModel.RenderingEnabled = true;
			if ( clips.Length > 0 )
				ApplyAnimation( sceneModel, ref particle, state );
			bool publish = state.FirstModelPoint >= 0 && published < state.ModelPointCount;
			// A pooled SceneModel has no SkinnedModelRenderer to evaluate its pose.
			// Sample the assigned frame even when no child consumes a model point.
			// Particle age already advances the sequence clock.
			if ( clips.Length > 0 || publish )
				sceneModel.Update( 0f );
			if ( publish )
			{
				var point = state.OverrideControlPoint( state.FirstModelPoint + published );
				if ( published < _points.Count && _points[published] != point ) ReleasePoints( published );
				if ( published == _points.Count ) _points.Add( point );
				published++;
				point.Position = transform.Position;
				point.Orientation = rotation.Forward;
				point.Rotation = new System.Numerics.Quaternion( rotation.x, rotation.y, rotation.z, rotation.w );
				if ( point.BoundModel?.Matches( particle.ParticleId, sceneModel ) != true )
					point.BoundModel = new ParticleModelBinding( particle.ParticleId, sceneModel, variants[variant] );
			}
		}
		ReleasePoints( published );

		for ( int i = 0; i < _instances.Length; i++ )
			for ( int index = _used[i]; index < _instances[i].Count; index++ )
				_instances[i][index].RenderingEnabled = false;
	}

	private void ApplyAnimation( SceneModel instance, ref Particle particle, ParticleSystemState state )
	{
		var index = (int)particle.GetScalar( _sequenceField );
		var clip = string.IsNullOrEmpty( _explicitSequence ) ? clips.FirstOrDefault( item => item.Index == index )
			: clips.FirstOrDefault( item => item.Name == _explicitSequence );
		if ( clip is null )
			return;

		var frame = _manualFrame ? particle.GetScalar( _frameField ) : particle.Age * _animationRate.NextNumber( ref particle, state );
		if ( !float.IsFinite( frame ) )
			return;

		var sequence = instance.CurrentSequence;
		if ( !string.Equals( sequence.Name, clip.Name, StringComparison.Ordinal ) )
			sequence.Name = clip.Name;

		var time = MathF.Max( 0, frame / clip.FramesPerSecond );
		var duration = sequence.Duration;
		sequence.Time = duration > 0 && (_forceLoop || clip.Looping) ? time % duration : MathF.Min( time, duration );
	}

	public override void Hide()
	{
		ReleasePoints( 0 );
		foreach ( var pool in _instances )
			foreach ( var instance in pool ) instance.RenderingEnabled = false;
	}

	public override void Draw( ParticleCollection particles, ParticleSystemState systemState, in ParticleView view )
	{
		// These models draw through the scene world instead of the sprite pass.
	}

	public override void Dispose()
	{
		ReleasePoints( 0 );
		_shells?.Clear();
		foreach ( var pool in _instances )
		{
			foreach ( var instance in pool ) instance.Delete();
			pool.Clear();
		}
		base.Dispose();
	}

	private static string MountedPath( string path ) => DeadlockMounts.Path( path.Replace( '\\', '/' ) );
}

using System;
using System.IO;
using System.Threading.Tasks;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Loads a Deadlock map (maps/name.vpk) as a scene, as the game builds it: the world nodes' placed models and
/// aggregate geometry, the world collision split by collision attribute, every entity of the entity lumps, and the
/// baked and realtime lighting the Deadlock shaders light it with.
/// </summary>
internal sealed partial class MapLoader( string mapName ) : SceneLoader<DeadlockMount>
{
	/// <summary>
	/// Maps whose large textures load mips down, to take less video memory (see
	/// <see cref="DeadlockMount.LoadTexture(string, int)"/>). dl_midtown's material textures are about 4 GB at full
	/// detail and 1.3 GB a mip down, while its lighting (lightmaps, cubemaps, probes, fog) keeps its full detail.
	/// The maps share the level so their cache keys match: adapter capacity says nothing about what is left for
	/// this scene after the editor and other apps.
	/// </summary>
	private int TextureLevel { get; } = mapName.Equals( "dl_midtown", StringComparison.OrdinalIgnoreCase )
		|| mapName.Equals( "dl_hideout", StringComparison.OrdinalIgnoreCase )
		|| mapName.Equals( "new_player_basics", StringComparison.OrdinalIgnoreCase ) ? 2 : 0;

	/// <summary>
	/// The map's name in the picker, in the game's own words: the player maps by the district they play, the
	/// developer maps by the mode that runs on them. citadel_main_english.txt has "Hideout" for
	/// <c>citadel_settings_hideoutkeybinds</c>, "Sandbox Mode" for <c>Citadel_RosterMode_HeroTesting</c> and
	/// "Basics Tutorial" for <c>Basics_Tutorial_Title</c>; Midtown is the district the VO calls the map by.
	/// A map this build hasn't heard of keeps the picker's file name.
	/// </summary>
	public override string Title => mapName.ToLowerInvariant() switch
	{
		"dl_hideout" => "Hideout",
		"dl_midtown" => "Midtown",
		"hero_testing" => "Sandbox Mode",
		"new_player_basics" => "Basics Tutorial",
		_ => null,
	};

	/// <summary>
	/// Native models the current build made (aggregates, collision), held until the next build or unload.
	/// The scene's renderers and colliders reference the models they use themselves.
	/// </summary>
	private readonly List<Model> _models = [];

	private readonly HashSet<string> _missingModels = new( StringComparer.OrdinalIgnoreCase );
	private bool _built;
	private bool _preparing;

	/// <summary>
	/// Where one load's time and memory went: elapsed time since the load started, managed heap and process
	/// working set at each point of the load. Reported as one log line per build, with the first sound cue's
	/// parse either inside that line or on its own.
	/// </summary>
	private readonly List<(string Moment, long Milliseconds, long Heap, long WorkingSet)> _load = [];
	private System.Diagnostics.Stopwatch _clock;
	private string _cue;
	private bool _building;
	private bool _logged;
	private bool _cueReported;

	// A sample never forces a collection, so measuring leaves the load it measures alone.
	private void Mark( string moment )
	{
		if ( _load.Any( x => x.Moment == moment ) )
			return;

		_clock ??= System.Diagnostics.Stopwatch.StartNew();
		_load.Add( (moment, _clock.ElapsedMilliseconds, GC.GetTotalMemory( false ), Environment.WorkingSet) );
	}

	/// <summary>
	/// The mount parses every sound event in the game at the first cue. Inside a load that parse is one of the
	/// load's moments; after the load line it gets a line of its own.
	/// </summary>
	internal bool MarkFirstCue( int events, long milliseconds )
	{
		if ( _cueReported || (!_building && !_logged) )
			return false;

		_cueReported = true;
		if ( _building )
		{
			Mark( "after first cue" );
			_cue = $"{events} sound events in {milliseconds} ms";
			return true;
		}

		Log.Info( $"{mapName}: first sound cue {milliseconds} ms after the load: {events} sound events, " +
			$"managed heap {GC.GetTotalMemory( false ) / 1048576} MiB." );
		return true;
	}

	private void LogLoad()
	{
		_logged = true;
		if ( _load.Count == 0 )
			return;

		static string MiB( long bytes ) => (bytes / 1048576).ToString();

		var moments = string.Join( ", ", _load.Select( x =>
			$"{x.Moment} {x.Milliseconds} ms / {MiB( x.Heap )} MiB heap / {MiB( x.WorkingSet )} MiB set" ) );
		Log.Info( $"{mapName}: load {moments}." + (_cue is null ? "" : $" First sound cue: {_cue}.") );
		_load.Clear();
	}

	// SceneLoader.BuildScene is synchronous even for mount:// requests made via LoadAsync.
	// Prime the same reduced-model cache in bounded main-thread slices before entering it.
	internal async Task Prepare( DeadlockMount mount, Func<bool> active )
	{
		if ( TextureLevel == 0 || _built || _prepared is not null ) return;
		while ( _preparing )
		{
			await Task.Delay( 1 );
			if ( _built || _prepared is not null || DeadlockMount.Current != mount || !active() ) return;
		}
		_preparing = true;
		try
		{
			await PrepareWorld( mount, () => !_built && DeadlockMount.Current == mount && active() );
		}
		finally
		{
			_preparing = false;
		}
	}

	private async Task PrepareWorld( DeadlockMount mount, Func<bool> active )
	{
		var path = $"maps/{mapName}/world.vwrld_c";
		if ( !mount.FileExists( path ) ) return;
		Mark( "before decode" );
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var world = new CompiledWorld( mount.ReadFile( path ) );
		var prepared = new PreparedWorld( world );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var aggregates = new List<WorldAggregate>();
		foreach ( var node in ReadNodes( mount, world ) )
		{
			prepared.Placements.Add( (node.SceneObjects, node.MaterialOverrides) );
			aggregates.AddRange( node.Aggregates );
			foreach ( var obj in node.SceneObjects )
			{
				if ( timer.ElapsedMilliseconds >= 12 )
				{
					await Task.Delay( 1 );
					if ( !active() ) return;
					timer.Restart();
				}
				if ( !string.IsNullOrWhiteSpace( obj.Model ) && seen.Add( obj.Model ) )
					mount.LoadModel( CompiledWorld.NormalizePath( obj.Model ), TextureLevel );
			}
		}
		var upload = await UploadAggregates( mount, aggregates, active );
		if ( upload is null || !active() ) return;
		prepared.Cells = await BuildCells( upload, aggregates, active );
		if ( prepared.Cells is null || !active() ) return;
		upload = null;
		aggregates.Clear();

		if ( mount.FileExists( CollisionPath ) )
		{
			var groups = await Task.Run( () => DecodeCollision( mount ) );
			if ( !active() ) return;
			timer.Restart();
			foreach ( var group in groups )
			{
				prepared.Collision.Add( group );
				if ( timer.ElapsedMilliseconds < 12 ) continue;
				await Task.Delay( 1 );
				if ( !active() ) return;
				timer.Restart();
			}
		}

		prepared.Entities = await Task.Run( () => ReadEntities( mount, world ) );
		if ( !active() ) return;
		_holidayCrates = MountedBreakable.HasHolidayCrates( mapName, prepared.Entities );
		timer.Restart();
		foreach ( var entity in prepared.Entities )
		{
			if ( timer.ElapsedMilliseconds >= 12 )
			{
				await Task.Delay( 1 );
				if ( !active() ) return;
				timer.Restart();
			}
			if ( entity.Classname.StartsWith( "light_", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( EntityModel( entity, mount ).Path is { } model ) LoadEntityModel( entity, model, mount );
		}
		if ( active() )
		{
			_prepared = prepared;
			Mark( "after decode" );
		}
	}

	protected override void OnSceneUnloaded()
	{
		_prepared = null;
		_built = false;
		_load.Clear();
		_clock = null;
		_logged = false;
		_cueReported = false;
		_cue = null;
		ReleaseModels();
		ClearBuildState();
	}

	// A reload loads into the same SceneFile, so OnSceneUnloaded doesn't run between builds:
	// each build releases the previous one's models itself.
	private void ReleaseModels()
	{
		_models.Clear();
		_models.TrimExcess();
	}

	private void ClearBuildState()
	{
		_collisionRoot = null;
		_worldBounds = null;
		_missingModels.Clear();
		_stormFades.Clear();
		_projectionSurfaces.Clear();
		_projectionSurfaces.TrimExcess();
	}

	protected override void BuildScene()
	{
		DeadlockMount.EnsureGameTypes();

		var worldPath = $"maps/{mapName}/world.vwrld_c";
		if ( !Host.FileExists( worldPath ) )
		{
			Log.Warning( $"{mapName}: the map has no world." );
			return;
		}

		_building = true;
		Mark( "before decode" );
		ReleaseModels();

		var prepared = _prepared;
		_prepared = null;
		var world = prepared?.World ?? new CompiledWorld( Host.ReadFile( worldPath ) );
		Mark( "after decode" );
		Log.Info( $"{mapName}: material texture mip {TextureLevel}, adapter memory {Engine.SystemInfo.GpuMemory} bytes." );

		BuildWorld( world, prepared );
		prepared?.ReleaseGeometry();
		Mark( "after build" );
		BuildCollision( prepared );
		var entities = BuildEntities( prepared?.Entities ?? ReadEntities( Host, world ) );
		Mark( "after entities" );
		prepared?.ReleaseDecoded();
		BuildLighting( world, entities );
		BuildFog( entities );
		BuildAudio( entities );
		LogLoad();
		_building = false;
		new GameObject( true, "Frame probe" ).Components.Create<global::Deadlock.DeadlockPerfProbe>();
		ClearBuildState();
		_built = true;
	}

	private string CollisionPath => $"maps/{mapName}/world_physics.vmdl_c";

	// ReadPhysics runs immediately. The iterator creates native models only when
	// its caller enumerates the groups back on the game thread.
	private IEnumerable<(string[] Tags, Model Model)> DecodeCollision( DeadlockMount mount )
	{
		var model = new CompiledModel( mount.ReadFile( CollisionPath ) );
		return new ModelImporter( mount, model, $"maps/{mapName}/world_physics" ).ImportCollisionGroups( model.ReadPhysics() );
	}

	/// <summary>
	/// World collision: maps/name/world_physics.vmdl, one static collider per collision attribute, tagged with
	/// what the attribute interacts as (solid, playerclip, npcclip, sky...).
	/// </summary>
	private void BuildCollision( PreparedWorld prepared )
	{
		_collisionRoot = null;
		_worldBounds = null;
		if ( !Host.FileExists( CollisionPath ) )
			return;

		var root = new GameObject( true, "Collision" );
		_collisionRoot = root;
		var groups = prepared?.Collision ?? DecodeCollision( Host );

		foreach ( var (tags, model) in groups )
		{
			_models.Add( model );

			var collision = new GameObject( true, tags.Length > 0 ? string.Join( ", ", tags ) : "default" );
			collision.SetParent( root, false );
			if ( !tags.Contains( "Citadel_Obscured", StringComparer.OrdinalIgnoreCase ) )
				collision.Tags.Add( "dlterrain" );

			foreach ( var tag in tags )
				collision.Tags.Add( tag.ToLowerInvariant() );

			var collider = collision.Components.Create<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
			// Physics-only models have no render bounds, and the scene has not started yet.
			var bounds = model.PhysicsBounds;
			if ( bounds.Size.LengthSquared > 0 && float.IsFinite( bounds.Size.LengthSquared ) )
				_worldBounds = _worldBounds?.AddBBox( bounds ) ?? bounds;

			// Cosmic veils only block sight: heroes, bullets and abilities pass through them.
			if ( tags.Contains( "Citadel_Obscured", StringComparer.OrdinalIgnoreCase ) )
				collider.IsTrigger = true;
		}
	}

	/// <summary>
	/// A mounted model by the path a map refers to it by, at the map's <see cref="TextureLevel"/>, or null if it
	/// isn't in the game's content.
	/// </summary>
	private Model LoadModel( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;

		return Host.LoadModel( CompiledWorld.NormalizePath( path ), TextureLevel );
	}

	/// <summary>
	/// A 3x4 matrix as a transform. Its columns are the scaled axes; a mirroring matrix gets a negative Y scale.
	/// </summary>
	private static Transform ToTransform( Matrix3x4 matrix )
	{
		var m = matrix.Values;
		var x = new Vector3( m[0], m[4], m[8] );
		var y = new Vector3( m[1], m[5], m[9] );
		var z = new Vector3( m[2], m[6], m[10] );
		var position = new Vector3( m[3], m[7], m[11] );

		if ( x.Length <= 0 || z.Length <= 0 )
			return new Transform( position );

		var scale = new Vector3( x.Length, y.Length, z.Length );
		if ( Vector3.Dot( Vector3.Cross( x, y ), z ) < 0 )
			scale.y = -scale.y;

		return new Transform( position, Rotation.LookAt( x.Normal, z.Normal ), scale );
	}
}

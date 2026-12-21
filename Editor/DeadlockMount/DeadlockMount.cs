using System;
using System.IO;
using System.Threading.Tasks;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Mounts Deadlock's compiled Source 2 content from its VPKs.
/// </summary>
public sealed partial class DeadlockMount : BaseGameMount
{
	private const long AppId = 1422450;

	/// <summary>
	/// Content folders under <c>game/</c>, highest priority first, as listed in Deadlock's gameinfo.
	/// </summary>
	private static readonly string[] SearchPaths = ["citadel", "core"];

	private readonly List<VpkArchive> _archives = [];
	private readonly Dictionary<string, MapLoader> _mapLoaders = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, VpkArchive> _files = new( StringComparer.OrdinalIgnoreCase );
	private BaseFileSystem _steamFiles;

	// Importers capture one generation. A finishing worker may still publish to
	// the old dictionary after shutdown, but cannot seed the next mount.
	internal Dictionary<uint, Texture> SolidTextures { get; private set; } = [];
	internal System.Collections.Concurrent.ConcurrentDictionary<string, ModelImporter.UvScaleByModel> UvScales { get; private set; } = new( StringComparer.OrdinalIgnoreCase );

	public override string Ident => global::Deadlock.DeadlockMounts.Ident;
	public override string Title => "Citadel Mount";
	public override long? SteamAppId => AppId;

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		IsMounted = false;

		_steamFiles = context.GetFileSystem( AppId );
		IsInstalled = _steamFiles?.FileExists( "game/citadel/pak01_dir.vpk" ) == true;
		Log.Info( $"Deadlock mount {typeof( DeadlockMount ).Assembly.GetName().Version}: Steam archive available = {IsInstalled}." );
	}

	protected override Task Mount( MountContext context )
	{
		CloseArchives();
		if ( !IsInstalled || _steamFiles is null )
		{
			context.AddError( "Deadlock's Steam install or main VPK could not be found." );
			return Task.CompletedTask;
		}

		foreach ( var searchPath in SearchPaths )
		{
			var path = $"game/{searchPath}/pak01_dir.vpk";
			if ( !_steamFiles.FileExists( path ) )
				continue;

			try
			{
				OpenArchive( path );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
			{
				Log.Warning( $"Couldn't open '{path}': {e.Message}" );
				context.AddError( $"Couldn't open '{path}': {e.Message}" );
			}
		}

		// Map VPKs come after the base content, which wins where a map bundles a file under the same path.
		var maps = new List<string>();
		const string mapsDirectory = "game/citadel/maps";

		if ( _steamFiles.DirectoryExists( mapsDirectory ) )
		{
			foreach ( var mapFile in _steamFiles.FindFile( mapsDirectory, "*.vpk", false ).Order( StringComparer.OrdinalIgnoreCase ) )
			{
				var path = $"{mapsDirectory}/{System.IO.Path.GetFileName( mapFile )}";
				var mapName = System.IO.Path.GetFileNameWithoutExtension( path );

				try
				{
					var archive = OpenArchive( path );
					// The game's boot map isn't a playable scene; the official mount skips it the same way.
					if ( mapName != "start" && archive.Contains( $"maps/{mapName}/world.vwrld_c" ) )
						maps.Add( mapName );
				}
				catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
				{
					Log.Warning( $"Couldn't open '{path}': {e.Message}" );
					context.AddError( $"Couldn't open '{path}': {e.Message}" );
				}
			}
		}

		foreach ( var mapName in maps )
		{
			var loader = new MapLoader( mapName );
			_mapLoaders[mapName] = loader;
			context.Add( ResourceType.Scene, $"maps/{mapName}", loader );
		}

		int models = 0, materials = 0, textures = 0, particles = 0, graphs = 0;

		foreach ( var file in _files.Keys )
		{
			// Resources are registered under their source name, without the compiled "_c" suffix.
			var extension = System.IO.Path.GetExtension( file );

			if ( extension.Equals( ".vmdl_c", StringComparison.OrdinalIgnoreCase ) )
			{
				context.Add( ResourceType.Model, file[..^2], new ModelLoader( file ) );
				models++;
			}
			else if ( extension.Equals( ".vmat_c", StringComparison.OrdinalIgnoreCase ) )
			{
				context.Add( ResourceType.Material, file[..^2], new MaterialLoader( file ) );
				materials++;
			}
			else if ( extension.Equals( ".vtex_c", StringComparison.OrdinalIgnoreCase ) )
			{
				context.Add( ResourceType.Texture, file[..^2], new TextureLoader( file ) );
				textures++;
			}
			else if ( extension.Equals( ".vsvg_c", StringComparison.OrdinalIgnoreCase ) )
			{
				// Vector graphics: the interface icons the stylesheets name, rasterized from the SVG the file holds.
				context.Add( ResourceType.Texture, file[..^2], new VsvgLoader( file ) );
				textures++;
			}
			else if ( extension.Equals( ".vpcf_c", StringComparison.OrdinalIgnoreCase ) )
			{
				// Particle systems are game resources the Deadlock Particle Effect component plays.
				context.Add( ResourceType.GameResource, file[..^2], new ParticleLoader( file ) );
				particles++;
			}
			else if ( extension.Equals( ".vnmgraph_c", StringComparison.OrdinalIgnoreCase ) )
			{
				// Animation graphs, with the clips they play, for the Deadlock Animator.
				context.Add( ResourceType.GameResource, file[..^2], new AnimationGraphLoader( file ) );
				graphs++;
			}
			else if ( extension.Equals( ".vdata_c", StringComparison.OrdinalIgnoreCase ) )
			{
				// VData (heroes, abilities...), for game code that plays by the game's numbers.
				context.Add( ResourceType.GameResource, file[..^2], new VDataLoader( file ) );
			}
		}

		// The decal groups a weapon's m_strDecal names, resolved to the sheet cells they paint and the sizes and
		// lifetimes those carry.
		context.Add( ResourceType.GameResource, "decals/groups", new DecalGroupsLoader() );

		// The surface response: the material each surface's footsteps are sampled from, and the effect and decal
		// group a bullet on it leaves.
		context.Add( ResourceType.GameResource, "surfaces/table", new SurfaceTableLoader() );

		// The game's words: every loose localisation group's English table, at localization/<group>. Loose, so it
		// is indexed from the install's own filesystem rather than the VPKs.
		foreach ( var group in LocalizationGroups() )
			context.Add( ResourceType.GameResource, $"localization/{group}", new LocalizationLoader( group ) );

		// One s&box surface per Deadlock surface property, served on demand at surfaces/<property>.
		context.Add( ResourceType.GameResource, "surfaces", new MountSurfaceLoader() );

		ReadGameBuild();
		Log.Info( $"Mounted {_files.Count} files from {_archives.Count} VPKs: {maps.Count} maps, {models} models, {materials} materials, {textures} textures, {particles} particle systems, {graphs} animation graphs." );
		Log.Info( $"Deadlock build: {GameBuild}." );

		RegisterAudio( context );
		RegisterVoice();
		RegisterPrefabs( context );
		IsMounted = _files.Count > 0;
		Current = this;
		global::Deadlock.DeadlockHero.AvailableHeroes = () => GetHeroes().Select( x => (x.Name, x.Title) ).ToArray();
		global::Deadlock.DeadlockMap.PrepareResources = (name, active) =>
		{
			// The decal catalog builds the sheet textures a bullet leaving a mark draws with, so it's built under
			// the map's loading screen rather than on the first shot.
			global::Deadlock.DeadlockDecalCatalog.Load();
			// The map's collision shapes and its materials name surface properties, so every one is registered
			// before the map builds.
			EnsureSurfaces();
			return _mapLoaders.TryGetValue( name, out var loader ) ? loader.Prepare( this, active ) : Task.CompletedTask;
		};
		EnsureGameTypes();
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		CloseArchives();
	}

	private VpkArchive OpenArchive( string path )
	{
		var archive = new VpkArchive( path, name => _steamFiles.OpenRead( name, FileMode.Open ) );
		lock ( _files )
		{
			_archives.Add( archive );
			// Earlier search paths win, like the game's own filesystem.
			foreach ( var file in archive.Files )
				_files.TryAdd( file, archive );
		}

		return archive;
	}

	private void CloseArchives()
	{
		// A map unload may leave another scene using this mount. Only the current
		// mount can retire shared render state, on shutdown or before remounting.
		if ( Current == this )
		{
			Current = null;
			global::Deadlock.DeadlockHero.AvailableHeroes = null;
			global::Deadlock.DeadlockMap.PrepareResources = null;
			global::Deadlock.DeadlockRenderCache.Release();
		}

		// GetVData holds its cache lock while ReadFile takes the archive lock.
		// Shutdown must wait for that reader before locking the file index.
		lock ( _resolvedVData )
		lock ( _files )
		{
			foreach ( var archive in _archives )
				archive.Dispose();

			_archives.Clear();
			_files.Clear();
			_mapLoaders.Clear();
			ClearSurfaces();
			ClearVData();
			lock ( _resolvedVData ) snowCarvers = null;
			ClearReduced();
			SolidTextures = [];
			UvScales = new( StringComparer.OrdinalIgnoreCase );
			ClearParticles();
			_legacyAnimatedModels.Clear();
			_mapSoundEvents = null;
			_heroes = null;
		}
	}

	internal bool FileExists( string path )
	{
		lock ( _files ) return _files.ContainsKey( path );
	}

	/// <summary>
	/// Reads a file from the mounted VPKs, by its path inside the game's content, e.g. <c>models/foo.vmdl_c</c>.
	/// </summary>
	internal byte[] ReadFile( string path, int maxLength = int.MaxValue )
	{
		VpkArchive archive;
		path = path.Replace( '\\', '/' );

		lock ( _files )
		{
			if ( !_files.TryGetValue( path, out archive ) )
				throw new FileNotFoundException( $"'{path}' is not in {Title}'s content.", path );
		}

		return archive.ReadFile( path, maxLength );
	}

	/// <summary>
	/// Loads a mounted material by the path a model or map refers to it by, e.g. <c>materials/foo.vmat</c>.
	/// Falls back to the default material when it isn't in the game's content.
	/// </summary>
	private readonly HashSet<string> _missingMaterials = new( StringComparer.OrdinalIgnoreCase );

	internal Material LoadMaterial( string path )
	{
		if ( !string.IsNullOrWhiteSpace( path ) )
		{
			path = path.Replace( '\\', '/' );

			try
			{
				if ( FileExists( path + "_c" ) && Material.Load( $"mount://{Ident}/{path}" ) is { IsValid: true } material )
					return material;
			}
			catch ( Exception e )
			{
				// A material that fails to build leaves the mesh on s&box's white default, which reads
				// as an engine failure in play. Name it once so the next report points at the material.
				Log.Warning( $"Couldn't load {path}: {e.Message}" );
			}

			// A model or map can name a material the VPKs never shipped. The mesh then draws the default white
			// surface, which reads as a lighting fault rather than a missing file; name the path once, because
			// every mesh that shares it would otherwise repeat the line.
			if ( !FileExists( path + "_c" ) && _missingMaterials.Add( path ) )
				Log.Warning( $"{Title}: material '{path}' is not in the mounted content, so its meshes draw the default material." );
		}

		return Material.Load( "materials/default.vmat" );
	}

	/// <summary>
	/// Loads a mounted texture by the path a material refers to it by, e.g. <c>materials/foo_png_1234.vtex</c>.
	/// Returns null when it isn't in the game's content.
	/// </summary>
	internal Texture LoadTexture( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;

		path = path.Replace( '\\', '/' );

		if ( !FileExists( path + "_c" ) )
			return null;

		var texture = Texture.Load( $"mount://{Ident}/{path}", false );
		return texture is { IsValid: true, IsError: false } ? texture : null;
	}

	/// <summary>
	/// A texture's average colour, from its header alone.
	/// </summary>
	internal float[] ReadTextureReflectivity( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) || !FileExists( path + "_c" ) )
			return null;

		return ReadTextureHeader( path ).Reflectivity;
	}

	/// <summary>
	/// A texture's header, without necessarily reading its pixel data.
	/// </summary>
	internal CompiledTexture ReadTextureHeader( string path )
	{
		// The header and block table come before the pixel data, so a small prefix is usually enough.
		try
		{
			return new CompiledTexture( ReadFile( path + "_c", 4096 ) );
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
		{
			try
			{
				return new CompiledTexture( ReadFile( path + "_c", 64 * 1024 ) );
			}
			catch ( Exception larger ) when ( larger is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException )
			{
				return new CompiledTexture( ReadFile( path + "_c" ) );
			}
		}
	}
}

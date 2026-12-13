using System;
using System.Threading.Tasks;

namespace Deadlock;

/// <summary>
/// Puts a mounted Deadlock map into this scene, the way <see cref="MapInstance"/> does for Hammer maps. The map's
/// objects become unsaved children of this GameObject: they show in the editor without being written into the
/// scene file, and load again when the game starts. Put your player, camera and game logic in the same scene.
/// </summary>
/// <remarks>
/// Mounted map scenes are read only, and pressing play on one plays the map as mounted, without anything added to
/// it in the editor. This component is how a scene of your own gets the map.
/// </remarks>
[Title( "Deadlock Map" ), Category( "Deadlock" ), Icon( "map" )]
public partial class DeadlockMap : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// The map's name, as in game/citadel/maps: dl_midtown, dl_hideout, new_player_basics...
	/// </summary>
	[Property]
	public string MapName { get; set; } = "dl_midtown";

	/// <summary>Apply the installed map's initial camp delays when this scene starts.</summary>
	[Property] public bool UseCampStartTimes { get; set; }
	[Property] public bool PlayWinterShow { get; set; }

	/// <summary>
	/// Select a hero to spawn when the map loads in a scene without a player controller or hero.
	/// Leave this empty to use the host game's player and camera.
	/// </summary>
	[Property, Editor( "deadlock_hero" )]
	public string SpawnHero { get; set; } = "";

	/// <summary>
	/// The mounted scene the map loads from.
	/// </summary>
	public string ScenePath => $"mount://deadlock/maps/{MapName}.scene";

	private string _loadedMap;
	private string _missingMap;
	private int _revision;
	private Task _loading;
	private bool started;
	private readonly List<GameObject> loadedRoots = [];
	public static Func<string, Func<bool>, Task> PrepareResources { private get; set; }

	protected override Task OnLoad( LoadingContext context )
	{
		// In game, load while the scene loads, so the map is there before anything spawns into it.
		return Active ? LoadMapAsync() : Task.CompletedTask;
	}

	protected override void OnStart()
	{
		started = true;
		if ( !string.IsNullOrEmpty( _loadedMap ) ) SpawnSelectedHero();
	}

	private void SpawnSelectedHero()
	{
		if ( !Game.IsPlaying || Scene.IsEditor || string.IsNullOrWhiteSpace( SpawnHero ) ||
			Scene.GetAllComponents<PlayerController>().Any( pc => pc.Active ) || Scene.GetAllComponents<DeadlockHero>().Any() )
			return;

		var player = new GameObject( false, "Player" );
		loadedRoots.Add( player );
		player.WorldPosition = WorldPosition;
		player.Components.Create<DeadlockHero>().Hero = SpawnHero;
		player.Enabled = true;
	}

	protected override void OnUpdate()
	{
		// Loads the map once the component is enabled, and again when its name changes in the inspector to another
		// map. Not in OnEnabled: adding the component in the editor enables it inside its own creation, and building
		// the map's objects there left their renderers half set up and crashed s&box.
		if ( _loading is not { IsCompleted: false } && _loadedMap != MapName && _missingMap != MapName )
			_ = LoadMapAsync();
	}

	protected override void OnDisabled() => UnloadMap();

	protected override void OnDestroy() => UnloadMap();

	// Only request resources asynchronously. Deserialize inside the owning scene on the game thread.
	public Task LoadMapAsync()
	{
		if ( _loading is { IsCompleted: false } ) return _loading;
		return _loading = RequestMap();
	}

	private async Task RequestMap()
	{
		while ( this.IsValid() && Active && _loadedMap != MapName )
		{
			if ( string.IsNullOrWhiteSpace( MapName ) )
			{
				LoadMap();
				return;
			}
			var requested = MapName;
			var revision = _revision;
			bool applying = false;
			try
			{
				if ( PrepareResources is { } prepare )
				{
					await prepare( requested, () => this.IsValid() && Active && revision == _revision && requested == MapName );
					if ( !this.IsValid() || !Active || revision != _revision ) return;
					if ( requested != MapName ) continue;
				}
				var file = await SceneFile.LoadAsync( ScenePath );
				if ( !this.IsValid() || !Active || revision != _revision ) return;
				if ( requested != MapName ) continue;
				using var scope = Scene.Push();
				applying = true;
				ApplyMap( file );
				return;
			}
			catch ( Exception e )
			{
				if ( !this.IsValid() || !Active ) return;
				if ( !applying && revision != _revision ) return;
				if ( requested != MapName ) continue;
				if ( applying && _loadedMap == requested ) UnloadMap();
				_missingMap = requested;
				Log.Warning( $"Unable to load {requested}: {e.Message}" );
				return;
			}
		}
	}

	public void LoadMap()
	{
		if ( string.IsNullOrWhiteSpace( MapName ) )
		{
			UnloadMap();
			_loadedMap = MapName;
			return;
		}

		// A name that isn't a map (one being typed in the inspector, a letter at a time) keeps the map that's loaded.
		_revision++;
		_loading = null;
		ApplyMap( SceneFile.Load( ScenePath ) );
	}

	private void ApplyMap( SceneFile sceneFile )
	{
		if ( sceneFile?.GameObjects is null )
		{
			_missingMap = MapName;
			Log.Warning( $"{GameObject.Name}: couldn't load the Deadlock map '{MapName}' ({ScenePath}). Is the Deadlock mount enabled?" );
			return;
		}

		UnloadMap();
		_missingMap = null;
		_loadedMap = MapName;

		// The map's colliders would join that body and the whole map would move with it.
		if ( Components.GetInAncestorsOrSelf<Rigidbody>() is { } rigidbody )
			Log.Warning( $"{GameObject.Name}: Deadlock Map is under '{rigidbody.GameObject.Name}', which has a Rigidbody, so the map will move with it. Put it on an empty GameObject." );

		using var scope = Scene.Push();
		try
		{
			CreateContents( sceneFile, GameObject );
			if ( started ) SpawnSelectedHero();
		}
		catch
		{
			UnloadMap();
			throw;
		}
	}

	private void CreateContents( SceneFile sceneFile, GameObject parent )
	{
		foreach ( var json in sceneFile.GameObjects )
		{
			var gameObject = new GameObject( false );
			if ( parent == GameObject ) loadedRoots.Add( gameObject );
			gameObject.Flags |= GameObjectFlags.NotSaved;
			gameObject.SetParent( parent, false );
			gameObject.Deserialize( json );
			foreach ( var show in gameObject.GetComponentsInChildren<DeadlockFireworks>( true ) )
				show.PlayAtStart = PlayWinterShow;
			if ( gameObject.GetComponent<DeadlockFireworks>( true ) is { } rootShow )
				rootShow.PlayAtStart = PlayWinterShow;
			foreach ( var encounters in gameObject.GetComponentsInChildren<DeadlockEncounters>( true ) )
				encounters.UseCampStartTimes = UseCampStartTimes;
			if ( gameObject.GetComponent<DeadlockEncounters>( true ) is { } rootEncounters )
				rootEncounters.UseCampStartTimes = UseCampStartTimes;
		}
	}

	public void UnloadMap()
	{
		_revision++;
		// A new caller must never join an invalidated request still unwinding on the next frame.
		_loading = null;
		_loadedMap = null;
		_missingMap = null;

		// NotSaved is a serialization flag shared with host tools. Only release
		// roots created by this loader, before another map reuses their IDs.
		var previous = loadedRoots.ToArray();
		loadedRoots.Clear();
		foreach ( var child in previous )
			if ( child.IsValid() ) child.DestroyImmediate();
	}
}

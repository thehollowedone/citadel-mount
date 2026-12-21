var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
var scene = new Scene();
try
{
	using var scope = scene.Push();
	var nav = scene.NavMesh;
	nav.IsEnabled = false;
	var map = new GameObject( true, "navmesh-timing" ).Components.Create<Deadlock.DeadlockMap>();
	map.MapName = "dl_midtown";
	map.SpawnHero = "";
	map.LoadMap();
	scene.GameTick( 1f / 30 );
	var initial = new { nav.IsEnabled, nav.IsDirty, nav.IsGenerating, HasPhysicsWorld = scene.PhysicsWorld != null };

	// The memo's settings: agent tuned to the march's own values, collision groups
	// troopers must not walk excluded, drop links sized to TryLand's planned sweep.
	nav.AgentStepSize = 24;
	nav.AgentMaxSlope = 45;
	nav.AgentRadius = 16;
	nav.AgentHeight = 64;
	nav.AgentMaxDrop = 192;
	nav.GenerateLinks = true;
	nav.IncludeStaticBodies = true;
	nav.IncludeKeyframedBodies = true;
	string tagPath = "unset";
	try
	{
		var prop = nav.GetType().GetProperty( "ExcludedBodies" );
		var tags = prop.GetValue( nav );
		var ctor = tags.GetType().GetConstructor( new[] { typeof( string ) } );
		if ( ctor != null )
		{
			prop.SetValue( nav, ctor.Invoke( new[] { "npcclip playerclip sky citadel_blockcamera" } ) );
			tagPath = "ctor";
		}
		else
		{
			var add = tags.GetType().GetMethod( "Add", new[] { typeof( string ) } );
			if ( add == null )
			{
				tagPath = "no-add";
			}
			else
			{
				foreach ( var tag in new[] { "npcclip", "playerclip", "sky", "citadel_blockcamera" } )
					add.Invoke( tags, new[] { (object)tag } );
				prop.SetValue( nav, tags );
				tagPath = "add";
			}
		}
	}
	catch ( Exception e )
	{
		tagPath = "failed: " + e.Message;
	}

	// The mover every walker prefab carries (MountedNpc): NavMeshAgent + kinematic
	// NavigationLayer. ProjectPoint on it is exactly what TrooperMarch tests.
	var npc = new GameObject( true, "navmesh-probe" );
	var agent = npc.Components.Create<Sandbox.NavMeshAgent>();
	agent.Height = 64;
	agent.Radius = 16;
	agent.UpdateRotation = false;
	var movement = npc.Components.Create<Sandbox.Npcs.Layers.NavigationLayer>();
	movement.MovementMode = Sandbox.Npcs.Layers.NavigationLayer.MovementModes.Kinematic;
	scene.GameTick( 1f / 30 );

	var dests = new[] { new Vector3( 2262, 6998, 650.7523f ), new Vector3( -6731.36f, 3113.943f, 267.7469f ) };
	float?[] Project()
	{
		var rows = new float?[dests.Length];
		for ( int i = 0; i < dests.Length; ++i )
			rows[i] = movement.ProjectPoint( dests[i] ) is { } p ? p.Distance( dests[i] ) : null;
		return rows;
	}
	bool Engages( float?[] rows )
	{
		foreach ( var row in rows )
			if ( row is not { } v || v >= 128 )
				return false;
		return true;
	}
	var pre = Project();

	nav.IsEnabled = true;
	// Generate: await suspends the thread so the engine loop can drive the tile
	// builds; the delay is only a runaway cap for the verdict.
	var sw = System.Diagnostics.Stopwatch.StartNew();
	bool generated = false;
	string generateError = null;
	try
	{
		var genTask = nav.Generate( scene.PhysicsWorld );
		var done = await System.Threading.Tasks.Task.WhenAny( genTask, System.Threading.Tasks.Task.Delay( 150000 ) );
		if ( done == genTask )
		{
			if ( genTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion )
				generated = genTask.Result;
			else
				generateError = genTask.Exception?.InnerException?.Message ?? genTask.Status.ToString();
		}
		else
			generateError = "await timed out";
	}
	catch ( Exception e ) { generateError = e.Message; }
	int drained = 0;
	while ( nav.IsGenerating && drained++ < 300 )
		await System.Threading.Tasks.Task.Delay( 100 );
	sw.Stop();
	var post = Project();

	// The bake calls are internal on this engine build; reflection reaches them.
	var type = nav.GetType();
	var bind = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
	var bakeMi = type.GetMethod( "BakeDataToBytes", bind );
	var loadMi = type.GetMethod( "LoadFromBakedData", bind );

	var swBake = System.Diagnostics.Stopwatch.StartNew();
	byte[] bake = null;
	string bakeError = null;
	try
	{
		if ( bakeMi == null )
			bakeError = "BakeDataToBytes not found";
		else
		{
			var bakeTask = (System.Threading.Tasks.Task<byte[]>)bakeMi.Invoke( nav, new object[] { null, scene.PhysicsWorld } );
			var bakeDone = await System.Threading.Tasks.Task.WhenAny( bakeTask, System.Threading.Tasks.Task.Delay( 45000 ) );
			if ( bakeDone == bakeTask && bakeTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion )
				bake = bakeTask.Result;
			else
				bakeError = bakeDone == bakeTask ? bakeTask.Exception?.InnerException?.Message ?? bakeTask.Status.ToString() : "bake await timed out";
		}
	}
	catch ( Exception e ) { bakeError = e.Message; }
	swBake.Stop();
	var postBake = Project();

	nav.UnloadTiles( nav.Bounds );
	bool dirtyAfterUnload = nav.IsDirty;
	nav.IsEnabled = false;
	scene.GameTick( 1f / 30 );
	var empty = Project();

	// Load-from-bake is the next-load cost: no tile builds, mesh from the blob.
	var swLoad = System.Diagnostics.Stopwatch.StartNew();
	string loadError = null;
	try
	{
		if ( bake == null )
			loadError = bakeError ?? "no bake bytes";
		else if ( loadMi == null )
			loadError = "LoadFromBakedData not found";
		else
		{
			var loadTask = (System.Threading.Tasks.Task)loadMi.Invoke( nav, new object[] { bake } );
			var loadDone = await System.Threading.Tasks.Task.WhenAny( loadTask, System.Threading.Tasks.Task.Delay( 45000 ) );
			if ( loadDone != loadTask || loadTask.Status != System.Threading.Tasks.TaskStatus.RanToCompletion )
				loadError = loadDone == loadTask ? loadTask.Exception?.InnerException?.Message ?? loadTask.Status.ToString() : "load await timed out";
		}
	}
	catch ( Exception e ) { loadError = e.Message; }
	swLoad.Stop();
	nav.IsEnabled = true;
	var reload = Project();

	// Runtime mesh size from the component's library mesh (GetStats 7-tuple).
	long runtimeBytes = 0;
	bool libMeshFound = false;
	var statNumbers = new Dictionary<string, string>();
	var meshField = type.GetField( "mesh", bind );
	if ( meshField?.GetValue( nav ) is { } mesh )
	{
		libMeshFound = true;
		var getStats = mesh.GetType().GetMethod( "GetStats", Type.EmptyTypes );
		var stats = getStats?.Invoke( mesh, null );
		if ( stats != null )
		{
			System.Collections.Generic.IList<string> names = null;
			foreach ( var a in getStats.ReturnTypeCustomAttributes.GetCustomAttributes( true ) )
				if ( a is System.Runtime.CompilerServices.TupleElementNamesAttribute tn )
				{
					names = tn.TransformNames;
					break;
				}
			var fields = stats.GetType().GetFields();
			for ( int i = 0; i < fields.Length; ++i )
			{
				var label = names != null && i < names.Count && names[i] != null ? names[i] : fields[i].Name;
				var v = fields[i].GetValue( stats );
				statNumbers[label] = v?.ToString() ?? "null";
				if ( label == "RuntimeBytes" ) long.TryParse( v?.ToString(), out runtimeBytes );
			}
		}
	}

	bool emptyClear = true;
	foreach ( var row in empty )
		if ( row is { } )
			emptyClear = false;
	bool cutover = nav.IsEnabled && Engages( reload );
	bool passed = bake != null && Engages( reload ) && (generated ? Engages( post ) && emptyClear : true);

	return new
	{
		Ready = true,
		Passed = passed,
		initial,
		tagPath,
		Pre = pre,
		Generated = generated,
		GenerateMs = sw.Elapsed.TotalMilliseconds,
		GenerateError = generateError,
		IdleTicks = drained,
		Post = post,
		BakeMs = swBake.Elapsed.TotalMilliseconds,
		BakeBytes = bake?.Length ?? 0,
		BakeError = bakeError,
		PostBake = postBake,
		DirtyAfterUnload = dirtyAfterUnload,
		Empty = empty,
		LoadMs = swLoad.Elapsed.TotalMilliseconds,
		LoadError = loadError,
		Reload = reload,
		IsEnabled = nav.IsEnabled,
		Bounds = nav.Bounds.ToString(),
		LibMeshFound = libMeshFound,
		RuntimeBytes = runtimeBytes,
		Stats = statNumbers,
		Cutover = cutover
	};
}
finally { scene.Destroy(); }

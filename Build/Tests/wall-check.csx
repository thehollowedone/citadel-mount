var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var results = new List<object>();
bool passed = true;
foreach ( var level in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var map = new GameObject( true, "Wall check" ).Components.Create<Deadlock.DeadlockMap>();
        map.MapName = level;
        map.SpawnHero = "";
        map.LoadMap();
        void Tick() => scene.GameTick( 1f / 60 );
        Tick();
        var routes = scene.GetAllComponents<Deadlock.DeadlockSmallRoute>().SelectMany( r => r.Entrances ).ToArray();
        if ( routes.Length != (level == "dl_hideout" ? 2 : 30) ) return new { Ready = true, Passed = false, level, Count = routes.Length };
        bool Safe() => routes.All( r => !r.Brush.Enabled && r.Faces.Count == 2 &&
            r.Faces.All( f => f.GetComponent<ModelCollider>( true )?.Enabled != true ) );
        bool Hidden() => routes.All( r => r.Faces.All( f => !f.Enabled ) );
        bool initial = Hidden() && Safe() && routes.All( r => r.AllowTiny && !r.AllowAnyone && MathF.Abs( r.Radius - 393.7f ) < 0.01f )
            && routes.SelectMany( r => r.Faces ).Distinct().Count() == routes.Length * 2;
        var first = routes[0];
        var pos = first.Trigger.WorldPosition;
        var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
            new CloneConfig { StartEnabled = false, Transform = new Transform( pos, Rotation.Identity, 1 ) } );
        foreach ( var c in player.GetComponentsInChildren<Component>( true ) )
            if ( c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider ) c.Enabled = false;
        player.Enabled = true;
        Tick();
        bool ordinary = Hidden();
        player.Tags.Add( "deadlock_tiny" );
        Tick();
        bool opened = first.Faces.All( f => f.Active ) && Safe();
        player.WorldPosition = pos + Vector3.Up * 2000;
        Tick();
        bool closed = Hidden() && Safe();
        player.WorldPosition = pos;
        Tick();
        bool repeated = first.Faces.All( f => f.Active );
        player.DestroyImmediate();
        Tick();
        bool cleared = Hidden() && Safe();
        passed &= initial && ordinary && opened && closed && repeated && cleared;
        results.Add( new { level, Count = routes.Length, initial, ordinary, opened, closed, repeated, cleared } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, results };

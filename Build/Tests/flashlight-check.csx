var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    void Step( int count = 2 ) { for ( int i = 0; i < count; ++i ) scene.GameTick( 1f / 60 ); }
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 1024, 1024, 32 );
    floor.Center = Vector3.Down * 16;
    var prefab = PrefabFile.Load( "prefabs/engine/player.prefab" );
    var pawn = GameObject.Clone( prefab, new CloneConfig { StartEnabled = false, Transform = new Transform( Vector3.Up * 2, Rotation.Identity, 1 ) } );
    var pc = pawn.GetComponent<PlayerController>( true );
    var control = pawn.GetComponentsInChildren<Component>( true ).Single( c => c.GetType().Name == "PlayerFlashlight" );
    var light = control.GetComponent<SpotLight>( true );
    foreach ( var c in pawn.GetComponentsInChildren<Component>( true ) )
        if ( c != control && c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
            c.Enabled = false;
    pawn.Enabled = true;
    Step( 4 );
    var map = new GameObject( true, "Map" ).Components.Create<Deadlock.DeadlockEncounters>();
    map.Training = true;
    Step( 24 );
    bool initial = pc.CastShadowsInFirstPerson && !light.Active && Math.Abs( pc.WorldScale.z - 1.35f ) < .001f;
    light.Enabled = true;
    Step();
    bool on = light.Active && light.Shadows && !pc.CastShadowsInFirstPerson;
    pc.ThirdPerson = true;
    Step();
    bool third = pc.CastShadowsInFirstPerson;
    pc.ThirdPerson = false;
    Step();
    bool first = !pc.CastShadowsInFirstPerson;
    light.Enabled = false;
    Step();
    bool off = pc.CastShadowsInFirstPerson;
    pc.CastShadowsInFirstPerson = false;
    light.Enabled = true;
    Step();
    light.Enabled = false;
    Step();
    bool preserved = !pc.CastShadowsInFirstPerson;
    pc.CastShadowsInFirstPerson = true;
    light.Enabled = true;
    Step();
    bool active = !pc.CastShadowsInFirstPerson;
    map.GameObject.DestroyImmediate();
    Step();
    bool restored = pc.CastShadowsInFirstPerson && light.Active && light.Shadows;
    return new { Ready = true, Passed = initial && on && third && first && off && preserved && active && restored,
        initial, on, third, first, off, preserved, active, restored };
}
finally { scene.Destroy(); }

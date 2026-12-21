var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    void Tick( int frames ) { for ( int i = 0; i < frames; ++i ) scene.GameTick( 1f / 30 ); }
    int Count() => scene.GetAllComponents<Deadlock.DeadlockSouls>().Count();
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 2048, 2048, 32 );
    floor.Center = Vector3.Down * 16;
    var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
        new CloneConfig { StartEnabled = false, Transform = new Transform( Vector3.Up ) } );
    foreach ( var c in player.GetComponentsInChildren<Component>( true ) )
        if ( c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
            c.Enabled = false;
    player.Enabled = true;
    Tick( 4 );
    var ledger = scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    int Balance() => ledger.Balance( player );
    var source = new GameObject( true, "Reward" );
    source.WorldPosition = new Vector3( 300, 0, 0 );
    bool Emit( int amount ) => Deadlock.DeadlockSouls.Emit( source, null, amount );
    var rejected = !Emit( 0 ) && !Emit( -1 ) && !Emit( 10001 ) && Count() == 0;
    var emitted = Emit( 17 );
    Tick( 27 );
    var far = Balance() == 0 && Count() == 1;
    var drop = scene.GetAllComponents<Deadlock.DeadlockSouls>().Single();
    var caption = drop.GetComponentInChildren<TextRenderer>( true );
    bool quiet = caption.IsValid() && !caption.Enabled;
    var ambient = drop.GetComponentInChildren<Deadlock.DeadlockParticleEffect>();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    object Field( object o, string name ) => o.GetType().GetField( name, flags ).GetValue( o );
    IEnumerable<object> ListOf( object o, string name ) => ((System.Collections.IEnumerable)Field( o, name )).Cast<object>();
    var model = ListOf( Field( ambient, "renderer" ), "childRenderers" ).Single( child =>
        ListOf( child, "renderers" ).Any( r => r.GetType().Name == "RenderSceneModels" ) );
    var renderers = ListOf( model, "renderers" ).ToArray();
    var glow = renderers.Single( r => r.GetType().Name == "RenderSprites" );
    var shell = renderers.Single( r => r.GetType().Name == "RenderSceneModels" && Field( r, "_shell" ) != null );
    var instances = (System.Collections.IDictionary)Field( shell, "_shells" );
    var layer = ListOf( glow, "layers" ).First();
    var sprite = (Texture)layer.GetType().GetProperty( "Texture" ).GetValue( layer );
    var cutoff = (float)Field( instances.Values.Cast<object>().Single(), "cutoff" );
    bool masked = Math.Abs( cutoff - .52f ) < .001f && sprite.IsValid() && !sprite.IsError && sprite != Texture.White &&
        (Deadlock.Particles.ParticleField)Field( glow, "alpha2" ) == Deadlock.Particles.ParticleField.ScratchFloat2;
    var wall = new GameObject( true, "Wall" ).Components.Create<BoxCollider>();
    wall.Static = true;
    wall.Scale = new Vector3( 4, 200, 200 );
    wall.Center = new Vector3( 264, 0, 100 );
    player.WorldPosition = new Vector3( 228, 0, 1 );
    player.Transform.ClearInterpolation();
    Tick( 15 );
    var blocked = Balance() == 0 && Count() == 1;
    wall.GameObject.DestroyImmediate();
    Tick( 10 );
    var paid = Balance() == 17 && scene.GetAllComponents<Deadlock.DeadlockSouls>().Single().Total == 17;
    bool receipt = caption.Active && caption.Text.Contains( "+17" ) && !ambient.Active && instances.Count == 0;
    Tick( 45 );
    var once = Balance() == 17 && Count() == 0;

    source.WorldPosition = new Vector3( -400, 0, 0 );
    var accepted = Enumerable.Range( 0, 65 ).Count( i => Emit( 1 ) );
    Tick( 4 );
    var capped = accepted == 64 && Count() == 64;
    Tick( 370 );
    var expired = Count() == 0 && Balance() == 17;
    var recovered = Emit( 3 );
    var other = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
        new CloneConfig { StartEnabled = false, Transform = new Transform( new Vector3( 325, 0, 1 ) ) } );
    foreach ( var c in other.GetComponentsInChildren<Component>( true ) )
        if ( c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
            c.Enabled = false;
    other.Enabled = true;
    var tool = new GameObject( player, true, "Held" );
    source.WorldPosition = new Vector3( 290, 0, 0 );
    var reserved = Deadlock.DeadlockSouls.Emit( source, tool, 9 );
    Tick( 25 );
    reserved &= Balance() == 26 && ledger.Balance( other ) == 0;
    player.WorldPosition = new Vector3( 0, 0, 1 );
    player.Transform.ClearInterpolation();
    var released = Deadlock.DeadlockSouls.Emit( source, tool, 7 );
    Tick( 50 );
    released &= ledger.Balance( other ) == 0;
    Tick( 55 );
    released &= ledger.Balance( other ) == 7 && Balance() == 26;
    var another=new Scene();
    bool isolated;
    try
    {
        using var nested=another.Push();
        var count=Count();
        isolated=Emit(4) && Count()==count+1 && !another.GetAllComponents<Deadlock.DeadlockSouls>().Any();
    }
    finally {another.Destroy();}
    var passed = isolated && rejected && emitted && far && blocked && paid && once && capped && expired && recovered && reserved && released && quiet && masked && receipt;
    return new { Ready = true, Passed = passed, quiet, masked, receipt, cutoff, isolated, rejected, emitted, far, blocked, paid, once, accepted, capped, expired, recovered, reserved, released, first = Balance(), second = ledger.Balance( other ) };
}
finally { scene.Destroy(); }

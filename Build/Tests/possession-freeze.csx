var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 2000, 2000, 32 );
    floor.Center = Vector3.Down * 16;
    var pawn = new GameObject( true, "Pawn" ) { WorldPosition = Vector3.Up * 64 };
    pawn.Components.Create<BoxCollider>();
    var controller = pawn.Components.Create<PlayerController>();
    pawn.Components.Create<Sandbox.Movement.MoveModeWalk>();
    void Tick( int n ) { for ( var i = 0; i < n; ++i ) scene.GameTick( 1f / 60 ); }

    Tick( 10 );
    // A possessed pawn used to be parked by disabling its body. Under a live walk mode that takes the handle
    // MoveModeWalk.PrePhysicsStep reads, and the standalone game threw a null every frame until it was handed back.
    controller.Body.Enabled = false;
    Tick( 10 );
    bool bodyOffKeptRunning = controller.IsValid() && controller.Enabled;

    // What the mount does now: the body stays, its motion is parked, and the walk mode keeps its handle.
    controller.Body.Enabled = true;
    controller.Body.MotionEnabled = false;
    Tick( 10 );
    bool parked = controller.Body.IsValid() && !controller.Body.MotionEnabled;
    controller.Body.MotionEnabled = true;
    Tick( 5 );
    bool restored = controller.Body.MotionEnabled;
    return new { Ready = true, Passed = bodyOffKeptRunning && parked && restored, bodyOffKeptRunning, parked, restored };
}
finally { scene.Destroy(); }

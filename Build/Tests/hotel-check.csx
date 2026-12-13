var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var rows = new List<object>();
bool passed = true;
foreach ( var name in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var map = new GameObject( true, "Hotel check" ).Components.Create<Deadlock.DeadlockMap>();
        map.MapName = name;
        map.SpawnHero = "";
        map.LoadMap();
        var door = scene.GetAllComponents<Deadlock.DeadlockHotelDoor>().Single();
        var source = new GameObject( true, "Observer" ).Components.Create<CameraComponent>();
        var center = door.WorldTransform.PointToWorld( door.Skin.Model.Bounds.Center );
        void Tick( int n ) { for ( int i = 0; i < n; i++ ) scene.GameTick( 1f / 30 ); }
        source.WorldPosition = center + Vector3.Up * 500;
        Tick( 2 );
        bool wired = door.Delay == 1.5f && door.Closed == "arch_hotel_elevator_door_01_closed_idle" &&
            door.Open == "arch_hotel_elevator_door_01_open" && !door.TryUse( source );
        source.WorldPosition = center;
        bool start = door.TryUse( source ) && !door.TryUse( source );
        Tick( 42 );
        bool closed = door.Skin.Sequence.Name == door.Closed && !door.Skin.Sequence.Looping;
        Tick( 6 );
        bool opened = door.Skin.Sequence.Name == door.Open && !door.Skin.Sequence.Looping && !door.TryUse( source );
        Tick( 27 );
        bool repeat = door.TryUse( source );
        door.Enabled = false;
        bool disabled = !door.TryUse( source );
        passed &= wired && start && closed && opened && repeat && disabled;
        door.Enabled = true;
        var linked = door.StartMarker.IsValid() && door.Success.IsValid() && door.Failures.Count == 6;
        var pawn = new GameObject( false, "Visitor" );
        pawn.WorldPosition = Vector3.Up * 24000;
        var hero = pawn.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint = false;
        pawn.Enabled = true;
        Tick( 2 );
        var outcomes = new List<bool>();
        bool returned = true;
        var origin = pawn.WorldPosition;
        door.Exited += (who, success) => {
            returned &= who == pawn && door.Visitor == null && who.WorldPosition.Distance( origin ) < .1f;
            outcomes.Add( success );
        };
        bool entered = linked && !door.TryEnter( source ) && door.TryEnter( hero ) &&
            !door.TryEnter( hero ) && pawn.WorldPosition.Distance( door.StartMarker.WorldPosition ) < .1f;
        Tick( 3 );
        bool held = entered && door.Visitor == hero && outcomes.Count == 0;
        if ( held )
        {
            foreach ( var exit in new[] { door.Success }.Concat( door.Failures ) )
            {
                if ( outcomes.Count > 0 )
                {
                    origin = pawn.WorldPosition;
                    if ( !door.TryEnter( hero ) ) break;
                }
                pawn.WorldPosition = exit.WorldTransform.PointToWorld( exit.Model.PhysicsBounds.Center ) - Vector3.Up * 32;
                Tick( 2 );
                if ( door.Visitor != null ) break;
            }
        }
        bool visits = held && returned && outcomes.Count == 7 && outcomes[0] && !outcomes.Skip( 1 ).Any( ok => ok );
        origin = pawn.WorldPosition;
        bool cancel = door.TryEnter( hero );
        door.Enabled = false;
        cancel &= door.Visitor == null && pawn.WorldPosition.Distance( origin ) < .1f && outcomes.Count == 7;
        pawn.Enabled = false;
        door.Enabled = true;
        var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
            new CloneConfig { StartEnabled = false, Transform = new Transform( Vector3.Up * 24000 ) } );
        foreach ( var part in player.GetComponentsInChildren<Component>( true ) )
            if ( part is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
                part.Enabled = false;
        player.Enabled = true;
        Tick( 4 );
        var controller = player.GetComponent<PlayerController>();
        pawn = player;
        origin = player.WorldPosition;
        bool stock = door.TryEnter( controller );
        Tick( 3 );
        stock &= door.Visitor == controller && outcomes.Count == 7;
        if ( stock )
        {
            var target = door.Success.WorldTransform.PointToWorld( door.Success.Model.PhysicsBounds.Center ) - Vector3.Up * 32;
            for ( int i = 0; i < 6 && door.Visitor != null; i++ ) { player.WorldPosition = target; Tick( 1 ); }
        }
        stock &= returned && door.Visitor == null && outcomes.Count == 8 && outcomes[7];
        passed &= visits && cancel && stock;
        rows.Add( new { name, wired, start, closed, opened, repeat, disabled, linked, entered, held, returned, outcomes, cancel, stock, count = door.Failures.Count } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

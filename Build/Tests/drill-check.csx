var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Drill" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    void Tick( int count ) { for ( int i = 0; i < count; i++ ) scene.GameTick( 1f / 60 ); }
    Tick( 5 );
    var encounters = scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single();
    var button = scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().Single( b => b.Practice == encounters );
    bool Clean() => !encounters.LaneTestRunning && encounters.ActiveCount == 2 &&
        !scene.GetAllComponents<Deadlock.MountedLaneTrooper>().Any() && !scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Any();
    var ready = button.Active && encounters.SupportsLaneTest && Clean();
    const string start = "[PR#]laning_start_trigger", stop = "[PR#]laning_stop_trigger";
    var enabled = encounters.EnabledLaneTrigger == start && !encounters.TryLaneTrigger( stop ) &&
        !encounters.TryLaneTrigger( "" ) && !encounters.TryLaneTrigger( "wrong" );
    var started = encounters.TryLaneTrigger( start );
    Tick( 3 );
    var units = scene.GetAllComponents<Deadlock.MountedLaneTrooper>().ToArray();
    var paired = encounters.LaneTestRunning && encounters.ActiveCount == 4 && units.Length == 2 &&
        units.Select( u => u.Faction ).Distinct().Count() == 2 &&
        scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single().Tracks.Single().Points.Count == 2;
    var locations = units.Select( u => u.WorldPosition.ToString() ).ToArray();
    var switched = encounters.EnabledLaneTrigger == stop && !encounters.TryLaneTrigger( start );
    var stopped = started && encounters.TryLaneTrigger( stop );
    Tick( 5 );
    var removed = Clean();
    var restarted = removed && encounters.ToggleLaneTest();
    encounters.ResetPractice();
    Tick( 32 );
    var reset = Clean() && encounters.EnabledLaneTrigger == start;
    return new { Ready = true, Passed = enabled && switched && ready && started && paired && stopped && removed && restarted && reset,
        enabled, switched,
        initial = ready, started, paired, locations, stopped, removed, restarted, reset };
}
finally { scene.Destroy(); }

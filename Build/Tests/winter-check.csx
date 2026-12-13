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
        var map = new GameObject( true, "Winter test" ).Components.Create<Deadlock.DeadlockMap>();
        map.MapName = name;
        map.SpawnHero = "";
        map.LoadMap();
        var show = scene.GetAllComponents<Deadlock.DeadlockFireworks>().Single();
        scene.GameTick( 1f / 30 );
        var emitters = show.Cues.Count( c => string.IsNullOrEmpty( c.Clip ) );
        var clips = show.Cues.Count - emitters;
        var start = show.Run == 0 && show.Bursts == 0 && show.Begin() && !show.Begin();
        for ( int i = 0; i < 5; i++ ) scene.GameTick( 1f / 30 );
        int Count() => scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().Count( p => p.Active && p.GameObject.Name == "Winter burst" && p.Particle != null );
        int effects = Count();
        show.Enabled = false;
        scene.GameTick( 1f / 30 );
        bool clean = Count() == 0;
        var buttons = scene.GetAllComponents<Deadlock.DeadlockShowButton>().Count( b => b.Show == show );
        passed &= start && clean && effects > 0 && show.Bursts > 0 &&
            // Midtown also has one zero-interval dummy and a choreography controller.
            (name == "dl_hideout" ? emitters == 11 && buttons > 0 : emitters == 23 && clips == 9);
        var weather=scene.GetAllComponents<Deadlock.DeadlockEntity>()
            .SelectMany(e=>e.KeyValues.Values.Append(e.Classname))
            .Where(v=>v!=null && (v.Contains("precipitation",StringComparison.OrdinalIgnoreCase) ||
                v.Contains("snow",StringComparison.OrdinalIgnoreCase) && v.Contains(".vpcf",StringComparison.OrdinalIgnoreCase)))
            .Distinct().Take(32).ToArray();
        int falling=0;
        var field=scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().FirstOrDefault(s=>s.Outdoor);
        if(name=="dl_midtown" && field!=null){
            var guardian=scene.GetAllComponents<Deadlock.DeadlockEntity>().First(e=>e.Classname=="info_super_trooper_spawn");
            var lens=new GameObject(true,"Winter camera").Components.Create<CameraComponent>();
            lens.WorldPosition=guardian.WorldPosition+Vector3.Up*80;
            lens.WorldRotation=Rotation.FromPitch(-45);
            for(int i=0;i<15;i++)scene.GameTick(1f/30);
            falling=(int)field.GetType().GetField("fallCount",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(field);
        }
        passed &= name=="dl_midtown" ? falling>0 : field==null;
        rows.Add( new { name, weather, falling, emitters, clips, buttons, start, clean, effects, show.Bursts } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new { Ready=false };
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Vent camera").Components.Create<CameraComponent>();
    camera.IsMainCamera=false;
    camera.Priority=-200;
    new GameObject(true,"Player view").Components.Create<CameraComponent>().IsMainCamera=true;
    camera.FieldOfView=68;
    camera.EnablePostProcessing=true;
    camera.PostProcessAnchor=camera.GameObject;
    var map=new GameObject(true,"Vent location").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    var vent=scene.GetAllComponents<Deadlock.DeadlockOrbStation>().Single();
    var at=vent.WorldPosition;
    // The detached camera has no team. Use a stock viewer outside automatic launch range.
    var viewer=GameObject.Clone(PrefabFile.Load("prefabs/engine/player.prefab"),
        new CloneConfig{StartEnabled=false,Transform=new Transform(at+Vector3.Up*2000)});
    foreach(var c in viewer.GetComponentsInChildren<Component>(true))
        if(c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk)
            c.Enabled=false;
    viewer.GetComponent<PlayerController>(true).UseInputControls=false;
    viewer.Enabled=true;
    var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    ledger.TeamOf=_=>2;
    var focus=at+Vector3.Up*96;
    var facing=Enumerable.Range(0,16).Select(i=>Rotation.FromYaw(i*22.5f).Forward)
        .OrderByDescending(d=>scene.Trace.Ray(focus,focus+d*400).WithoutTags("trigger").Run().Distance).First();
    camera.WorldPosition=focus+facing*235;
    camera.WorldRotation=Rotation.LookAt(-facing);
    using var image=new Sandbox.Bitmap(1024,768);
    for(int i=0;i<12;i++){scene.GameTick(1f/60);camera.RenderToBitmap(image,false);}
    var launch=typeof(Deadlock.DeadlockSouls).GetMethod("LaunchPractice",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
    bool valid=true;
    var rows=new List<object>();
    foreach(int side in new[]{2,3})
    {
        var orb=(Deadlock.DeadlockSouls)launch.Invoke(null,new object[]{vent,vent.WorldRotation.Right,side});
        for(int i=0;i<80;i++)
        {
            scene.GameTick(1f/60);
            camera.WorldPosition=focus+facing*235;
            camera.WorldRotation=Rotation.LookAt(-facing);
            if(i%10==0 || i>74) camera.RenderToBitmap(image,false);
        }
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"orb-vent-{side}-{mount.GetType().Assembly.GetName().Version}.png"),image.ToPng());
        var glow=orb.GetComponentInChildren<Deadlock.DeadlockParticleEffect>().Particle.ResourcePath;
        valid &= camera.WorldPosition.Distance(focus+facing*235)<.1f && orb.Claimable && glow.Contains(side==2?"spirit_orb_ambient.vpcf":"spirit_orb_ambient_enemy.vpcf");
        rows.Add(new{side,glow,origin=at.ToString(),camera=camera.WorldPosition.ToString(),height=orb.WorldPosition.z-at.z,orb.Claimable});
        for(int i=0;i<50;i++)scene.GameTick(1f/60);
    }
    return new{Ready=true,Passed=valid,rows};
}
finally{scene.Destroy();}

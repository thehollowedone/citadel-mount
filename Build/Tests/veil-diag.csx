var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Doorway locator").Components.Create<CameraComponent>();
    camera.EnablePostProcessing=true;
    camera.PostProcessAnchor=camera.GameObject;
    camera.FieldOfView=89;
    var map=new GameObject(true,"Midtown").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    await map.LoadMapAsync();
    await System.Threading.Tasks.Task.Delay(1300);
    const int w=320,h=180;
    using var image=new Sandbox.Bitmap(w,h);

    var rows=new List<object>();
    for(int t=0;t<4;t++) scene.GameTick(1f/60);
    // Look back at each Guardian through openings with wall on both sides.
    var found=new List<(Vector3 at,Vector3 axis,Vector3 guard)>();
    var guardians=scene.GetAllComponents<Deadlock.DeadlockEntity>()
        .Where(e=>e.Classname=="info_super_trooper_spawn")
        .Select(e=>e.WorldPosition+Vector3.Up*75).ToArray();
    foreach(var guard in guardians)
    for(int yaw=0;yaw<360;yaw+=2)
    {
        var axis=Rotation.FromYaw(yaw).Forward;
        var start=guard+axis*145;
        var hit=scene.Trace.Ray(start,guard+axis*3400).WithTag("citadel_obscured").HitTriggersOnly().Run();
        if(!hit.Hit || hit.StartedSolid || Math.Abs(hit.Normal.z)>.2f)continue;
        if(scene.Trace.Ray(start,hit.EndPosition-axis*4).WithTag("dlterrain").Run().Hit)continue;
        if(found.Any(f=>f.guard==guard && f.at.Distance(hit.EndPosition)<125))continue;
        found.Add((hit.EndPosition,axis,guard));
    }
    int authored=found.Count;
    foreach(var guard in guardians)
    foreach(int yaw in new[]{0,90,180,270,30,60,120,150,210,240,300,330})
    {
        var axis=Rotation.FromYaw(yaw).Forward;
        var lateral=Rotation.FromYaw(yaw).Right;
        for(int shift=-340;shift<=340;shift+=28)
        {
            var start=guard+lateral*shift;
            var ray=scene.Trace.Ray(start+axis*250,start+axis*3400).WithTag("dlterrain").Run();
            if(!ray.Hit || ray.StartedSolid || Math.Abs(Vector3.Dot(ray.Normal,axis))<.95f) continue;
            foreach(int step in new[]{-72,72,-112,112})
            {
                var mid=ray.EndPosition+lateral*step;
                bool Wall(float side,float up=0)
                {
                    var p=mid+lateral*side+Vector3.Up*up;
                    return scene.Trace.Ray(p-axis*24,p+axis*68).WithTag("dlterrain").Run().Hit;
                }
                if(Wall(0) || !(Wall(-130) && Wall(130)) || !Wall(0,155)) continue;
                if(found.Any(v=>v.at.Distance(mid)<96))continue;
                if(scene.Trace.Ray(guard+axis*145,mid).WithTag("dlterrain").Run().Hit) continue;
                found.Add((mid,axis,guard));
            }
        }
    }
    // Broader openings in the compiled world meshes. Multi-plane meshes need
    // individual face centers because their combined bounds can span buildings.
    var candidates=new (int x,int y,int z,int yaw)[]{
        (-4088,1976,336,90),(-4088,3144,336,90),(-1536,-1548,336,90),(1536,1548,336,90),
        (-7324,-2063,336,90),(7160,2203,336,90),(4736,-2684,336,0),(4992,-2688,336,0),
        (5148,-3722,456,0),(-4911,3520,456,0),(-5303,-3823,536,90),
        (-1664,784,456,90),(1792,-720,456,90),(3714,-2020,336,90),
        (2692,3368,536,90),(4160,3368,1024,90)
    };
    foreach(var (x,y,z,yaw) in candidates)
        foreach(var side in new[]{-1,1})
            found.Add((new Vector3(x,y,z),Rotation.FromYaw(yaw).Forward*side,Vector3.Zero));
    using var sheet=new Sandbox.Bitmap(w*4,h*10);
    for(int i=0;i<found.Count;i++)
    {
        var (at,axis,guard)=found[i];
        camera.WorldPosition=at+axis*245;
        camera.WorldRotation=Rotation.LookAt(-axis);
        for(int warm=0;warm<3;warm++){scene.GameTick(1f/60); camera.RenderToBitmap(image,false); }
        sheet.DrawBitmap(image,new Rect((i%4)*w,((i%40)/4)*h,w,h));
        rows.Add(new{at=at.ToString(),axis=axis.ToString(),guard=guard.ToString()});
        if(i%40==39 || i==found.Count-1)
        {
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"veil-street-{i/40}.png"),sheet.ToPng());
            sheet.Clear(Color.Black);
        }
        if(i%3==2) await System.Threading.Tasks.Task.Delay(120);
    }

    return new {Ready=true,rows,authored,total=found.Count};
}
finally{scene.Destroy();}

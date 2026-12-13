var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new { Ready=false };
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Health camera").Components.Create<CameraComponent>();
    camera.IsMainCamera=false;
    camera.Priority=-200;
    var main=new GameObject(true,"Player view").Components.Create<CameraComponent>();
    main.IsMainCamera=true;
    camera.EnablePostProcessing=true;
    camera.FieldOfView=75;
    camera.PostProcessAnchor=camera.GameObject;
    var map=new GameObject(true,"Practice room").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    for(int i=0;i<10;i++)scene.GameTick(1f/60);
    var actors=scene.GetAllComponents<Deadlock.DeadlockTrainee>().ToArray();
    var a=actors.First();
    var b=actors.Last();
    var focus=(a.WorldPosition+b.WorldPosition)*.5f+Vector3.Up*50;
    var side=(a.WorldPosition-b.WorldPosition).WithZ(0).Normal.Cross(Vector3.Up);
    var distance=Math.Clamp(a.WorldPosition.Distance(b.WorldPosition)*1.25f,250,680);
    var facing=new[]{side,-side}.OrderByDescending(d=>scene.Trace.Ray(focus,focus+d*distance).WithoutTags("trigger").Run().Distance).First();
    camera.WorldPosition=focus+facing*distance;
    camera.WorldRotation=Rotation.LookAt(-facing);

    var hud=scene.GetAllComponents<Deadlock.DeadlockEncounters>().First(x=>x.Training);
    var draw=hud.GetType().GetMethod("DrawNpcHealth",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    int Draw()=>(int)draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});
    using var image=new Sandbox.Bitmap(1280,720);
    a.Health=a.MaxHealth*.6f;
    var preRender=typeof(Scene).GetMethod("PreRender",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    int visible=0;
    for(int i=0;i<50;i++){
        scene.GameTick(1f/60);
        if(i<40){ if(i%5==0)await Task.Delay(50); continue; }
        preRender.Invoke(scene,null);
        visible=Draw();
        camera.RenderToBitmap(image,true);
        await Task.Delay(70);
    }
    System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"health-hud.png"),image.ToPng());
    int ivory=0,red=0;
    for(int y=0;y<400;y++)for(int x=0;x<1280;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.95f && p.g>.9f && p.b>.80f && p.b<.89f)ivory++;
        if(p.r>.86f && p.g<.14f && p.b<.14f)red++;
    }
    var geometry=new List<object>();
    bool grounded=true;
    foreach(var actor in actors)
    {
        var center=actor.Renderer.SceneObject.Bounds.Center;
        camera.WorldPosition=center+facing*160;
        camera.WorldRotation=Rotation.LookAt(-facing);
        for(int i=0;i<8;i++){scene.GameTick(1f/60);camera.RenderToBitmap(image,false);await Task.Delay(70);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,actor.DisplayName.Split(' ')[0]+"-practice.png"),image.ToPng());
        var origin=actor.WorldPosition;
        var floor=scene.Trace.Ray(origin+Vector3.Up*12,origin-Vector3.Up*96)
            .IgnoreGameObjectHierarchy(actor.GameObject).WithoutTags("trigger").Run();
        grounded &= floor.Hit && MathF.Abs(origin.z-floor.EndPosition.z)<1;
        geometry.Add(new {center=center.ToString(),skin=actor.Renderer.SceneObject.GetType().Name,actor.Renderer.Enabled,
            floor.Hit,ground=floor.GameObject?.Name,gap=origin.z-floor.EndPosition.z,
            facing=actor.Renderer.WorldRotation.Forward.ToString()});
    }
    camera.WorldPosition=focus+facing*distance;
    camera.WorldRotation=Rotation.LookAt(-facing);
    var wall=new GameObject(false,"Occluder").Components.Create<BoxCollider>();
    wall.WorldPosition=(camera.WorldPosition+focus)*.5f;
    wall.WorldRotation=camera.WorldRotation;
    wall.Static=true;
    wall.Scale=new Vector3(8,1200,500);
    wall.GameObject.Enabled=true;
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    var check=scene.Trace.Ray(camera.WorldPosition,focus).Run();
    int hidden=Draw();
    return new{Ready=true,Passed=grounded && visible==2 && hidden==0 && ivory>100 && red>100,grounded,visible,hidden,ivory,red,geometry,hit=check.GameObject?.Name,eye=camera.WorldPosition.ToString(),barrier=wall.WorldPosition.ToString(),
        actors=actors.Select(x=>new{x.DisplayName,x.Health,x.MaxHealth,tint=x.Renderer.Tint.ToString(),groups=x.Renderer.BodyGroups.ToString(),render=x.Renderer.SceneObject?.Bounds.ToString(),model=x.Renderer.Model.Name,body=x.Renderer.WorldPosition.ToString(),size=x.Renderer.Model.Bounds.Size.ToString(),pos=x.WorldPosition.ToString()}).ToArray()};
}
finally{scene.Destroy();}

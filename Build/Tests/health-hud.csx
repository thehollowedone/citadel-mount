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
    main.WorldTransform=camera.WorldTransform;
    var hud=scene.GetAllComponents<Deadlock.DeadlockEncounters>().First(x=>x.Training);
    var draw=hud.GetType().GetMethod("DrawNpcHealth",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    int Draw()=>(int)draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});
    using var image=new Sandbox.Bitmap(1280,720);
    a.Health=a.MaxHealth*.6f;
    int visible=0;
    for(int i=0;i<50;i++){
        scene.GameTick(1f/60);
        if(i<40)continue;
        visible=Draw();
        camera.RenderToBitmap(image,true);
    }
    System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"health-hud.png"),image.ToPng());
    int ivory=0,red=0;
    for(int y=0;y<400;y++)for(int x=0;x<1280;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.95f && p.g>.9f && p.b>.80f && p.b<.89f)ivory++;
        if(p.r>.86f && p.g<.14f && p.b<.14f)red++;
    }
    var wall=new GameObject(false,"Occluder").Components.Create<BoxCollider>();
    wall.WorldPosition=(camera.WorldPosition+focus)*.5f;
    wall.WorldRotation=camera.WorldRotation;
    wall.Static=true;
    wall.Scale=new Vector3(8,1200,500);
    wall.GameObject.Enabled=true;
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    var check=scene.Trace.Ray(camera.WorldPosition,focus).Run();
    int hidden=Draw();
    return new{Ready=true,Passed=visible==2 && hidden==0 && ivory>100 && red>100,visible,hidden,ivory,red,hit=check.GameObject?.Name,eye=camera.WorldPosition.ToString(),barrier=wall.WorldPosition.ToString(),
        actors=actors.Select(x=>new{x.DisplayName,x.Health,x.MaxHealth,body=x.Renderer.WorldPosition.ToString(),size=x.Renderer.Model.Bounds.Size.ToString(),pos=x.WorldPosition.ToString()}).ToArray()};
}
finally{scene.Destroy();}

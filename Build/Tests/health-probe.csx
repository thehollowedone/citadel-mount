var mount=await Sandbox.Mounting.Directory.Mount("citadel");
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Probe camera").Components.Create<CameraComponent>();
    camera.IsMainCamera=false;
    camera.Priority=-200;
    camera.EnablePostProcessing=true;
    camera.FieldOfView=75;
    var map=new GameObject(true,"Practice room").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    for(int i=0;i<10;i++)scene.GameTick(1f/60);
    var actors=scene.GetAllComponents<Deadlock.DeadlockTrainee>().ToArray();
    if(actors.Length<2)return new{Ready=false,actors=actors.Length};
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
    var preRender=typeof(Scene).GetMethod("PreRender",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    a.Health=a.MaxHealth*.6f;
    int drawn=0;
    for(int i=0;i<12;i++){scene.GameTick(1f/60);drawn=(int)draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});}
    preRender.Invoke(scene,null);
    using var image=new Sandbox.Bitmap(1280,720);
    camera.RenderToBitmap(image,true);
    await Task.Delay(70);
    camera.RenderToBitmap(image,true);
    System.IO.File.WriteAllBytes("C:/Users/hollow/citadel-mount/Build/Tests/health-probe.png",image.ToPng());
    int ivory=0,red=0;
    for(int y=0;y<720;y++)for(int x=0;x<1280;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.95f&&p.g>.9f&&p.b>.80f&&p.b<.89f)ivory++;
        if(p.r>.86f&&p.g<.14f&&p.b<.14f)red++;
    }
    // Refresh the damage and capture one tick later: the delta chip is widest right after a hit.
    a.Health=a.MaxHealth*.6f;
    scene.GameTick(1f/60);
    draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});
    preRender.Invoke(scene,null);
    camera.RenderToBitmap(image,true);
    int chipRed=0;
    for(int y=0;y<720;y++)for(int x=0;x<1280;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.7f&&p.r-p.g>.25f&&p.r-p.b>.25f)chipRed++;
    }
    System.IO.File.WriteAllBytes("C:/Users/hollow/citadel-mount/Build/Tests/health-probe-chip.png",image.ToPng());
    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance;
    var pool=hud.GetType().GetField("unitBars",flags)?.GetValue(hud);
    var plates=new List<object>();
    string poolType=pool?.GetType().Name??"null";
    object wpp=null;
    if(pool!=null)
    {
        wpp=pool.GetType().GetField("WorldPerPixel",flags)?.GetValue(pool);
        var list=pool.GetType().GetField("plates",flags)?.GetValue(pool) as System.Collections.IEnumerable;
        foreach(var item in list??System.Linq.Enumerable.Empty<object>())
        {
            var t=item.GetType();
            var obj=t.GetField("Object",flags)?.GetValue(item) as GameObject;
            var sprite=t.GetField("Sprite",flags)?.GetValue(item) as SpriteRenderer;
            var tex=t.GetField("Texture",flags)?.GetValue(item) as Texture;
            var art=t.GetField("Art",flags)?.GetValue(item);
            var artDump=new Dictionary<string,object>();
            if(art!=null)
                foreach(var f in art.GetType().GetFields(flags))
                    artDump[f.Name]=f.GetValue(art)?.ToString()??"";
            plates.Add(new{
                enabled=obj?.Enabled, world=obj?.WorldPosition.ToString(),
                size=sprite?.Size.ToString(), color=sprite?.Color.ToString(),
                spriteBound=sprite?.Sprite!=null, texSize=tex!=null?$"{tex.Width}x{tex.Height}":null,
                art=artDump });
        }
    }
    var styles=new List<object>();
    var styleDict=hud.GetType().GetField("barStyles",flags)?.GetValue(pool!=null?hud:hud) as System.Collections.IDictionary;
    if(styleDict!=null)
        foreach(var entry in styleDict)styles.Add(entry.ToString());
    return new{Ready=true,drawn,ivory,red,poolType,wpp,plates,styles,camPos=camera.WorldPosition.ToString(),aTop=a.Renderer.SceneObject.Bounds.Maxs.ToString()};
}
finally{scene.Destroy();}

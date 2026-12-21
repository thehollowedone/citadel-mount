var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready=false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true,"Doorway camera");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 78;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var map = new GameObject(true,"Doorway").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var version = mount.GetType().Assembly.GetName().Version.ToString();
    // C41 is a 112 x 160 one-way opening on the Amber yellow side.
    var door = new Vector3(-6576,-2168,336);
    var slots = new List<(ModelRenderer r,int slot,Material m)>();
    foreach(var r in scene.GetAllComponents<ModelRenderer>().Where(r=>r.Active && r.Model!=null))
        for(int i=0;i<r.Materials.Count;i++)
        {
            var m=r.MaterialOverride ?? r.Materials.GetOverride(i) ?? r.Materials.GetOriginal(i);
            if(m?.Shader?.ResourcePath=="shaders/deadlock_cosmic_veil.shader") slots.Add((r,i,m));
        }
    var materials=slots.Select(p=>p.m).Distinct().Select(m=>new{
        path=m.ResourcePath, both=m.GetVector4("g_flDoubleSidedVeil").x,
        reveal=m.GetVector4("g_flRevealMax").x, blur=m.GetVector4("g_vRefractBlurAmountsVeiled").ToString(),
        warp=m.GetVector4("g_vWarpMaskBrightnessAmounts").ToString(),
        dim=m.GetVector4("g_vRefractBrightnessAmounts").ToString(),
        veiled=m.GetVector4("g_vRefractBrightnessAmountsVeiled").ToString()
    }).ToArray();
    using var image=new Sandbox.Bitmap(768,432);
    void Position(int side)
    {
        eye.WorldPosition=door+Vector3.Forward*(118*side);
        eye.WorldRotation=Rotation.LookAt(door-eye.WorldPosition);
    }
    await System.Threading.Tasks.Task.Delay(1500);
    Position(-1);
    for(int i=0;i<20;i++){scene.GameTick(1f/60);if(i%4==0)camera.RenderToBitmap(image,false);}
    Color[] Capture(int side,string tag)
    {
        Position(side);
        for(int i=0;i<5;i++){scene.GameTick(.000001f);camera.RenderToBitmap(image,false);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"door-{tag}-{side}-{version}.png"),image.ToPng());
        var pixels=new List<Color>();
        for(int y=88;y<344;y+=2)
            for(int x=248;x<520;x+=2) pixels.Add(image.GetPixel(x,y));
        return pixels.ToArray();
    }
    var shown=new[]{Capture(-1,"shown"),Capture(1,"shown")};
    // The mount's own "draws nothing" substitute: a translucent stock material with no opacity. The old recipe set
    // pbr-port features that mean nothing on the stock shader, so the pane drew as-is instead of vanishing.
    var hidden=Material.Create("doorway-test-hidden","shaders/standard.shader");
    hidden.SetFeature("F_TRANSLUCENT",1);
    hidden.Set("OpacityScale",0f);
    var local=slots.Where(p=>p.r.GameObject.Name.Contains("_c41_")).ToArray();
    var pass=scene.GetAllComponents<Deadlock.DeadlockVeil>().Single();
    var ordered=pass.Veils.Count==52 && pass.Veils.All(r=>r.Active && !r.RenderOptions.Game)
        && local.Length==1 && pass.Veils.Contains(local[0].r);
    var num=pass.Veils.Count;
    var hiddenCount=pass.Veils.Count(r=>!r.RenderOptions.Game);
    var inView=local.Select(p=>camera.GetFrustum().IsInside(p.r.SceneObject.Bounds,true)).ToArray();
    pass.Enabled=false;
    var restored=pass.Veils.All(r=>r.RenderOptions.Game);
    foreach(var (r,slot,m) in local) r.Materials.SetOverride(slot,hidden);
    var bare=new[]{Capture(-1,"bare"),Capture(1,"bare")};
    // Opaque needs a bound colour: an unassigned texture parameter reads as the engine's error checkerboard.
    var solid=Material.Create("doorway-test-solid","shaders/standard.shader");
    solid.SetFeature("F_RENDER_BACKFACES",1);
    var flat=Texture.Create(1,1).WithName("doorway_test_solid").WithData(new byte[]{32,32,160,255}).Finish();
    solid.Set("Color",flat);
    foreach(var (r,slot,m) in local) r.Materials.SetOverride(slot,solid);
    var blocked=new[]{Capture(-1,"solid"),Capture(1,"solid")};
    float Delta(Color a,Color b)=>Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
    float Chroma(Color a)=>Math.Max(a.r,Math.Max(a.g,a.b))-Math.Min(a.r,Math.Min(a.g,a.b));
    var faces=Enumerable.Range(0,2).Select(i=>new {
        side=2*i-1,
        covered=blocked[i].Zip(bare[i],Delta).Average(),
        changed=shown[i].Zip(bare[i],Delta).Average(),

        before=bare[i].Average(Chroma), after=shown[i].Average(Chroma)
    }).ToArray();
    var extras=slots.Where(p=>!p.r.GameObject.Name.Contains("_mt_cosmic_veil"))
        .Select(p=>new { p.r.GameObject.Name,path=p.r.Model.ResourcePath,at=p.r.WorldPosition.ToString() }).ToArray();
    return new {Ready=true,version,materials,faces,count=slots.Count,localCount=local.Length,ordered,restored,num,hiddenCount,inView,extras,
        Passed=ordered && restored && faces.All(f=>f.covered>.02f && f.changed>.01f) &&
            faces.Count(f=>f.after<f.before*.5f)==1};
}
finally {scene.Destroy();}

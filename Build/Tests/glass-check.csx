var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Glass camera");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 78;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var map = new GameObject(true,"Window test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    var version = mount.GetType().Assembly.GetName().Version.ToString();
    var panes = new List<(ModelRenderer renderer,int slot,Material material)>();
    foreach(var r in scene.GetAllComponents<ModelRenderer>().Where(r=>r.Active && r.Model!=null))
        for(int i=0;i<r.Materials.Count;i++){
            var m=r.MaterialOverride ?? r.Materials.GetOverride(i) ?? r.Materials.GetOriginal(i);
            if(m?.Shader?.ResourcePath=="shaders/deadlock_glass.shader" && !m.ResourcePath.Contains("frost")) panes.Add((r,i,m));
        }
    // The stock standard shader has no NPR discard path, so a hidden pane is the mount's own nothing
    // material (DeadlockModelPass.Nothing): translucent with no opacity, which leaves the frame alone.
    var nothing=Material.Create("glass-test-hidden","shaders/standard.shader");
    nothing.SetFeature("F_TRANSLUCENT",1);
    nothing.Set("OpacityScale",0f);
    using var image=new Sandbox.Bitmap(768,432);
    eye.WorldPosition=new Vector3(11045,-6090,-165);
    eye.WorldRotation=Rotation.LookAt(new Vector3(10260,-6260,-140)-eye.WorldPosition);
    await System.Threading.Tasks.Task.Delay(800);
    for(int i=0;i<30;i++){scene.GameTick(1f/60);if(i%5==0)camera.RenderToBitmap(image,false);}
    float[] Capture(string tag)
    {
        for(int i=0;i<6;i++){scene.GameTick(.000001f);camera.RenderToBitmap(image,false);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,tag+"-"+version+".png"),image.ToPng());
        var pixels=new List<float>();
        for(int y=218;y<355;y++)for(int x=440;x<737;x++){
            var p=image.GetPixel(x,y);
            pixels.Add(p.r*.2126f+p.g*.7152f+p.b*.0722f);
        }
        return pixels.ToArray();
    }
    var shown=Capture("pane");
    var frost=scene.GetAllComponents<Deadlock.DeadlockWindowFrost>().Single();
    bool ordered=frost.Panes.Count>0 && frost.Panes.All(p=>p.Active && !p.RenderOptions.Game);
    frost.Enabled=false;
    bool restored=frost.Panes.All(p=>p.RenderOptions.Game);
    frost.Enabled=true;
    var feed=new GameObject(true,"Window feed").Components.Create<CameraComponent>();
    feed.IsMainCamera=false;
    feed.FieldOfView=86;
    feed.EnablePostProcessing=true;
    feed.PostProcessAnchor=feed.GameObject;
    var primary=eye.WorldTransform;
    eye.WorldPosition=new Vector3(10925,-6000,-210);
    eye.WorldRotation=Rotation.LookAt(new Vector3(-800,-220,-126));
    camera.FieldOfView=86;
    feed.WorldTransform=eye.WorldTransform;
    (double edge,double center,int cyan) Sample(CameraComponent view,string tag)
    {
        for(int i=0;i<6;i++){scene.GameTick(.000001f);view.RenderToBitmap(image,false);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,tag+"-"+version+".png"),image.ToPng());
        double edge=0,center=0;
        int cyan=0;
        // Left pane, just above its bottom rail and across the adjacent building.
        for(int x=32;x<115;x++)
            for(int y=40;y<250;y++){
                var p=image.GetPixel(x,y);
                double l=p.r*.2126+p.g*.7152+p.b*.0722;
                if(y>=226) edge+=l;
                if(y<140){
                    center+=l;
                    if(p.b>.62 && p.g>.54 && p.r<.59) cyan++;
                }
            }
        return(edge/(83*24),center/8300,cyan);
    }
    var front=Sample(camera,"angle");
    var side=Sample(feed,"feed");
    feed.Enabled=false;
    scene.GameTick(.000001f);
    feed.Enabled=true;
    var resumed=Sample(feed,"resumed");
    foreach(var p in frost.Panes) p.Enabled=false;
    var plain=Sample(camera,"no-ice");
    foreach(var p in frost.Panes) p.Enabled=true;
    feed.GameObject.DestroyImmediate();
    eye.WorldTransform=primary;
    camera.FieldOfView=78;
    bool oblique=front.edge>plain.edge+.15 && front.center>plain.center*.8 && front.cyan<830 &&
        Math.Abs(side.edge-front.edge)<.05 && Math.Abs(resumed.edge-front.edge)<.05 && side.cyan<830;
    foreach(var (r,i,m) in panes) r.Materials.SetOverride(i,nothing);
    var bare=Capture("bare");
    // Clear glass can match the uncovered skyline. Use an opaque substitute
    // on the same slots to prove this camera actually looks through the pane.
    // A stock material with no color texture samples the engine's error texture, so bind a solid.
    using var solid=Texture.Create(1,1,ImageFormat.RGBA8888).WithData(new byte[]{32,32,160,255}).Finish();
    var opaque=Material.Create("glass-test-blocked","shaders/standard.shader");
    opaque.SetFeature("F_RENDER_BACKFACES",1);
    opaque.Set("Color",solid);
    foreach(var (r,i,m) in panes)
        if(m.GetVector4("g_flWindowFilm").x>0) r.Materials.SetOverride(i,opaque);
    var blocked=Capture("blocked-pane");
    var covered=blocked.Zip(bare,(a,b)=>Math.Abs(a-b)>.02f).Count(v=>v);
    var error=shown.Zip(bare,(a,b)=>Math.Abs(a-b)).Average();
    var materials=panes.Select(p=>p.material).Distinct().Select(m=>new{path=m.ResourcePath.Replace("_mip2.vmat",".vmat"),blur=m.GetVector4("g_flGlassBlur").x,refract=m.GetVector4("g_flGlassRefract").x,clear=m.GetFeature("F_CLEAR_PANE"),lens=m.GetFeature("F_GLOBE_LENS")}).ToArray();
    var authored=materials.Any(m=>m.path.EndsWith("/glass_structure_trans_noblur_01.vmat") && m.clear==1 && m.blur==0 && m.refract==0) &&
        materials.Any(m=>m.path.EndsWith("/hideout_displaycase_glass01.vmat") && m.clear==0 && Math.Abs(m.blur-.001f)<.00001f) &&
        materials.All(m=>m.lens==(m.path.EndsWith("/hideout_snowglobe_glass.vmat")?1:0)) &&
        materials.Any(m=>m.lens==1 && m.clear==0 && Math.Abs(m.refract+.004389f)<.00001f && Math.Abs(m.blur-.001f)<.00001f);
    return new { Ready=true,version,covered,error,authored,shown=shown.Average(),bare=bare.Average(),materials,
        ordered,restored,iceMeshes=frost.Panes.Count,oblique,front.edge,front.center,front.cyan,sideEdge=side.edge,sideCyan=side.cyan,resumedEdge=resumed.edge,plainEdge=plain.edge,plainCenter=plain.center,
        Passed=oblique && ordered && restored && authored && covered>500 && bare.Average()>.1f && error<.03f && shown.Average()>bare.Average()*.8f };
}
finally {scene.Destroy();}

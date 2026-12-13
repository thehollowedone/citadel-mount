var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var eye=new GameObject(true,"Window camera");
    var camera=eye.Components.Create<CameraComponent>();
    camera.FieldOfView=86;
    camera.EnablePostProcessing=true;
    camera.PostProcessAnchor=eye;
    var map=new GameObject(true,"Window inspection").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";map.SpawnHero="";map.LoadMap();
    var slots=new List<(ModelRenderer r,int i,Material m)>();
    foreach(var r in scene.GetAllComponents<ModelRenderer>().Where(r=>r.Active && r.Model!=null))
        for(int i=0;i<r.Materials.Count;i++){
            var m=r.MaterialOverride ?? r.Materials.GetOverride(i) ?? r.Materials.GetOriginal(i);
            if(m?.Shader?.ResourcePath=="shaders/deadlock_glass.shader" || m?.ResourcePath?.Contains("frost")==true || r.Model.ResourcePath?.Contains("frost")==true) slots.Add((r,i,m));
        }
    var nothing=Material.Create("diagonal-hidden","shaders/deadlock_pbr.shader");
    nothing.SetFeature("F_USE_NPR_LIGHTING",1);
    nothing.SetFeature("F_NPR_OUTLINE",1);
    nothing.SetFeature("F_RENDER_BACKFACES",1);
    nothing.Set("g_flNprOutlineEnabled",0f);
    using var image=new Sandbox.Bitmap(1280,720);
    eye.WorldPosition=new Vector3(10925,-6000,-210);
    eye.WorldRotation=Rotation.LookAt(new Vector3(-800,-220,-126));
    await System.Threading.Tasks.Task.Delay(800);
    for(int i=0;i<30;i++){scene.GameTick(1f/60);if(i%5==0)camera.RenderToBitmap(image,false);}
    var captures=new List<object>();
    void Save(string tag)
    {
        for(int i=0;i<5;i++){scene.GameTick(.000001f);camera.RenderToBitmap(image,false);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,tag+".png"),image.ToPng());
        int cyan=0;
        for(int y=60;y<620;y+=2)for(int x=100;x<660;x+=2){var p=image.GetPixel(x,y);if(p.b>.62f && p.g>.54f && p.r<.59f)cyan++;}
        captures.Add(new{tag,cyan});
    }
    Save("oblique");
    camera.EnablePostProcessing=false; Save("raw");camera.EnablePostProcessing=true;
    foreach(var (r,i,m) in slots) if(m?.ResourcePath?.Contains("frost")!=true) r.Materials.SetOverride(i,nothing);
    Save("withoutGlass");
    foreach(var (r,i,m) in slots) r.Materials.SetOverride(i,nothing);
    Save("withoutFrost");
    return new{Ready=true,captures,materials=slots.Select(s=>new{mat=s.m?.ResourcePath,shader=s.m?.Shader?.ResourcePath,model=s.r.Model.ResourcePath}).Distinct().Take(32).ToArray()};
}
finally{scene.Destroy();}

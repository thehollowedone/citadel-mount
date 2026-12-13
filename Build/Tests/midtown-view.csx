var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    // WORLD_SIGNATURE
    var eye = new GameObject(true, "Bridge comparison");
    var camera = eye.Components.Create<CameraComponent>();
    var defaultFar = camera.ZFar;
    camera.FovAxis = CameraComponent.Axis.Horizontal;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var map = new GameObject(true, "Midtown").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    var load=map.LoadMapAsync();
    var deferred=!load.IsCompleted;
    var joined=!deferred || object.ReferenceEquals(load,map.LoadMapAsync());
    await load;
    var world=WorldSignature(map.GameObject);
    if (!joined || !scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Any())
        return new {Ready=false, deferred, joined};
    // Let the editor process uploads between draws. GameTick alone doesn't advance the renderer's queue.
    await System.Threading.Tasks.Task.Delay(1500);
    var version = mount.GetType().Assembly.GetName().Version?.ToString();
    var views = new List<object>();
    async System.Threading.Tasks.Task View(string tag, Vector3 position, Vector3 target, float fov, int width, int height)
    {
        using var image = new Sandbox.Bitmap(width,height);
        camera.FieldOfView = fov;
        eye.WorldPosition = position;
        eye.WorldRotation = Rotation.LookAt(target - position);
        var renderMs = new List<double>();
        var clock = new System.Diagnostics.Stopwatch();
        for (int f=0; f<20; ++f)
        {
            scene.GameTick(1f/60);
            if(f%5!=4) continue;
            clock.Restart();
            camera.RenderToBitmap(image,false);
            clock.Stop();
            renderMs.Add(clock.Elapsed.TotalMilliseconds);
            if (f < 19) await System.Threading.Tasks.Task.Delay(350);
        }
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__, tag + "-" + version + ".png"), image.ToPng());
        int clipped = 0, black = 0;
        double mean = 0;
        for (int y=0;y<height;y++) for (int x=0;x<width;x++)
        {
            var pixel = image.GetPixel(x,y);
            var luma = pixel.r*.2126 + pixel.g*.7152 + pixel.b*.0722;
            mean += luma;
            if (luma > .98) clipped++;
            if (luma < .02) black++;
        }
        views.Add(new {tag,at=position.ToString(),toward=target.ToString(),fov,width,height,mean=mean/(width*height),clipped,black,renderMs});
    }
    // Opposite directions. The subway sign is on the +X side of this bridge.
    await View("subway", new Vector3(77,-566,363), new Vector3(4,231,437), 103.7f,1068,485);
    await View("crosswalk", new Vector3(-197,685,329), new Vector3(79,-66,354), 86f,960,540);
    await System.Threading.Tasks.Task.Delay(500);
    camera.ZFar = 6500;
    await View("short-crossing", new Vector3(-197,685,329), new Vector3(79,-66,354), 86f,960,540);
    camera.ZFar = defaultFar;
    await View("full-crossing", new Vector3(-197,685,329), new Vector3(79,-66,354), 86f,960,540);
    // VIEW_CONTROLS
    var flashlight=LightPair("street-light",new Vector3(-197,685,329),new Vector3(-120,540,250));
    var paint = new List<object>();
    foreach (var r in scene.GetAllComponents<ModelRenderer>())
    {
        if (!r.Active || r.Model == null || r.GameObject.Name != "cell_0_0_0_overlay") continue;
        for (var i=0; i<r.Materials.Count; i++)
        {
            var m=r.MaterialOverride ?? r.Materials.GetOverride(i) ?? r.Materials.GetOriginal(i);
            if (m == null || !m.Name.Contains("road_paint")) continue;
            var color=m.GetTexture("g_tColor");
            paint.Add(new {slot=i,mat=m.Name,shader=m.Shader?.ResourcePath,tex=color?.ResourcePath,width=color?.Width,
                opaque=r.SceneObject.Flags.IsOpaque, translucent=r.SceneObject.Flags.IsTranslucent});
        }
    }
    return new {Ready=true, version, deferred, joined, world, defaultFar, views=views.Take(2).ToArray(), controls=views.Skip(2).ToArray(), flashlight,paint};
}
finally { scene.Destroy(); }

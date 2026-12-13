var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var profiles = new List<float>();
foreach (var name in new[] { "dl_hideout", "dl_midtown" })
{
    var level = new Scene();
    try
    {
        using var scope = level.Push();
        var map = new GameObject(true, "Profile check").Components.Create<Deadlock.DeadlockMap>();
        map.SpawnHero = "";
        map.MapName = name;
        map.LoadMap();
        profiles.Add(level.GetAllComponents<Deadlock.DeadlockPostProcess>().First().BloomRadius);
    }
    finally { level.Destroy(); }
}

var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Radius check");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 90;
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    camera.BackgroundColor = new Color(4, 0, 4);
    var root = new GameObject(true, "Bloom volume");
    var volume = root.Components.Create<PostProcessVolume>();
    volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
    volume.BlendWeight = 1;
    var effect = root.Components.Create<Deadlock.DeadlockPostProcess>();
    effect.Exposure = effect.ExposureBias = effect.VignetteStrength = 0;
    // Isolate one coarse mip. Changing radius should move energy outward while preserving the core.
    effect.BloomWeights = new List<float>{ 0, 0, 1, 0, 0 };
    foreach (int side in new[] { -1, 1 })
    {
        var slab = new GameObject(true, "Mask");
        var renderer = slab.Components.Create<ModelRenderer>();
        renderer.Model = Model.Cube;
        var size = renderer.Model.Bounds.Size;
        slab.WorldScale = new Vector3(2 / size.x, 256 / size.y, 512 / size.z);
        slab.WorldPosition = new Vector3(128, side * 134, 0);
        renderer.Tint = Color.Black;
    }
    using var image = new Sandbox.Bitmap(512, 512);
    var samples = new List<object>();
    var fallback = effect.BloomRadius;
    var passed = fallback == 0 && profiles.All(x => MathF.Abs(x - .6f) < .0001f);
    double Capture(float radius)
    {
        effect.BloomRadius = radius;
        for (int i=0; i<3; ++i)
        {
            scene.GameTick(1f/60);
            camera.RenderToBitmap(image, false);
        }
        double energy = 0, second = 0;
        for (int x=0; x<512; ++x)
        {
            var c = image.GetPixel(x, 256);
            var light = Math.Max(0, (c.r + c.b) * .5 - c.g);
            energy += light;
            second += light * (x-255.5) * (x-255.5);
        }
        var width = Math.Sqrt(second / Math.Max(.001, energy));
        var core = image.GetPixel(256, 256);
        passed &= core.r > .9 && core.b > .9 && core.g < .01 && energy > 0;
        samples.Add(new { radius, width, energy });
        return width;
    }
    var legacy = Capture(fallback);
    var tight = Capture(.1f);
    var authored = Capture(profiles[0]);
    var unit = Capture(1);
    var wide = Capture(2);
    var replay = Capture(fallback);
    passed &= tight < authored && authored < unit && unit < wide && tight < legacy && Math.Abs(replay - legacy) < .05;
    return new { Ready = true, Passed = passed, profiles, samples };
}
finally { scene.Destroy(); }

var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false, Stage = "mount" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Bloom camera");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 90;
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var root = new GameObject(true, "Bloom volume");
    var volume = root.Components.Create<PostProcessVolume>();
    volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
    volume.BlendWeight = 1;
    var effect = root.Components.Create<Deadlock.DeadlockPostProcess>();
    effect.Exposure = effect.ExposureBias = effect.VignetteStrength = 0;
    // A narrow opening onto an HDR clear colour gives an exact input without relying on particle assets.
    camera.BackgroundColor = new Color( 4f, 0, 4f );
    foreach (int side in new[]{ -1, 1 })
    {
        var slab = new GameObject(true,"Dark mask");
        var renderer = slab.Components.Create<ModelRenderer>();
        renderer.Model = Model.Cube;
        var size = renderer.Model.Bounds.Size;
        slab.WorldScale = new Vector3(2 / size.x, 256 / size.y, 512 / size.z);
        slab.WorldPosition = new Vector3(128, side * 134, 0);
        renderer.Tint = Color.Black;
    }
    using var image = new Sandbox.Bitmap(512, 512);
    // Average both sides of the line. Subtract green so a grey exposure shift cannot pass as bloom.
    float Band(int start, int end)
    {
        float sum = 0;
        for (int y = 192; y < 320; y++)
        for (int x = start; x < end; x++)
        {
            var a = image.GetPixel(255 - x, y);
            var b = image.GetPixel(256 + x, y);
            sum += (a.r + a.b + b.r + b.b) * .25f - (a.g + b.g) * .5f;
        }
        return sum / (128 * (end - start));
    }
    var samples = new List<object>();
    float Capture(float strength)
    {
        effect.BloomStrength = strength;
        for (int i = 0; i < 2; i++)
        {
            scene.GameTick(1f / 60);
            camera.RenderToBitmap(image, false);
        }
        var halo = Band(30, 46);
        samples.Add(new { strength, core = Band(0, 4), halo, far = Band(180, 210), center = image.GetPixel(256,256).ToString(), corner = image.GetPixel(5,5).ToString() });
        return halo;
    }
    var off = Capture(0);
    var visible = Band(0, 4) > .15f && MathF.Abs(off) < .01f;
    var low = Capture(.03f);
    var high = Capture(.5f);
    return new { Ready = visible && low > off && high > low && high > Band(180, 210), visible, samples };
}
finally { scene.Destroy(); }

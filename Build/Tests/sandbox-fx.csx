// Compare actual Sandbox effect prefabs under the same post-process component as the maps.
var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false };
var rows = new List<object>();
bool passed = true;
foreach (var name in new[]{"beam-end", "freeze"})
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var eye = new GameObject(true, "Effect camera");
        var camera = eye.Components.Create<CameraComponent>();
        camera.FieldOfView = 85;
        camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
        camera.BackgroundColor = Color.Black;
        camera.EnablePostProcessing = true;
        camera.PostProcessAnchor = eye;
        var root = new GameObject(true, "Post-processing");
        var volume = root.Components.Create<PostProcessVolume>();
        volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
        volume.BlendWeight = 1;
        var effect = root.Components.Create<Deadlock.DeadlockPostProcess>();
        effect.Exposure = effect.ExposureBias = effect.VignetteStrength = 0;
        var center = new Vector3(160,0,0);
        var path = $"weapons/physgun/effects/{name}.prefab";
        var prefab = PrefabFile.Load(path);
        if (!prefab.IsValid()) return new { Ready=false, path };
        var fx = GameObject.Clone(prefab, new CloneConfig { Transform = new Transform(center,Rotation.FromYaw(180)), StartEnabled=false });
        foreach (var sound in fx.GetComponentsInChildren<SoundPointComponent>(true)) sound.Enabled=false;
        foreach (var renderer in fx.GetComponentsInChildren<ModelRenderer>(true)) renderer.Enabled = false;
        var target = new GameObject(true,"Effect target");
        target.WorldPosition = center;
        var shape = target.Components.Create<ModelRenderer>();
        shape.Model = Model.Load("models/dev/box.vmdl");
        target.WorldScale = Vector3.One * (26f / shape.Model.Bounds.Size.x);
        shape.Tint = Color.Black;
        var emitters = fx.GetComponentsInChildren<ParticleModelEmitter>(true).ToArray();
        foreach (var emitter in emitters) emitter.Target = target;
        target.Enabled = name == "freeze";
        scene.GameTick(1f/60);
        fx.Enabled = true;
        using var image = new Sandbox.Bitmap(384,384);
        var counts=new List<int>();
        var stages=new List<object>();
        for (int i=0;i<9;++i) {
            scene.GameTick(1f/60);
            camera.RenderToBitmap(image,false);
            var systems=scene.GetAllComponents<ParticleEffect>().ToArray();
            counts.Add(systems.Sum(x=>x.ParticleCount));
            if(i==1) shape.Enabled=false;
            if(name=="freeze" && i%2==0)
                stages.Add(new { i, bounds=systems.Select(x=>x.ParticleBounds.ToString()).ToArray(), now=Time.Now, visible=systems.Select(x=>x.Particles.Count).ToArray() });
        }
        (float Peak, float Halo) Read(float strength)
        {
            effect.BloomStrength = strength;
            for (int i=0;i<2;i++) { scene.GameTick(.000001f); camera.RenderToBitmap(image,false); }
            float peak=0, total=0;
            int count=0;
            for(int y=0;y<384;y+=2) for(int x=0;x<384;x+=2)
            {
                var p=image.GetPixel(x,y);
                float v=Math.Max(p.r,Math.Max(p.g,p.b));
                peak=Math.Max(v,peak);
                int d=(x-192)*(x-192)+(y-192)*(y-192);
                if (d>48*48 && d<130*130) { total+=v; count++; }
            }
            return (peak,total/count);
        }
        var off=Read(0);
        var low=Read(.03f);
        var high=Read(.5f);
        bool ok=off.Peak>.15f && high.Halo>low.Halo && low.Halo>=off.Halo-.002f;
        passed &= ok;
        rows.Add(new{name,ok,emitters=emitters.Length,counts,peak=off.Peak,off=off.Halo,low=low.Halo,high=high.Halo,stages});
    }
    finally { scene.Destroy(); }
}
return new {Ready=true, Passed=passed, rows};

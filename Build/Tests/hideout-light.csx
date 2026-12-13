var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Lighting audit");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 78;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var map = new GameObject(true, "Lighting test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    await System.Threading.Tasks.Task.Delay(500);
    var actors=scene.GetAllComponents<SkinnedModelRenderer>().Where(s=>s.Active &&
        (s.Sequence.Name=="projector_spin" || s.Sequence.Name=="lady_fancy_anim_sit" ||
        s.Sequence.Name?.StartsWith("ghost_pigeon_anim_idle")==true)).ToArray();
    var volumes = scene.GetAllComponents<Deadlock.DeadlockPostProcess>().ToArray();
    var original = volumes.Select(v => v.BloomStrength).ToArray();
    var particles = scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().ToArray();
    foreach(var p in particles) p.PlayInEditor = true;
    var version = mount.GetType().Assembly.GetName().Version?.ToString();
    var results = new List<object>();
    using var image = new Sandbox.Bitmap(768,432);
    async System.Threading.Tasks.Task View(string name, Vector3 position, Vector3 target)
    {
        eye.WorldPosition = position;
        eye.WorldRotation = Rotation.LookAt(target - position);
        await System.Threading.Tasks.Task.Delay(100);
        for (int f=0; f<90; ++f)
        {
            scene.GameTick(1f/60);
            if (f%12 == 0)
            {
                foreach(var s in actors) s.SceneModel.Update(1f/60);
                camera.RenderToBitmap(image,false);
            }
        }
        foreach (bool reference in new[]{true,false})
        {
            for(int i=0;i<volumes.Length;++i) volumes[i].BloomStrength = reference ? 0.5f : original[i];
            // Refresh the volume cache while keeping the two renders within microseconds.
            for(int f=0;f<3;++f) { scene.GameTick(.000001f); camera.RenderToBitmap(image,false); }
            var tag = name + (reference ? "-high" : "-map");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__, tag + "-" + version + ".png"), image.ToPng());
            int bright = 0, white = 0, dark = 0;
            float mean = 0;
            for (int y=0;y<432;y++) for (int x=0;x<768;x++)
            {
                var pixel = image.GetPixel(x,y);
                if (pixel.r > .97 || pixel.b > .97 || pixel.g > .97) bright++;
                if (pixel.r > .85 && pixel.g > .85 && pixel.b > .85) white++;
                float luma = pixel.r * .21f + pixel.g * .72f + pixel.b * .07f;
                mean += luma;
                if (luma < .03f) dark++;
            }
            results.Add(new {tag, bright, white, dark, mean=mean/(768*432), playing=particles.Count(p=>p.IsPlaying)});
        }
    }
    await View("hearth", new Vector3(11318,-5396,-286), new Vector3(11250,-5318,-310));
    await View("mantel", new Vector3(11454,-5680,-235), new Vector3(11191,-5318,-264));
    await View("candles", new Vector3(12110,-5465,-246), new Vector3(12068,-5345,-264));
    await View("bar", new Vector3(11320,-7015,-260), new Vector3(11444,-6907,-264));
    await View("shop", new Vector3(11195,-7780,-260), new Vector3(11045,-7902,-264));
    await View("lounge", new Vector3(11240,-5730,-260), new Vector3(11119,-5655,-267));
    await View("projector", new Vector3(12095,-5710,-260), new Vector3(12246,-5510,-250));
    await View("audience", new Vector3(12275,-5620,-272), new Vector3(12344,-5747,-294));
    await View("perch", new Vector3(10213,-6380,-414), new Vector3(10272,-6510,-456));
    await View("village", new Vector3(11555,-6088,-255), new Vector3(11193,-6088,-297));
    await View("exterior", new Vector3(10760,-6090,-249), new Vector3(10260,-6260,-263));
    await View("frost", new Vector3(11045,-6090,-165), new Vector3(10260,-6260,-140));
    await View("rug", new Vector3(11446,-8385,-273), new Vector3(11732,-8319,-300));
    await View("ashtray", new Vector3(12044,-5800,12), new Vector3(12044,-5701,-5));
    var models=actors.Select(s=>new{s.Sequence.Name,at=s.WorldPosition.ToString(),s.SceneModel.RenderingEnabled,
        bounds=s.SceneModel.Bounds.ToString(), model=s.Model.Bounds.ToString(), root=s.SceneModel.GetBoneLocalTransform(0).Position.ToString()}).ToArray();
    // VIEW_CONTROLS
    var card = scene.GetAllComponents<ModelRenderer>()
        .Where(r=>r.Active && r.GameObject.Name.Contains("smoke_card"))
        .OrderBy(r=>r.WorldPosition.Distance(eye.WorldPosition)).FirstOrDefault();
    var smoke=card!=null ? LightPair("plume",eye.WorldPosition,new Vector3(12044,-5701,-5),card) : null;
    var flashlight=LightPair("room-light",new Vector3(12044,-5800,12),new Vector3(12044,-5650,5));
    return new{ Ready=true, version, original, results, models, smoke, flashlight, cardAt=card?.WorldPosition.ToString() };
}
finally { scene.Destroy(); }

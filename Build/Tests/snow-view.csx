var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Snow camera");
    var camera = eye.Components.Create<CameraComponent>();
    camera.FovAxis = CameraComponent.Axis.Horizontal;
    camera.EnablePostProcessing = true;
    camera.PostProcessAnchor = eye;
    var map = new GameObject(true, "Snow view").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    await System.Threading.Tasks.Task.Delay(1500);

    var version = mount.GetType().Assembly.GetName().Version?.ToString();
    var snow = scene.GetAllComponents<Deadlock.DeadlockParticleEffect>()
        .Where(p => p.Particle?.Definition?.Name is { } n && n.Contains("snow", StringComparison.OrdinalIgnoreCase))
        .ToArray();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    int Live(Deadlock.DeadlockParticleEffect effect)
    {
        var simulation = effect.GetType().GetField("simulation", flags)?.GetValue(effect) as Deadlock.Particles.ParticleSystemSimulation;
        if (simulation == null) return 0;
        int count = simulation.Particles?.Count ?? 0;
        foreach (var child in simulation.Children) count += child.Particles?.Count ?? 0;
        return count;
    }

    var views = new List<object>();
    var watch = new System.Diagnostics.Stopwatch();
    using var image = new Sandbox.Bitmap(960, 540);
    async System.Threading.Tasks.Task<int> Settle(int frames)
    {
        for (int f = 0; f < frames; ++f)
        {
            scene.GameTick(1f / 60);
            if (f % 6 == 0) camera.RenderToBitmap(image, false);
        }
        var live = 0;
        foreach (var effect in snow) live += Live(effect);
        return live;
    }
    async System.Threading.Tasks.Task View(string tag, Vector3 position, Vector3 target, float fov, bool shoot)
    {
        camera.FieldOfView = fov;
        eye.WorldPosition = position;
        eye.WorldRotation = Rotation.LookAt(target - position);
        var live = await Settle(24);
        if (!shoot) return;
        camera.RenderToBitmap(image, false);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__, tag + "-" + version + ".png"), image.ToPng());
        int bright = 0;
        double mean = 0;
        for (int y = 0; y < 540; y++) for (int x = 0; x < 960; x++)
        {
            var pixel = image.GetPixel(x, y);
            var luma = pixel.r * .2126 + pixel.g * .7152 + pixel.b * .0722;
            mean += luma;
            if (luma > .92) bright++;
        }
        views.Add(new { tag, at = position.ToString(), toward = target.ToString(), fov, live, mean = mean / (960 * 540), bright });
    }
    async System.Threading.Tasks.Task<double> Cost(string tag, Vector3 position, Vector3 target, float fov, int frames)
    {
        camera.FieldOfView = fov;
        eye.WorldPosition = position;
        eye.WorldRotation = Rotation.LookAt(target - position);
        await Settle(12);
        watch.Restart();
        for (int f = 0; f < frames; ++f) camera.RenderToBitmap(image, false);
        watch.Stop();
        return watch.Elapsed.TotalMilliseconds / frames;
    }

    var street = (new Vector3(10760, -6090, -249), new Vector3(10260, -6260, -263), 78f);
    var window = (new Vector3(11045, -6090, -165), new Vector3(10260, -6260, -140), 78f);
    var ground = (new Vector3(10990, -6135, -222), new Vector3(10900, -6260, -262), 82f);
    var flakes = (new Vector3(10900, -6120, -240), new Vector3(10450, -6280, -120), 78f);
    var capacity = snow.Length;

    await View("snow-street", street.Item1, street.Item2, street.Item3, true);
    await View("snow-window", window.Item1, window.Item2, window.Item3, true);
    await View("snow-ground", ground.Item1, ground.Item2, ground.Item3, true);
    await View("snow-flakes", flakes.Item1, flakes.Item2, flakes.Item3, true);

    // The same ground without the mount's powder sheet, to separate it from the map's own snow.
    var fields = scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().ToArray();
    foreach (var field in fields) field.Enabled = false;
    await Settle(10);
    await View("snow-ground-map", ground.Item1, ground.Item2, ground.Item3, true);
    await View("snow-window-map", window.Item1, window.Item2, window.Item3, true);
    foreach (var field in fields) field.Enabled = true;

    // What the snow-covered surfaces actually draw with.
    var materials = new List<object>();
    foreach (var model in scene.GetAllComponents<ModelRenderer>())
    {
        if (!model.Active || model.Model == null) continue;
        for (var i = 0; i < model.Materials.Count; i++)
        {
            var material = model.MaterialOverride ?? model.Materials.GetOverride(i) ?? model.Materials.GetOriginal(i);
            if (material == null || !material.Name.Contains("snow", StringComparison.OrdinalIgnoreCase)) continue;
            materials.Add(new
            {
                model = model.GameObject.Name, at = model.WorldPosition.ToString(), slot = i, name = material.Name,
                shader = material.Shader?.ResourcePath,
                color = material.GetTexture("g_tColor")?.ResourcePath ?? material.GetTexture("g_tColor1")?.ResourcePath,
                normal = material.GetTexture("g_tNormalRoughness")?.ResourcePath ?? material.GetTexture("g_tNormalRoughness1")?.ResourcePath,
                packed = material.GetTexture("g_tPacked")?.ResourcePath ?? material.GetTexture("g_tPacked1")?.ResourcePath,
                frost = material.GetVector4("g_flWindowFrost").x,
                opacity = material.GetVector4("g_flOpacityScale").x,
                selfIllum = material.GetVector4("g_flSelfIllumScale").x
            });
        }
    }
    var frosts = scene.GetAllComponents<Deadlock.DeadlockWindowFrost>().Select(f => new { panes = f.Panes.Count }).ToArray();
    var surfaces = scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().Select(s => new
    {
        outdoor = s.Outdoor, volume = s.Volume?.GameObject.Name, at = s.WorldPosition.ToString(),
        bounds = s.Volume?.LocalBounds.Size.ToString(), effect = s.Effect
    }).ToArray();

    // Is the sheet hidden by the map's own translucent drift, or is it not drawing at all?
    var drift = scene.GetAllComponents<ModelRenderer>()
        .Where(r => r.Active && r.Model != null && r.GameObject.Name.Contains("snowdrif", StringComparison.OrdinalIgnoreCase))
        .ToArray();
    foreach (var renderer in drift) renderer.Enabled = false;
    await View("snow-ground-nodrift", ground.Item1, ground.Item2, ground.Item3, true);
    foreach (var renderer in drift) renderer.Enabled = true;
    var driftNames = drift.Select(r => r.GameObject.Name).Distinct().ToArray();

    // What the snow brush's own mesh built: tiles, triangles and the cover range they carry.
    var built = new List<object>();
    foreach (var field in fields)
    {
        var type = field.GetType();
        var tileField = type.GetField("tiles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var tiles = tileField?.GetValue(field) as System.Collections.IDictionary;
        if (tiles == null) continue;
        int count = 0, tris = 0, covered = 0, verts = 0;
        float min = 1, max = 0;
        foreach (System.Collections.DictionaryEntry entry in tiles)
        {
            var tile = entry.Value;
            var tileType = tile.GetType();
            var n = (int)tileType.GetField("Count", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(tile);
            var vertices = tileType.GetField("Vertices", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(tile);
            var cover = tileType.GetField("Cover", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(tile) as float[];
            if (n > 0) { count++; tris += n / 3; }
            for (var v = 0; v < cover.Length; v++)
            {
                verts++;
                if (cover[v] <= 0) continue;
                covered++;
                min = MathF.Min(min, cover[v]);
                max = MathF.Max(max, cover[v]);
            }
        }
        built.Add(new { outdoor = field.Outdoor, tiles = tiles.Count, drawn = count, triangles = tris, verts, covered, minCover = min, maxCover = max, enabled = field.Enabled });
    }

    var probe = new { editor = scene.IsEditor, camera = scene.Camera.IsValid(), cameraAt = scene.Camera?.WorldPosition.ToString(), appIsEditor = Sandbox.Game.IsEditor };
    var midtown = new List<object>();
    {
        var other = new Scene();
        try
        {
            using (other.Push())
            {
                var cam = new GameObject(true, "Midtown eye");
                var lens = cam.Components.Create<CameraComponent>();
                var m = new GameObject(true, "Midtown").Components.Create<Deadlock.DeadlockMap>();
                m.MapName = "dl_midtown";
                m.SpawnHero = "";
                m.LoadMap();
                for (int i = 0; i < 30; i++) other.GameTick(1f / 30);
                foreach (var field in other.GetAllComponents<Deadlock.DeadlockSnowSurface>())
                {
                    var tileField = field.GetType().GetField("tiles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var tiles = tileField?.GetValue(field) as System.Collections.IDictionary;
                    var fall = field.GetType().GetField("fallCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(field);
                    midtown.Add(new { field.Outdoor, editor = other.IsEditor, camera = other.Camera.IsValid(), tiles = tiles?.Count ?? -1, fall });
                }
            }
        }
        finally { other.Destroy(); }
    }

    // Interleave the two states and average, so shader and pipeline warm-up lands on both.
    var on = new List<double>();
    var off = new List<double>();
    for (var round = 0; round < 3; round++)
    {
        on.Add(await Cost("snow-on", flakes.Item1, flakes.Item2, flakes.Item3, 20));
        foreach (var effect in snow) effect.Enabled = false;
        off.Add(await Cost("snow-off", flakes.Item1, flakes.Item2, flakes.Item3, 20));
        foreach (var effect in snow) effect.Enabled = true;
    }

    var systems = snow.Select(e => new
    {
        name = e.Particle.Definition.Name,
        at = e.WorldPosition.ToString(),
        playing = e.IsPlaying,
        live = Live(e)
    }).ToArray();

    // VIEW_CONTROLS
    return new { Ready = true, version, capacity, on, off, onMin = on.Min(), offMin = off.Min(), views, systems, materials, frosts, surfaces, built, probe, midtown, driftNames };
}
finally { scene.Destroy(); }

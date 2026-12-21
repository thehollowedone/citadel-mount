var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var eye = new GameObject(true, "Snow probe eye");
    var camera = eye.Components.Create<CameraComponent>();
    eye.WorldPosition = new Vector3(10990, -6135, -222);
    var map = new GameObject(true, "Snow probe").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    for (int i = 0; i < 10; i++) scene.GameTick(1f / 30);
    var field = scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().FirstOrDefault();
    if (field == null) return new { Ready = false, reason = "no field" };
    var volume = field.Volume;
    var bounds = volume.LocalBounds;
    var center = volume.WorldTransform.PointToWorld(bounds.Center);
    var result = new
    {
        volume = volume.GetType().Name,
        trigger = volume.IsTrigger,
        active = volume.Active,
        center = center.ToString(),
        localCenter = bounds.Center.ToString(),
        size = bounds.Size.ToString(),
        scale = volume.WorldTransform.Scale,
        worldScale = volume.WorldScale
    };
    // Repeat BuildTile's own sampling over the tiles the surface would build around the camera.
    const int TileSize = 288;
    int at(float v) => (int)MathF.Floor(v / TileSize);
    var rows = new List<object>();
    int hit = 0, solid = 0, flat = 0, inside = 0, accepted = 0;
    var samples = new List<object>();
    for (int y = at(eye.WorldPosition.y) - 2; y <= at(eye.WorldPosition.y) + 2; y++)
    for (int x = at(eye.WorldPosition.x) - 2; x <= at(eye.WorldPosition.x) + 2; x++)
    {
        for (int row = 0; row <= 72; row += 4)
        for (int col = 0; col <= 72; col += 4)
        {
            var start = new Vector3(x * TileSize + col * 4, y * TileSize + row * 4, center.z + bounds.Size.z * .5f);
            var bottom = center.z - bounds.Size.z * .5f - 8;
            var trace = scene.Trace.Ray(start, start.WithZ(bottom)).IgnoreDynamic().IgnoreKeyframed()
                .WithoutTags("trigger", "playerclip", "npcclip", "sky", "player", "npc");
            var found = trace.Run();
            if (!found.Hit) { continue; }
            hit++;
            if (found.StartedSolid) { solid++; continue; }
            if (found.Normal.z < .8f) { flat++; continue; }
            var point = found.EndPosition + Vector3.Up * .65f;
            var closest = volume.FindClosestPoint(point);
            var gap = closest.Distance(point);
            if (gap * gap > 4) { inside++; if (samples.Count < 8) samples.Add(new { start = start.ToString(), point = point.ToString(), gap, surface = found.Surface?.ResourceName, normal = found.Normal.ToString() }); continue; }
            accepted++;
        }
    }
    for (int i = 0; i < 40; i++) scene.GameTick(1f / 30);
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    for (int i = 0; i < 40; i++) scene.GameTick(1f / 30);
    var tiles = field.GetType().GetField("tiles", flags).GetValue(field) as System.Collections.IDictionary;
    int drawn = 0, triangles = 0, covered = 0, verts = 0;
    float minCover = 1, maxCover = 0;
    foreach (System.Collections.DictionaryEntry entry in tiles)
    {
        var tile = entry.Value;
        var type = tile.GetType();
        int count = (int)type.GetField("Count", flags | System.Reflection.BindingFlags.Public).GetValue(tile);
        var cover = type.GetField("Cover", flags).GetValue(tile) as float[];
        if (count > 0) { drawn++; triangles += count / 3; }
        for (var v = 0; v < cover.Length; v++)
        {
            verts++;
            if (cover[v] <= 0) continue;
            covered++;
            minCover = MathF.Min(minCover, cover[v]);
            maxCover = MathF.Max(maxCover, cover[v]);
        }
    }
    return new
    {
        Ready = true,
        version = mount.GetType().Assembly.GetName().Version?.ToString(),
        volume = result,
        traces = new { hit, solid, flat, outsideVolume = inside, accepted },
        mesh = new { built = tiles.Count, drawn, triangles, verts, covered, minCover, maxCover }
    };
}
finally { scene.Destroy(); }

var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject(true, "Shader test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    await System.Threading.Tasks.Task.Delay(500);

    var tally = new Dictionary<string, int>();
    var invalid = 0;
    foreach (var renderer in scene.GetAllComponents<ModelRenderer>())
    {
        var model = renderer.Model;
        if (model is null || model.IsError) continue;
        foreach (var material in model.Materials)
        {
            if (material is null) continue;
            if (!material.IsValid) { invalid++; continue; }
            var path = material.Shader?.ResourcePath ?? "no shader";
            tally[path] = tally.TryGetValue(path, out var n) ? n + 1 : 1;
        }
    }

    var rows = tally.OrderByDescending(x => x.Value).Select(x => new { shader = x.Key, slots = x.Value }).ToArray();
    var custom = tally.Where(x => x.Key.Contains("deadlock_pbr") || x.Key.Contains("deadlock_hero")).Sum(x => x.Value);
    return new
    {
        Ready = true,
        Passed = custom > 0,
        custom,
        invalid,
        slots = tally.Values.Sum(),
        rows
    };
}
finally { scene.Destroy(); }

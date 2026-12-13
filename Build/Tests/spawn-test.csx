var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var files = mount.GetAll(Sandbox.Mounting.ResourceType.PrefabFile).ToArray();
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var results = new List<object>();
    var playerObj = new GameObject(false, "Local spawn test");
    var player = playerObj.Components.Create<global::Player>();
    var menu = new[]{"weapon","npc","item"}.SelectMany(tag => global::MountedPrefabs.WithTag(tag,"deadlock")).ToArray();
    foreach(var file in menu)
    {
        var path = file.Path;
        try
        {
            var spawner = new global::MountPrefabSpawner(path);
            if (!await spawner.Loading)
            {
                results.Add(new {path, error = "Spawner not ready"});
                continue;
            }
            var clone = (await spawner.Spawn(new Transform(new Vector3(0, results.Count * 350, 100)),player)).Single();
            var npc = clone.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true);
            var item = clone.GetComponent<BaseCombatWeapon>(true);
            var seat = clone.GetComponent<BaseChair>(true);
            var body = clone.GetComponentsInChildren<ModelRenderer>(true).FirstOrDefault(x=>x.Model?.ResourcePath?.StartsWith("mount://") == true);
            var skin = body as SkinnedModelRenderer;
            results.Add(new {
                path, title=spawner.DisplayName, size=spawner.Bounds.Size.ToString(), enabled=clone.Enabled,
                components=clone.GetComponents<Component>(true).Select(x=>x.GetType().Name).ToArray(),
                model=body?.Model?.ResourcePath, sequence=skin?.Sequence.Name,
                npc=npc is null ? null : new { npc.Health, Faction=npc.Faction.ToString(), weapons=npc.WeaponChoices?.Count },
                item=item is null ? null : new { item.UsableByNpcs, item.DisplayName, view=item.ViewModelPrefab?.Name, world=item.WorldModelPrefab?.Name, item.Ballistics.Damage, item.Ballistics.Range, item.Ballistics.Pellets },
                exits=seat?.ExitPoints?.Count()
            });
        }
        catch (Exception ex) { results.Add(new {path, error=ex.ToString()}); }
    }
    return new {Ready=true, Version=mount.GetType().Assembly.GetName().Version?.ToString(),
        Resources=files.Select(x=>x.Path).ToArray(), Entries=results,
        Picker=global::NpcWeapons.LoadPickableWeapons().Where(x=>x.PrefabPath.StartsWith("mount://deadlock/")).Select(x=>x.Title).ToArray()};
}
finally { scene.Destroy(); }

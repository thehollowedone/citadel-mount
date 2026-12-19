var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };
var rows = new List<object>();
var passed = true;
var graphField = typeof(Deadlock.DeadlockAnimator).GetField("graph",
    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
foreach (var (slug, action, idle, attack) in new[]
{
    ("neutral_library_weak", "action_shoot", "fly_idle", "shoot_idle"),
    ("neutral_underground_normal", "action_shoot", "underhand_hover_idle", "underhand_hover_attack_01_fire"),
    ("neutral_lantern_normal", "action_melee", "idle", "quick_melee_01"),
    ("neutral_plant_weak", "action_melee", "idle_01", "melee_01")
})
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        GameObject Spawn(string id, Vector3 pos)
        {
            var prefab = PrefabFile.Load($"mount://citadel/entities/npcs/{id}.prefab");
            var go = GameObject.Clone(prefab, new CloneConfig { Transform = new Transform(pos), StartEnabled = false });
            if (go.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true) is {} bot)
                bot.WeaponChoices = [];
            go.NetworkSpawn(true, null);
            return go;
        }
        var floor = new GameObject(true, "Floor").Components.Create<BoxCollider>();
        floor.Static = true;
        floor.Scale = new Vector3(1000, 1000, 32);
        floor.Center = Vector3.Down * 16;
        var creature = Spawn(slug, Vector3.Up * 2).GetComponent<Deadlock.MountedPlantNpc>();
        creature.Animator.PlayInEditor = true;
        creature.Profile.Chance = 0; // Isolate the basic attack branch.
        var foe = Spawn("trooper", new Vector3(74, 0, 2)).GetComponent<Sandbox.Npcs.BaseCombatNpc>();
        var clips = new HashSet<string>();
        var actions = new HashSet<string>();
        Deadlock.Animation.ModelAnimation2.AnimationGraph graph = null;
        bool startedActive = false;
        for (int frame = 0; frame < 210; frame++)
        {
            scene.GameTick(1f / 60);
            if (graph == null)
            {
                graph = graphField.GetValue(creature.Animator) as Deadlock.Animation.ModelAnimation2.AnimationGraph;
                if (graph == null) continue;
                startedActive = graph.DescribeState().Contains("SM_Neutral_NPC -> SM_Neutral_NPC/Active");
                graph.RecordUpdateDetails = true;
            }
            foreach (var clip in graph.SampledClips)
                clips.Add(System.IO.Path.GetFileNameWithoutExtension(clip.Name));
            var current = creature.Animator.GetId("base_action");
            if (!string.IsNullOrEmpty(current)) actions.Add(current);
        }
        bool ok = creature.Animator.IsPlaying && foe.Health < foe.MaxHealth
            && (action != "action_shoot" || startedActive)
            && actions.SetEquals(new[] { action }) && clips.Contains(idle) && clips.Contains(attack);
        passed &= ok;
        rows.Add(new { slug, ok, startedActive, actions, clips, foe.Health });
    }
    catch (Exception ex)
    {
        passed = false;
        rows.Add(new { slug, error = ex.Message });
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, Version = mount.GetType().Assembly.GetName().Version?.ToString(), Rows = rows };

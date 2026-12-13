object CheckBoneLock(Scene scene)
{
    using var scope = scene.Push();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var source = new GameObject(true, "Barrel fire probe");
    var fire = source.Components.Create<Deadlock.DeadlockParticleEffect>();
    fire.Particle = Deadlock.DeadlockParticleSystem.Load("mount://deadlock/particles/endgame/endgame_amber_barrel_fire.vpcf");
    var effect = typeof(Deadlock.DeadlockParticleEffect);
    effect.GetMethod("Create", flags).Invoke(fire, null);
    var sim = (Deadlock.Particles.ParticleSystemSimulation)effect.GetField("simulation", flags).GetValue(fire);
    var ops = (System.Collections.IEnumerable)sim.GetType().GetField("operators", flags).GetValue(sim);
    var op = ops.Cast<object>().Single(x => x.GetType().Name == "LockToBone");
    for (int i = 0; i < 60; i++) sim.Update(1f / 60, i / 60f);
    var live = sim.Particles.Count;
    var free = live > 0 && sim.Particles.Current.ToArray().All(p => float.IsFinite(p.Position.LengthSquared()));

    var particles = new Deadlock.Particles.ParticleCollection(new Deadlock.Particles.Particle(), 1);
    particles.Add();
    var start = new System.Numerics.Vector3(21, 14, 3);
    var prior = start - System.Numerics.Vector3.UnitY;
    particles.Current[0] = new Deadlock.Particles.Particle { Position = start, PositionPrevious = prior, Lifetime = 1, Age = 0.2f };
    var operate = op.GetType().GetMethod("Operate", flags);
    void Apply() => operate.Invoke(op, new object[] { particles, 1f / 60, sim.RenderState, 1f });
    Apply();
    var freeMotion = particles.Current[0].Position == start && particles.Current[0].PositionPrevious == prior;

    var owner = new GameObject(true, "Skinned probe");
    var skin = owner.Components.Create<SkinnedModelRenderer>();
    skin.Model = Model.Load("mount://deadlock/models/npc/trooper/trooper_humanoid.vmdl");
    skin.UseAnimGraph = false;
    skin.PlaybackRate = 0;
    skin.SceneModel.UpdateToBindPose();
    fire.ControlPoints = new List<GameObject> { owner };
    Apply();
    var initial = particles.Current[0].Position == start;
    var shift = new Vector3(12, 6, 1);
    owner.WorldPosition += shift;
    skin.SceneModel.Transform = owner.WorldTransform;
    skin.SceneModel.UpdateToBindPose();
    Apply();
    var moved = particles.Current[0];
    var distance = (moved.Position - start - (System.Numerics.Vector3)shift).Length();
    var inertiaError = (moved.PositionPrevious - prior - (System.Numerics.Vector3)shift).Length();
    fire.ControlPoints.Clear();
    Apply();
    owner.WorldPosition += shift;
    skin.SceneModel.Transform = owner.WorldTransform;
    skin.SceneModel.UpdateToBindPose();
    fire.ControlPoints.Add(owner);
    Apply();
    var detached = particles.Current[0].Position == moved.Position;
    fire.Stop();
    var glow = new GameObject(true,"Hitbox sampling").Components.Create<Deadlock.DeadlockParticleEffect>();
    glow.Particle = Deadlock.DeadlockParticleSystem.Load("mount://deadlock/particles/generic/powerup_spawner_gained_glow.vpcf");
    effect.GetMethod("Create",flags).Invoke(glow,null);
    var gain = (Deadlock.Particles.ParticleSystemSimulation)effect.GetField("simulation",flags).GetValue(glow);
    var init = (System.Collections.IEnumerable)gain.GetType().GetField("initializers",flags).GetValue(gain);
    var sample = init.Cast<object>().Single(x => x.GetType().Name=="CreateOnModel");
    var initialize = sample.GetType().GetMethod("Initialize",flags);
    var seed = new Deadlock.Particles.Particle {Position=start, PositionPrevious=prior, UniqueParticleId=3};
    Deadlock.Particles.Particle Emit() => (Deadlock.Particles.Particle)initialize.Invoke(sample,new object[]{seed,particles,gain.RenderState});
    bool unbound = Emit().Position==start;
    glow.ControlPoints.Add(owner);
    var spawned=Emit();
    var box=skin.Model.HitboxSet.All[3];
    bool attached=spawned.HitboxIndex==3 && spawned.Position!=start && spawned.Position==spawned.PositionPrevious &&
        skin.TryGetBoneTransform(box.Bone,out var pose) &&
        pose.PointToWorld((Vector3)spawned.HitboxOffsetPosition).Distance((Vector3)spawned.Position)<.01f;
    glow.Stop();
    return new { Passed = free && freeMotion && initial && distance < 0.01f && inertiaError < 0.01f && detached && unbound && attached, unbound,attached,
        live, free, freeMotion, initial, distance, inertiaError, detached, hitboxes = skin.Model.HitboxSet?.All.Count ?? 0 };
}
var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try { return CheckBoneLock(scene); }
finally { scene.Destroy(); }

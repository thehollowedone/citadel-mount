object CheckWax(Scene scene)
{
    using var scope = scene.Push();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    object Field(object o, string name) => o?.GetType().GetField(name, flags)?.GetValue(o);
    int Count(object o, string name) => (int)o.GetType().GetProperty(name, flags).GetValue(o);
    var probe = new GameObject(true, "Midtown wax check");
    try
    {
        var effect = probe.Components.Create<Deadlock.DeadlockParticleEffect>();
        effect.Particle = Deadlock.DeadlockParticleSystem.Load("particles/endgame/endgame_plate_drip.vpcf");
        typeof(Deadlock.DeadlockParticleEffect).GetMethod("Create", flags).Invoke(effect, Array.Empty<object>());
        var renderer = Field(effect, "renderer");
        var simulation = Field(effect, "simulation");
        if (renderer == null || simulation == null) return new { Ready = false, Stage = "root" };
        var children = (System.Collections.IEnumerable)Field(renderer, "childRenderers");
        var blob = children.Cast<object>()
            .SelectMany(child => ((System.Collections.IEnumerable)Field(child, "renderers")).Cast<object>())
            .SingleOrDefault(r => r.GetType().Name == "RenderBlobs");
        if (blob == null) return new { Ready = false, Stage = "wax renderer" };
        var surface = Field(blob, "_surface");
        var wax = Field(blob, "_wax") as Material;
        var update = simulation.GetType().GetMethod("Update", flags);
        var act = renderer.GetType().GetMethod("Act", flags);
        // Keep the listener outside the drip sound's 400-unit radius during the accelerated test.
        var camera = new System.Numerics.Vector3(512, 0, 64);
        simulation.GetType().GetMethod("SetCameraPosition", flags).Invoke(simulation, new object[] { camera });
        var peakVertices = 0;
        var peakTriangles = 0;
        var liveSteps = 0;
        var valid = true;
        var indices = (uint[])Field(surface, "Indices");
        var vertices = (Array)Field(surface, "Vertices");
        for (var step = 1; step <= 600; step++)
        {
            update.Invoke(simulation, new object[] { 1f / 60, step / 60f });
            act.Invoke(renderer, new object[] { camera, true });
            var count = Count(surface, "VertexCount");
            var size = Count(surface, "IndexCount");
            if (size == 0) continue;
            liveSteps++;
            valid &= size % 3 == 0 && size <= indices.Length && count <= vertices.Length;
            for (var i = 0; i < size; i++) valid &= indices[i] < count;
            peakVertices = Math.Max(peakVertices, count);
            peakTriangles = Math.Max(peakTriangles, size / 3);
        }
        var uploaded = Field(blob, "_vertices") != null && Field(blob, "_indices") != null;
        renderer.GetType().GetMethod("Hide", flags).Invoke(renderer, Array.Empty<object>());
        var hidden = Count(surface, "IndexCount") == 0;
        effect.Stop();
        var released = Field(blob, "_vertices") == null && Field(blob, "_indices") == null;
        return new {
            Ready = liveSteps > 0 && valid && uploaded && hidden && released,
            Shader = wax?.Shader?.ResourcePath, peakVertices, peakTriangles, liveSteps, valid, uploaded, hidden, released
        };
    }
    finally
    {
        probe.DestroyImmediate();
    }
}
var mounted = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mounted?.IsMounted != true || Editor.SceneEditorSession.Active?.Scene is not { } testScene)
    return new { Ready = false, Stage = "mount" };
return CheckWax(testScene);

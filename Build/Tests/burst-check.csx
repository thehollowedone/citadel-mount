var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var host = new GameObject(true, "Winter burst");
    host.WorldPosition = new Vector3(1000, -900, 400);
    var attach = typeof(Deadlock.DeadlockFireworks).GetMethod("Attach", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var rows = new List<object>();
    var curl = typeof(Deadlock.Particles.ParticleSystemSimulation).Assembly.GetType("Deadlock.Particles.Utils.Noise")
        .GetMethod("Curl3D").CreateDelegate<Func<System.Numerics.Vector3,System.Numerics.Vector3>>();
    bool passed = true;
    foreach (var name in new[] {"fish","flash"})
    {
        var path = $"particles/event/winter/fireworks_rocket_explode_{name}.vpcf";
        if (!(bool)attach.Invoke(null, new object[]{host,path,true})) return new {Ready=false,name};
        var effect = host.Components.GetAll<Deadlock.DeadlockParticleEffect>().Last();
        effect.GetType().GetMethod("Create",flags).Invoke(effect,null);
        var sim = (Deadlock.Particles.ParticleSystemSimulation)effect.GetType().GetField("simulation",flags).GetValue(effect);
        var seen = new HashSet<int>();
        int distinct=0, trails=0, aligned=0, visible=0;
        float distance=0;
        var last = new Dictionary<int,(System.Numerics.Vector3 position,System.Numerics.Vector3 step)>();
        int checkedSteps=0;
        float maxError=0, initialOffset=0, firstStep=0;
        for (int frame=1;frame<=120;frame++)
        {
            sim.Update(1f/60,frame/60f);
            var points = new HashSet<System.Numerics.Vector3>();
            int matches=0;
            for (int i=0;i<sim.Particles.Count;i++)
            {
                var p = sim.Particles.Current[i];
                seen.Add(p.UniqueParticleId);
                if (p.Alpha>0 && p.Radius>0 && p.Color.LengthSquared()>.01f) visible++;
                distance=Math.Max(distance,(p.Position-sim.MainControlPoint.Position).Length());
                if (name=="fish")
                {
                    // The local winter effect has no radial clamp. Predict the next 60 Hz
                    // step from the last two positions and the authored drag and curl field.
                    var step = p.Position-p.PositionPrevious;
                    if (last.TryGetValue(p.UniqueParticleId,out var prev))
                    {
                        var sample = prev.position*.04f + System.Numerics.Vector3.UnitZ*(.01f*sim.RenderState.Age);
                        var acceleration = curl(sample)*4000f - System.Numerics.Vector3.UnitZ*200f;
                        var expected = prev.position + (prev.step*MathF.Sqrt(.95f) + acceleration/3600f);
                        maxError=Math.Max(maxError,(p.Position-expected).Length());
                        checkedSteps++;
                    }
                    else
                    {
                        initialOffset=Math.Max(initialOffset,(p.PositionPrevious-sim.MainControlPoint.Position).Length());
                        firstStep=Math.Max(firstStep,step.Length());
                    }
                    last[p.UniqueParticleId]=(p.Position,step);
                }
                if (i>=sim.Children.Count) continue;
                var child=sim.Children[i];
                var point=child.RenderState.GetControlPoint(3).Position;
                if (child.Particles.Count>0 && (point-p.Position).Length()<.01f) matches++;
                points.Add(point);
            }
            distinct=Math.Max(distinct,points.Count);
            aligned=Math.Max(aligned,matches);
            trails=Math.Max(trails,sim.Children.Sum(child=>child.Particles.Count));
        }
        // Offset is at most 3 per axis. Initial speed is at most 800 per axis,
        // with a difference of two signed curl samples per axis on the first step.
        passed &= visible>0 && float.IsFinite(distance) && (name=="fish" ? seen.Count==8 && aligned==8 && distinct==8 &&
            distance>1 && initialOffset<=MathF.Sqrt(27)+.001f && firstStep<=MathF.Sqrt(3)*(800f/60+8200f/3600) &&
            checkedSteps>=8*58 && maxError<.001f && sim.Particles.Count==0 : seen.Count==1);
        rows.Add(new{name,spawned=seen.Count,visible,distinct,aligned,trails,distance,initialOffset,firstStep,checkedSteps,maxError});
    }
    return new {Ready=true,Passed=passed,rows};
}
finally {scene.Destroy();}

object Check(Scene scene)
{
    using var scope=scene.Push();
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
    var effect=new GameObject(true,"Death gradient").Components.Create<Deadlock.DeadlockParticleEffect>();
    effect.Particle=Deadlock.DeadlockParticleSystem.Load("mount://deadlock/particles/npc/neutral_trooper_death.vpcf");
    var type=typeof(Deadlock.DeadlockParticleEffect);
    type.GetMethod("Create",flags).Invoke(effect,null);
    var sim=(Deadlock.Particles.ParticleSystemSimulation)type.GetField("simulation",flags).GetValue(effect);
    var tags=new[]{"smoke","erode","ray","sparks","hot_flek"};
    var children=tags.Select(tag=>sim.Children.Single(c=>c.Name.Contains("death_"+tag))).ToArray();
    var samples=new int[tags.Length];
    var errors=new float[tags.Length];
    var colors=new HashSet<System.Numerics.Vector3>();
    for(int i=0;i<90;i++)
    {
        sim.Update(1f/60,i/60f);
        if(sim.Particles.Count!=1)continue;
        var rgb=sim.Particles.Current[0].Color;
        colors.Add(rgb);
        for(int j=0;j<children.Length;j++)
        {
            foreach(var p in children[j].Particles.Current)
            {
                samples[j]++;
                errors[j]=Math.Max(errors[j],(rgb-p.Color).Length());
            }
        }
    }
    var ops=(System.Collections.IEnumerable)sim.GetType().GetField("operators",flags).GetValue(children[0]);
    var op=ops.Cast<object>().Single(x=>x.GetType().Name=="InheritFromParentParticlesV2");
    var parent=children[0].Particles;
    parent.Clear();
    void Spawn(int ordinal)
    {
        int slot=parent.Add();
        parent.Current[slot]=new Deadlock.Particles.Particle{ParticleId=300+ordinal,UniqueParticleId=ordinal,Index=slot,Color=System.Numerics.Vector3.UnitX};
    }
    Spawn(0);Spawn(1);Spawn(2);
    var state=new Deadlock.Particles.ParticleSystemState(children[0].RenderState);
    var probe=new Deadlock.Particles.ParticleCollection(new Deadlock.Particles.Particle(),1);
    probe.Add();
    probe.Current[0]=new Deadlock.Particles.Particle{ParentParticleIndex=1,ParentParticleId=301,Color=System.Numerics.Vector3.Zero};
    void Apply(float strength)=>op.GetType().GetMethod("Operate",flags).Invoke(op,new object[]{probe,1f/60,state,strength});
    parent.Current[0].Kill();
    parent.PruneExpired();
    parent.Current[0].Color=System.Numerics.Vector3.UnitY;
    Apply(.5f);
    bool compact=probe.Current[0].ParentParticleIndex==0 && probe.Current[0].Color==System.Numerics.Vector3.UnitY*.5f;
    parent.Current[0].Kill();
    parent.PruneExpired();
    Apply(1);
    bool detached=probe.Current[0].Color==System.Numerics.Vector3.UnitY*.5f;
    parent.Clear();
    Apply(1);
    detached &= probe.Current[0].Color==System.Numerics.Vector3.UnitY*.5f;
    effect.Stop();
    return new{Ready=true,Passed=compact && detached && colors.Count>4 && samples.All(n=>n>0) && errors.All(x=>x<.0001f),compact,detached,tags,samples,errors,colors=colors.Count};
}
var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try{return Check(scene);}
finally{scene.Destroy();}

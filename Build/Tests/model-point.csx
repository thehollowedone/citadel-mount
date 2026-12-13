var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
    object Field(object o,string key)=>o.GetType().GetField(key,flags).GetValue(o);
    var source=new GameObject(true,"Model CP");
    source.WorldPosition=new Vector3(200,100,40);
    var anchor=new GameObject(true,"Moving anchor");
    anchor.WorldPosition=new Vector3(320,100,40);
    var fx=source.Components.Create<Deadlock.DeadlockParticleEffect>();
    fx.ControlPoints=new List<GameObject>{source,null,anchor};
    fx.Particle=Deadlock.DeadlockParticleSystem.Load("mount://deadlock/particles/abilities/ratking/ratking_nibble_debuff_model.vpcf");
    for(int i=0;i<5;i++)scene.GameTick(1f/60);
    var sim=(Deadlock.Particles.ParticleSystemSimulation)Field(fx,"simulation");
    var glow=sim.Children.Single(c=>c.Name.Contains("debuff_model_glow"));
    var models=((System.Collections.IEnumerable)Field(Field(fx,"renderer"),"renderers")).Cast<object>().FirstOrDefault();
    if(models==null)return new{Ready=true,Passed=false,reason="no renderer"};
    var pools=(List<SceneModel>[])Field(models,"_instances");
    var body=pools.SelectMany(x=>x).FirstOrDefault();
    var model=((Model[])models.GetType().GetFields(flags).Single(f=>f.FieldType==typeof(Model[])).GetValue(models))[0];
    var start=glow.Particles.Current.ToArray();
    var pos=body?.Transform.Position??Vector3.Zero;
    anchor.WorldPosition+=new Vector3(12,5,1);
    for(int i=0;i<3;i++)scene.GameTick(1f/60);
    var end=glow.Particles.Current.ToArray();
    var root=sim.Particles.Current.ToArray();
    var cp=sim.GetControlPoint(7).Position;
    var after=body.Transform.Position;
    var count=pools.Sum(x=>x.Count);
    var point=glow.GetControlPoint(7);
    object Binding()=>point.GetType().GetProperty("BoundModel",flags).GetValue(point);
    bool bound=Binding()!=null && point.Position==cp && ((Vector3)cp).Distance(after)<.001f;
    bool offset=root.Length==1 && Math.Abs(((Vector3)root[0].Position).Distance(after)-8)<.001f;
    var move=new Vector3(12,5,1);
    bool moved=(after-pos).Distance(move)<.01f && start.Length>0 && start.Length==end.Length &&
        end.All(p=>start.Any(q=>q.ParticleId==p.ParticleId && ((Vector3)(p.Position-q.Position)).Distance(move)<6));
    var errors=end.Select(p=>{
        var box=model.HitboxSet.All[p.HitboxIndex];
        var pose=body.GetBoneWorldTransform(box.Bone.Index);
        return pose.PointToWorld((Vector3)p.HitboxOffsetPosition).Distance((Vector3)p.Position);
    }).ToArray();
    bool attached=errors.Length>0 && errors.All(x=>x<.05f);
    fx.Stop();
    bool released=Binding()==null && !body.IsValid() && pools.All(pool=>pool.Count==0);
    return new{Ready=true,Passed=bound && moved && offset && attached && released,bound,moved,offset,attached,released,errors,
        bodies=root.Length,models=count,bones=model.Bones.AllBones.Count,boxes=model.HitboxSet?.All.Count,
        before=pos.ToString(),after=after.ToString(),cp=cp.ToString(),
        root=root.Select(x=>x.Position.ToString()),start=start.Select(p=>p.Position.ToString()).Take(4),end=end.Select(p=>p.Position.ToString()).Take(4)};
}
finally{scene.Destroy();}

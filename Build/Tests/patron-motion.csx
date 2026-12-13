var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Base motion").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(5);
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
    var patrons=targets.Where(t=>t.PhaseTwoHealth>0).ToArray();
    var outdoor=scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().Any(x=>x.Outdoor && x.Active);
    var terminals=scene.GetAllComponents<Deadlock.DeadlockEntity>().Where(x=>x.Classname=="citadel_hero_release_vote_terminal").ToArray();
    var inert=terminals.All(t=>!t.GetComponent<Collider>().IsValid() && !t.GetComponent<ModelRenderer>().IsValid());
    var bases=targets.Where(t=>t.ObjectiveAmbient.IsValid()).Select(t=>new{
        name=t.Body.Model.Name,model=t.ObjectiveAmbient.GetComponent<ModelRenderer>()?.Model.Name,
        effects=t.ObjectiveAmbient.Components.GetAll<Deadlock.DeadlockParticleEffect>().Select(f=>new{f.IsPlaying,points=f.ControlPoints.Select(c=>c.WorldPosition.ToString()).ToArray()}).ToArray()
    }).ToArray();
    var shrines=targets.Where(t=>t.GetComponent<Deadlock.DeadlockEntity>().Classname=="destroyable_building" &&
        t.GetComponent<Deadlock.DeadlockEntity>().Get("teamnumber")=="3").ToArray();
    var bodies=patrons.Concat(shrines).ToArray();
    string[] Pose(Deadlock.DeadlockPracticeTarget target)
    {
        if(target.Body is not SkinnedModelRenderer skin)return Array.Empty<string>();
        return skin.Model.Bones.AllBones.Select(b=>skin.TryGetBoneTransform(b.Name,out var t)?t.Position+" "+t.Rotation:"").ToArray();
    }
    var idle=bodies.Select(Pose).ToArray();
    Tick(13);
    int Changed(string[] a,string[] b)=>a.Zip(b).Count(p=>p.First!=p.Second);
    var moved=bodies.Select((t,i)=>Changed(idle[i],Pose(t))).ToArray();
    foreach(var t in patrons)((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=t.GameObject,Damage=t.Capacity,Position=t.WorldPosition});
    Tick(2);
    string ActionId(Deadlock.DeadlockPracticeTarget t)=>t.GetComponent<Deadlock.DeadlockAnimator>()?.GetId("base_action");
    var transition=patrons.Select(ActionId).ToArray();
    var coreSizes=patrons.Select(t=>t.Hull.LocalBounds.ToString()).ToArray();
    var off=patrons.All(t=>!t.ObjectiveAmbient.Enabled);
    for(int i=0;i<300 && patrons.Any(t=>ActionId(t)=="transition_to_phase_2");i++)Tick(1);
    Tick(15);
    var core=patrons.Select(Pose).ToArray();
    Tick(13);
    var rows=new List<object>();
    bool ok=patrons.Length==2 && shrines.Length==2;
    for(int i=0;i<bodies.Length;i++)
    {
        var t=bodies[i];
        var skin=t.Body as SkinnedModelRenderer;
        var graph=t.GetComponent<Deadlock.DeadlockAnimator>();
        int phaseMotion=i<patrons.Length?Changed(core[i],Pose(t)):0;
        string action=ActionId(t);
        string clip=skin.IsValid()?skin.Sequence.Name:"";
        var valid=moved[i]>0 && (i<patrons.Length?
            graph.IsValid() && graph.IsPlaying && transition[i]=="transition_to_phase_2" && action=="phase_2_idle" && phaseMotion>0:
            clip=="idle" && skin.Sequence.Looping && skin.Sequence.Duration>0);
        rows.Add(new{t.Body.Model.Name,bones=idle[i].Length,motion=moved[i],action,clip,phaseMotion,valid});
        ok &= valid;
    }
    foreach(var t in patrons)
    {
        t.ResetDelay=1;
        ((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=t.GameObject,Damage=t.TotalHealth,Position=t.WorldPosition});
    }
    Tick(36);
    bool reset=patrons.All(t=>!t.PhaseTwo && ActionId(t)=="idle" && t.Body.Enabled);
    ok &= off && outdoor && inert && terminals.Length==2 && bases.Length==6 && bases.Count(b=>b.model!=null)==2 &&
        bases.SelectMany(b=>b.effects).Count(f=>f.IsPlaying)==10 && patrons.All(t=>t.ObjectiveAmbient.Enabled);
    return new{Ready=true,Passed=ok && reset,rows,transition,reset,outdoor,inert,votes=terminals.Length,bases,coreSizes,off};
}
finally{scene.Destroy();}

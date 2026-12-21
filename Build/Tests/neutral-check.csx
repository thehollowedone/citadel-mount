var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true) return new {Ready=false};
var failures=new List<string>();
// Standalone MSBuild packages need explicit scene subscriber interfaces.
var declared=System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
foreach(var component in typeof(Deadlock.DeadlockMap).Assembly.GetTypes().Where(t=>typeof(Component).IsAssignableFrom(t)))
{
    foreach(var (method,marker) in new[]{
        ("OnUpdate",typeof(Sandbox.Internal.IUpdateSubscriber)),
        ("OnFixedUpdate",typeof(Sandbox.Internal.IFixedUpdateSubscriber)),
        ("OnPreRender",typeof(Sandbox.Internal.IPreRenderSubscriber))})
        if(component.GetMethod(method,declared)!=null && !marker.IsAssignableFrom(component))
            failures.Add(component.Name+" missing "+marker.Name);
}
var results=new List<object>();
foreach(var slug in new[]{"neutral_plant_weak","neutral_library_normal","neutral_underground_normal","neutral_plant_normal","neutral_drain_creature_normal","neutral_specimen_normal","neutral_barrel_01_normal","neutral_lantern_normal"})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Scale=new Vector3(6000,6000,32);
        floor.Center=Vector3.Down*16;
        GameObject Spawn(string id, float x)
        {
            var prefab=PrefabFile.Load("mount://citadel/entities/npcs/"+id+".prefab");
            var obj=GameObject.Clone(prefab,new CloneConfig {Transform=new Transform(new Vector3(x,0,1)),StartEnabled=false});
            if(obj.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true) is {} dummy)
            {
                dummy.WeaponChoices=[];
                dummy.IdleBehaviour=Sandbox.Npcs.BaseCombatNpc.IdleBehaviours.HoldPost;
                dummy.Health=dummy.MaxHealth=2000;
            }
            obj.NetworkSpawn(true,null);
            return obj;
        }
        void Tick(int n){for(int i=0;i<n;i++) scene.GameTick(1f/60);}
        var unit=Spawn(slug,0).GetComponent<Deadlock.MountedPlantNpc>();
        var p=unit.Profile;
        bool moving=slug is "neutral_plant_weak" or "neutral_library_normal";
        p.Chance=moving?0:1;
        var other=Spawn("trooper",moving?700:95).GetComponent<Sandbox.Npcs.BaseCombatNpc>();
        Tick(2);
        var hp=other.Health;
        var initial=unit.Health;
        var start=unit.WorldPosition;
        var blocker=new GameObject(true,"Barrier").Components.Create<BoxCollider>();
        blocker.Static=true;
        blocker.Scale=new Vector3(6,600,440);
        blocker.Center=new Vector3(moving?350:50,0,200);
        Tick(120);
        if(other.Health!=hp) failures.Add(slug+" through wall");
        blocker.Enabled=false;
        Tick(330);
        var dist=unit.IsValid()?start.Distance(unit.WorldPosition):0;
        if(slug=="neutral_specimen_normal")
        {
            var before=other.Health;
            ((Component.IDamageable)unit).OnDamage(new DamageInfo{Attacker=other.GameObject,Damage=5000,Position=unit.WorldPosition});
            Tick(6);
            if(Math.Abs(before-other.Health-p.Power)>1) failures.Add(slug+" death effect");
        }
        if(slug=="neutral_barrel_01_normal" && unit.IsValid()) failures.Add("fuse");
        if(moving && (dist<40 || dist>p.Tether+2)) failures.Add(slug+" tether");
        var loss=hp-other.Health;
        if(slug=="neutral_lantern_normal" && (p.VolleySize!=3 || loss>p.VolleySize*p.Power+12*p.Damage)) failures.Add("volley limit");
        if(moving && p.OnlyMelee ? loss>0 : loss<=0) failures.Add(slug+" range");
        if(!moving && (string.IsNullOrEmpty(p.Ability) || (p.Dps<=0 && p.Power<=0) || loss<Math.Max(p.Dps,p.Power)*.8f)) failures.Add(slug+" special");
        other.WorldPosition=new Vector3(2500,0,1);
        Tick(240);
        var reset=unit.IsValid()?start.Distance(unit.WorldPosition):0;
        if(reset>4) failures.Add(slug+" reset");
        results.Add(new {slug,p.Key,initial,p.Ability,p.Power,p.Dps,p.Damage,p.Speed,p.Tether,p.OnlyMelee,p.NoMelee,loss,dist,reset});
    }
    catch(Exception ex){failures.Add(slug+" "+ex.Message);}
    finally{scene.Destroy();}
}
return new {Ready=true,Passed=failures.Count==0,failures,results};

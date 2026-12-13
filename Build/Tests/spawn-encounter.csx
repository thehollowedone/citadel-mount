var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted!=true) return new { Ready=false };
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(3000,3000,32);
    floor.Center=Vector3.Down*16;
    Sandbox.Npcs.BaseCombatNpc Add(string name, float x, float yaw)
    {
        var prefab=PrefabFile.Load("mount://deadlock/entities/npcs/"+name+".prefab");
        var go=GameObject.Clone(prefab,new CloneConfig {Transform=new Transform(new Vector3(x,0,1),Rotation.FromYaw(yaw)),StartEnabled=false});
        go.NetworkSpawn(true,null);
        return go.GetComponent<Sandbox.Npcs.BaseCombatNpc>();
    }
    var a=Add("trooper_ally",-120,0) as Deadlock.MountedLaneTrooper;
    var b=Add("heavy_trooper",120,180) as Deadlock.MountedLaneTrooper;
    if (!a.IsValid() || !b.IsValid()) return new { Ready=false, Error="Missing trooper role" };
    bool Stats(Deadlock.MountedLaneTrooper unit, float hp, float walk, float reach, float charge)
    {
        var nav=unit.GetComponent<Sandbox.Npcs.Layers.NavigationLayer>();
        var senses=unit.GetComponent<Sandbox.Npcs.Layers.SensesLayer>();
        return unit.MaxHealth==hp && unit.Health==hp && nav.WalkSpeed==walk && nav.RunSpeed==512 &&
            nav.TurnSpeed==540 && senses.SightRange==1600 && unit.CloseDistance==reach &&
            unit.ChargeRange==charge && unit.GetComponent<Deadlock.MountedTrooperAnimator>().MarchSpeed==walk;
    }
    bool stats=Stats(a,300,248,100,0) && Stats(b,400,320,120,1000) &&
        a.ContactDamage==50 && b.ContactDamage==80 && a.ContactTime==.5f && b.ContactTime==.4f &&
        a.RecoveryTime > b.RecoveryTime && a.ReactionTimeAlert.x > b.ReactionTimeAlert.x;
    var timeline=new List<object>();
    object Read(Sandbox.Npcs.BaseCombatNpc n) => !n.IsValid() ? null : new {n.Health, pos=n.WorldPosition.ToString(),clip=n.Renderer.Sequence.Name,
        items=n.GetComponentsInChildren<BaseCombatWeapon>(true).Select(x=>new{x.DisplayName,x.IsHeld,x.IsActive,world=x.WorldModel?.WorldPosition.ToString()}).ToArray()};
    bool bothHurt=false, closed=false, finished=false;
    for(int f=0;f<1800;f++)
    {
        scene.GameTick(1f/60);
        if (f%60==0 || !a.IsValid() || !b.IsValid()) timeline.Add(new {f,ally=Read(a),foe=Read(b)});
        if(!a.IsValid() || !b.IsValid()) {finished=true;break;}
        bothHurt |= a.Health<300 && b.Health<400;
        closed |= b.WorldPosition.x < 90;
    }
    return new{Ready=true,Passed=stats && bothHurt && closed && finished,stats,bothHurt,closed,finished,Timeline=timeline};
}
finally {scene.Destroy();}

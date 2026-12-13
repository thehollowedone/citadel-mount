var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var root=new GameObject(false,"Respawn test");
    var respawn=root.Components.Create<Deadlock.DeadlockBreakableRespawn>();
    respawn.Delay=4;
    var target=new GameObject(root,true,"Breakable");
    var prop=Deadlock.DeadlockBreakableRespawn.AddStaticProp(target,Model.Load("mount://deadlock/models/items/item_crate.vmdl"),Color.White,null);
    root.Enabled=true;
    void Step(int n){for(int f=0;f<n;f++)scene.GameTick(1f/60);}
    int Count()=>root.GetComponentsInChildren<Prop>().Count();
    Step(3);
    var before=Count();
    ((Component.IDamageable)prop).OnDamage(new DamageInfo{Damage=2f,Attacker=root});
    Step(5);
    var immediately=Count();
    Step(224);
    var early=Count();
    Step(30);
    var restored=Count();
    Step(260);
    return new{scene.IsEditor,Networking.IsHost,respawn.Active,before,immediately,early,restored,final=Count()};
}
finally{scene.Destroy();}

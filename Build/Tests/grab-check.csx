var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false };
var scene = new Scene();
try
{
    using var scope=scene.Push();
    void Tick(int frames){for(int i=0;i<frames;i++) scene.GameTick(1f/60);}
    var map = new GameObject(true,"Grab test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    Tick(15);
    var ball=scene.GetAllComponents<Deadlock.DeadlockPracticeBall>().Single();
    var original=ball.WorldPosition;
    var aim=new Transform(original-Vector3.Forward*100,Rotation.Identity);
    var prefab=PrefabFile.Load("weapons/physgun/physgun.prefab");
    var tool=GameObject.Clone(prefab,new CloneConfig{Transform=aim,StartEnabled=true});
    // Keep the unowned tool at the simulated hand position. Only the ball should fall.
    tool.GetComponent<Rigidbody>().MotionEnabled=false;
    var gun=tool.GetComponentsInChildren<Component>(true).Single(c=>c.GetType().Name=="Physgun");
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var type=gun.GetType();
    var mountedAim=type.GetProperty("MountedAim",flags);
    mountedAim.SetValue(gun,aim);
    var state=type.GetMethod("FindGrabbedBody",flags).Invoke(gun,new object[]{aim,false});
    var target=state.GetType().GetProperty("GameObject");
    bool found=target.GetValue(state) as GameObject == ball.GameObject;
    type.GetProperty("_stateHovered").SetValue(gun,state);
    type.GetMethod("GrabHovered",flags).Invoke(gun,null);
    var active=type.GetProperty("_state");
    bool Holding()=>target.GetValue(active.GetValue(gun)) as GameObject == ball.GameObject &&
        (bool)state.GetType().GetProperty("Active").GetValue(active.GetValue(gun));
    bool selected=Holding();
    tool.WorldPosition+=Vector3.Up*70+Vector3.Forward*64;
    mountedAim.SetValue(gun,new Transform(tool.WorldPosition,Rotation.Identity));
    Tick(510);
    var lift=ball.WorldPosition.z-original.z;
    var held=ball.WorldPosition;
    ball.ReturnHome();
    bool guarded=Holding() && ball.WorldPosition.Distance(held)<.1f && ball.Streak==0;
    tool.Enabled=false;
    Tick(10);
    bool drops=ball.Speed.z<0;
    Tick(240);
    var travel=(ball.WorldPosition-original).WithZ(0).Length;
    bool persisted=travel>30 && ball.WorldPosition.z<held.z-30;
    tool.DestroyImmediate();
    // An enabled loader would load the map again on the next tick.
    map.Enabled=false;
    Tick(2);
    bool unloaded=!scene.GetAllComponents<Deadlock.DeadlockPracticeBall>().Any();
    return new{Ready=true,Passed=found && selected && lift>30 && guarded && drops && persisted && unloaded,found,selected,lift,guarded,drops,persisted,travel,unloaded,held=held.ToString()};
}
finally {scene.Destroy();}

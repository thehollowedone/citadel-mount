var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Companion test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Step(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    Step(10);
    var cat=scene.GetAllComponents<Deadlock.DeadlockHideoutCat>().SingleOrDefault();
    if (!cat.IsValid() || !cat.Skin.IsValid()) return new {Ready=false,error="No mounted companion"};
    var skin=cat.Skin;
    var start=skin.WorldPosition;
    bool awake=skin.Active && skin.Sequence.Name=="sitting_pose" && skin.Sequence.Duration>0 &&
        skin.WorldScale.Distance(Vector3.One*.6f)<.001f && cat.StartDistance==350 && cat.EndDistance==450 &&
        cat.Ball.IsValid() && skin.GetComponent<Deadlock.DeadlockParticleEffect>().IsValid();
    var rigid=cat.Ball.GetComponent<Rigidbody>();
    rigid.Gravity=false;
    rigid.Velocity=Vector3.Up*120;
    Step(6);
    bool chased=cat.Chasing && start.Distance(skin.WorldPosition)>1 && skin.Sequence.Name=="cat_run_n_faster" &&
        skin.Sequence.Duration>0 && rigid.MotionEnabled;
    var at=skin.WorldPosition;
    cat.Ball.WorldPosition+=Vector3.Up*600;
    Step(3);
    bool released=!cat.Chasing;
    var privateFlags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    typeof(Deadlock.DeadlockHideoutCat).GetField("life",privateFlags).SetValue(cat,.001f);
    Step(2);
    bool gone=!skin.Active;
    cat.Respawn=.1f;
    typeof(Deadlock.DeadlockHideoutCat).GetField("retry",privateFlags).SetValue(cat,.05f);
    Step(10);
    bool back=skin.Active && skin.Sequence.Name=="sitting_pose";
    map.GameObject.Destroy();
    Step(2);
    bool clean=!cat.IsValid() && !skin.IsValid();
    return new {Ready=true,Passed=awake&&chased&&released&&gone&&back&&clean,awake,chased,released,gone,back,clean,
        start=start.ToString(),at=at.ToString()};
}
finally{scene.Destroy();}

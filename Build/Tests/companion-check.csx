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
    var tail=skin.Model.Bones.AllBones.Where(b=>b.Name.Contains("tail",StringComparison.OrdinalIgnoreCase)).ToArray();
    var clearance=new Dictionary<string,float>();
    var render=cat.GetType().GetMethod("OnPreRender",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    void MeasureTail(){
        // GameTick alone doesn't schedule a camera render.
        render.Invoke(cat,null);
        foreach(var bone in tail){
            var pose=skin.SceneModel.GetBoneWorldTransform(bone.Index);
            var floor=scene.Trace.Ray(pose.Position+Vector3.Up*8,pose.Position+Vector3.Down*32)
                .WithTag("dlterrain").WithoutTags("trigger").Run();
            if(!floor.Hit||floor.StartedSolid||floor.Normal.z<.65f)continue;
            var key=skin.Sequence.Name;
            float height=pose.Position.z-floor.EndPosition.z;
            if(!clearance.TryGetValue(key,out var prior)||height<prior)clearance[key]=height;
        }
    }
    for(int i=0;i<60;i++){Step(2);MeasureTail();}
    var start=skin.WorldPosition;
    bool awake=skin.Active && skin.Sequence.Name=="sitting_pose" && skin.Sequence.Duration>0 &&
        skin.WorldScale.Distance(Vector3.One*.6f)<.001f && cat.StartDistance==350 && cat.EndDistance==450 &&
        cat.Ball.IsValid() && skin.GetComponent<Deadlock.DeadlockParticleEffect>().IsValid();
    var rigid=cat.Ball.GetComponent<Rigidbody>();
    rigid.Gravity=false;
    rigid.Velocity=Vector3.Up*120;
    for(int i=0;i<6;i++){Step(1);MeasureTail();}
    bool chased=cat.Chasing && start.Distance(skin.WorldPosition)>1 && skin.Sequence.Name=="cat_run_n_faster" &&
        skin.Sequence.Duration>0 && rigid.MotionEnabled;
    var at=skin.WorldPosition;
    cat.Ball.WorldPosition+=Vector3.Up*600;
    Step(3);
    bool released=!cat.Chasing && skin.WorldPosition.Distance(at)<.01f && skin.Sequence.Name=="sitting_pose";
    cat.Ball.WorldPosition=at+Vector3.Forward*100;
    rigid.Velocity=Vector3.Up*120;
    Step(2);
    bool resumed=cat.Chasing;
    rigid.Velocity=Vector3.Zero;
    Step(2);
    released &= resumed && !cat.Chasing && skin.Sequence.Name=="sitting_pose";
    var privateFlags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    typeof(Deadlock.DeadlockHideoutCat).GetField("life",privateFlags).SetValue(cat,.001f);
    Step(2);
    bool gone=!skin.Active;
    cat.Respawn=.1f;
    typeof(Deadlock.DeadlockHideoutCat).GetField("retry",privateFlags).SetValue(cat,.05f);
    Step(10);
    bool back=skin.Active && skin.Sequence.Name=="sitting_pose";
    var ball=cat.Ball;
    cat.Ball=null;
    Step(2);
    bool detached=!cat.Chasing && !skin.Active && !cat.GameObject.Children.Any(c=>c.Name=="Companion sparkle");
    cat.Ball=ball;
    Step(10);
    bool rebound=skin.Active && skin.Sequence.Name=="sitting_pose";
    map.GameObject.Destroy();
    Step(2);
    bool clean=!cat.IsValid() && !skin.IsValid();
    bool above=clearance.TryGetValue("sitting_pose",out float seated)&&seated>0 && clearance.TryGetValue("cat_run_n_faster",out float running)&&running>0;
    return new {Ready=true,Passed=above&&awake&&chased&&released&&gone&&back&&detached&&rebound&&clean,above,awake,chased,released,gone,back,detached,rebound,clean,
        tail=tail.Select(b=>b.Name).ToArray(),clearance,start=start.ToString(),at=at.ToString()};
}
finally{scene.Destroy();}

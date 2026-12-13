var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false };
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Dial").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    await map.LoadMapAsync();
    scene.GameTick(1f/60);
    var clock=scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().SingleOrDefault();
    if (clock == null) return new { Ready=true, Passed=false, Error="missing clock" };
    var animator=clock.Animator;
    var skin=animator.Renderer;
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    void Set(int h,int m)
    {
        clock.GetType().GetMethod("SetTime",flags).Invoke(clock,new object[]{new System.DateTime(2026,1,1,h,m,0)});
        scene.GameTick(1f/60);
    }
    int Pending()=>(int)clock.GetType().GetField("strikes",flags).GetValue(clock);
    string Pose(string name)=>skin.TryGetBoneTransform(name,out var t)?t.Rotation.ToString():"";
    Set(3,0);
    var hour=Pose("hourhand");
    var minute=Pose("minutehand");
    Set(6,0);
    var six=Pose("hourhand");
    var zero=Pose("minutehand");
    var separate=hour!="" && minute!="" && hour!=Pose("hourhand") && minute==Pose("minutehand") && Pending()==0;
    Set(6,15);
    var quarter=minute!=Pose("minutehand") && animator.GetFloat("hour")==6.25f;
    Set(11,59);
    Set(12,0);
    Set(12,0);
    var noon=Pending();
    bool glow=clock.GameObject.Children.Any(x=>x.Name=="Clock glow");
    bool audio=new[]{clock.MinuteChime,clock.HourChime,clock.StartChime}.All(x=>x?.Tracks?.Length>0);
    var playing=animator.IsPlaying;
    clock.Enabled=false;
    scene.GameTick(1f/60);
    bool cleanup=Pending()==0 && !clock.GameObject.Children.Any(x=>x.IsValid() && x.Name=="Clock glow");
    return new {Ready=true, Passed=playing && audio && separate && quarter && noon==12 && glow && cleanup,
        playing,audio,separate,quarter,noon,glow,cleanup,hour,minute,six,zero,skin.Model.Name};
}
finally { scene.Destroy(); }

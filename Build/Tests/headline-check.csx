var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Newsstand").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    var trigger=scene.GetAllComponents<Deadlock.DeadlockMapTrigger>().SingleOrDefault(t=>t.Talker.IsValid());
    if(trigger==null)return new{Ready=true,Passed=false,reason="missing station"};
    bool metadata=trigger.Wait==1 && trigger.Headlines.Length>1 &&
        trigger.Headlines.All(s=>s.Tracks.Length>0 && s.Tracks.All(p=>p.StartsWith("mount://deadlock/sounds/vo/newscaster/newscaster_headline_") && SoundFile.Load(p) is {IsValid:true}));
    void Tick(){for(int i=0;i<6;i++)scene.GameTick(1f/60);}
    Tick();
    bool quiet=!trigger.Speaking && !trigger.Inside;
    var visitor=new GameObject(false,"Visitor");
    visitor.WorldPosition=trigger.WorldTransform.PointToWorld(trigger.Volume.LocalBounds.Center);
    visitor.Components.Create<BoxCollider>().Scale=new Vector3(16,16,30);
    visitor.Components.Create<Rigidbody>().Gravity=false;
    visitor.Enabled=true;
    Tick();
    bool ignored=!trigger.Speaking && !trigger.Inside;
    visitor.Tags.Add("player");
    Tick();
    bool spoke=trigger.Speaking && trigger.Inside;
    var field=trigger.GetType().GetField("voice",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    var line=(SoundHandle)field.GetValue(trigger);
    Tick();
    bool once=line!=null && field.GetValue(trigger)==line;
    trigger.Enabled=false;
    for(int i=0;i<20 && line is { IsPlaying:true, IsStopped:false };i++)await System.Threading.Tasks.Task.Delay(50);
    bool clean=!trigger.Inside && !trigger.Speaking && line!=null && (!line.IsPlaying || line.IsStopped);
    return new{Ready=true,Passed=metadata && quiet && ignored && spoke && once && clean,metadata,count=trigger.Headlines.Length,quiet,ignored,spoke,once,clean};
}
finally{scene.Destroy();}

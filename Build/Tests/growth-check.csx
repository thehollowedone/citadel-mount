var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Growth test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";map.SpawnHero="";map.LoadMap();
    void Tick(int frames){for(int i=0;i<frames;i++)scene.GameTick(1f/30);}
    Tick(3);
    var errors=new List<string>();
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
    var patrons=targets.Where(t=>t.GrowthPerMinute>0).ToArray();
    if(patrons.Length!=2)errors.Add("targets carrying growth: "+patrons.Length);
    foreach(var patron in patrons)
        if(patron.GrowthPerMinute!=250 || patron.GrowthStartMinute!=20 ||
            patron.PhaseTwoGrowthPerMinute!=450 || patron.PhaseTwoGrowthStartMinute!=1)
            errors.Add($"tier3 growth {patron.GrowthPerMinute}/{patron.GrowthStartMinute} and {patron.PhaseTwoGrowthPerMinute}/{patron.PhaseTwoGrowthStartMinute}");
    if(targets.Any(t=>t.GrowthPerMinute>0 && t.PhaseTwoHealth<=0))
        errors.Add("growth on a target that has no phase two");
    var capped=targets.Where(t=>t.GrowthPerMinute<0 || t.GrowthPerMinute>100000 || t.GrowthStartMinute is <0 or >600).ToArray();
    if(capped.Length>0)errors.Add("unbounded growth fields on "+capped.Length+" targets");
    float Grow(float basis,int minute,float perMinute,int start)=>Deadlock.DeadlockObjectiveGrowth.Health(basis,minute,perMinute,start);
    var rows=new (string Name,float Got,float Want)[]
    {
        ("before the start minute",Grow(1000,19,250,20),1000),
        ("at the start minute",Grow(1000,20,250,20),1000),
        ("one minute past",Grow(1000,21,250,20),1250),
        ("ten minutes past",Grow(1000,30,250,20),3500),
        ("no rate",Grow(1000,30,0,20),1000),
        ("phase two",Grow(12000,30,450,1),25050),
        ("negative minute",Grow(1000,-5,250,0),1000)
    };
    foreach(var row in rows)
        if(Math.Abs(row.Got-row.Want)>.01f)errors.Add($"{row.Name}: {row.Got} not {row.Want}");
    var routeList=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().ToArray();
    if(routeList.Length!=1)errors.Add("routes components: "+routeList.Length);
    var routes=routeList.FirstOrDefault();
    if(routes is null)return new{Ready=true,Passed=false,errors,targets=targets.Length,patrons=patrons.Length};
    if(Deadlock.DeadlockObjectiveGrowth.Minute(routes)!=0)errors.Add("minute before the round is live");
    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var look=flags|System.Reflection.BindingFlags.Public;
    void Set(string name,object value)=>routes.GetType().GetProperty(name,look)
        ?.GetSetMethod(true)?.Invoke(routes,new[]{value});
    Set("RoundLive",true);
    Set("RoundSeconds",25*60);
    if(Deadlock.DeadlockObjectiveGrowth.Minute(routes)!=25)errors.Add("minute while live");
    var patronTwo=patrons.FirstOrDefault();
    if(patronTwo is not null)
    {
        float basis=patronTwo.Capacity;
        float secondBasis=patronTwo.PhaseTwoHealth;
        // The tick is host-only and a test scene has no networking host, so drive the growth step itself.
        var stepGrow=patronTwo.GetType().GetMethod("Grow",look);
        void StepGrow()=>stepGrow.Invoke(patronTwo,null);
        StepGrow();
        float want=basis+(25-patronTwo.GrowthStartMinute)*patronTwo.GrowthPerMinute;
        if(Math.Abs(patronTwo.Capacity-want)>.01f)errors.Add($"live capacity {patronTwo.Capacity} not {want}");
        float secondWant=secondBasis+(25-patronTwo.PhaseTwoGrowthStartMinute)*patronTwo.PhaseTwoGrowthPerMinute;
        if(Math.Abs(patronTwo.PhaseTwoHealth-secondWant)>.01f)
            errors.Add($"phase two {patronTwo.PhaseTwoHealth} not {secondWant}");
        Set("RoundSeconds",26*60);
        StepGrow();
        float next=basis+(26-patronTwo.GrowthStartMinute)*patronTwo.GrowthPerMinute;
        if(Math.Abs(patronTwo.Capacity-next)>.01f)errors.Add($"capacity did not follow the minute: {patronTwo.Capacity} not {next}");
        Set("Winner",2);
        StepGrow();
        if(Math.Abs(patronTwo.Capacity-next)>.01f)errors.Add("growth ran after a winner");
    }
    return new{Ready=true,Passed=errors.Count==0,errors,patrons=patrons.Length,
        GrowthPerMinute=patronTwo?.GrowthPerMinute,GrowthStartMinute=patronTwo?.GrowthStartMinute};
}
finally{scene.Destroy();}

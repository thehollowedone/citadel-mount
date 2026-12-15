var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var journeys=new List<object>();
bool passed=true;
foreach(bool swap in new[]{false,true})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var map=new GameObject(true,"Escort routes").Components.Create<Deadlock.DeadlockMap>();
        map.MapName="dl_midtown";map.SpawnHero="";map.LoadMap();
        void Tick()=>scene.GameTick(1f/30);
        Tick();Tick();
        scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Enabled=false;
        var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
        var objectives=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where(t=>t.DefendsArea).ToArray();
        var points=scene.GetAllComponents<Deadlock.DeadlockCapturePoint>().OrderBy(p=>p.WorldPosition.x).ToArray();
        var pawns=new List<GameObject>();
        foreach(var point in points)
        {
            var pawn=new GameObject(false,"Support");
            pawn.WorldPosition=point.Volume.WorldTransform.PointToWorld(point.Volume.Model.PhysicsBounds.Center)-Vector3.Up*32;
            pawn.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
            pawn.Enabled=true;
            pawns.Add(pawn);
            point.TeamOf=p=>(p==pawns[0])!=swap?2:3;
            point.Seconds=Vector2.One;
        }
        var starts=pawns.Select(p=>p.WorldPosition).ToArray();
        var history=points.Select(p=>new List<Vector3>()).ToArray();
        var hits=new int[points.Length];
        var routesTaken=Enumerable.Repeat(-1,points.Length).ToArray();
        var done=new bool[points.Length];
        var reached=new bool[points.Length];
        var steps=new float[points.Length];
        var drops=new float[points.Length];
        var previous=starts.ToArray();
        for(int frame=0;frame<2700&&!done.All(x=>x);frame++)
        {
            for(int i=0;i<points.Length;i++)
            {
                var cp=points[i];var actor=cp.Escort;
                if(!actor.IsValid()){pawns[i].WorldPosition=starts[i];continue;}
                var at=actor.WorldPosition;
                pawns[i].WorldPosition=at+Vector3.Up*170;
                if(done[i])continue;
                if(routesTaken[i]>=0)steps[i]=Math.Max(steps[i],previous[i].WithZ(0).Distance(at.WithZ(0)));
                if(routesTaken[i]>=0)drops[i]=Math.Max(drops[i],previous[i].z-at.z);
                previous[i]=at;
                if(actor.LaneIndex<0)continue;
                if(routesTaken[i]<0)routesTaken[i]=actor.LaneIndex;
                if(routesTaken[i]!=actor.LaneIndex)throw new Exception("Changed lane");
                var track=routes.Tracks[actor.LaneIndex].Points;
                var end=routes.WorldTransform.PointToWorld((i==0)!=swap?track[^1]:track[0]);
                if(frame%30==0)
                {
                    history[i].Add(at);
                    if(at.WithZ(0).Distance(end.WithZ(0))<30 && Math.Abs(at.z-end.z)<100){reached[i]=done[i]=true;}
                    if(history[i].Count>=14 && history[i].TakeLast(13).All(p=>p.Distance(at)<50))done[i]=true;
                }
                foreach(var target in objectives)
                {
                    if(target.DamageTaken<=0 || target.DamageTaken>=target.TotalHealth || at.Distance(target.WorldPosition)>700)continue;
                    hits[i]++;
                    target.ResetDelay=120;
                    ((Component.IDamageable)target).OnDamage(new DamageInfo{Damage=target.TotalHealth});
                }
            }
            Tick();
        }
        var results=points.Select((p,i)=>{
            int pin=routesTaken[i];
            var at=previous[i];
            var actor=p.Escort;
            if(pin<0 || !actor.IsValid())throw new Exception("No active escort");
            if(actor.MapTeam!=p.EscortTeam || actor.MapTeam is not (2 or 3) || actor.LaneTeam!=0)
                throw new Exception("Escort lost its deployment team or joined a lane wave");
            var path=routes.Tracks[pin].Points;
            var end=routes.WorldTransform.PointToWorld((i==0)!=swap?path[^1]:path[0]);
            return new{swap,pin,hits=hits[i],team=p.EscortTeam,reached=reached[i],maxStep=steps[i],drop=drops[i],end,at,p.Holding,actor.BlockedPlans,actor.BlockedSteps,history=history[i]};
        }).ToArray();
        passed &= results.Length==2 && results.All(j=>j.reached && j.maxStep<40 && j.drop<35 && j.hits>=2);
        journeys.AddRange(results);
    }
    finally{scene.Destroy();}
}
return new{Ready=true,Passed=passed,journeys};

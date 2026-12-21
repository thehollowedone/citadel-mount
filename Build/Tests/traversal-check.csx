var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Full lane travel").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick()=>scene.GameTick(1f/30);
    Tick();Tick();
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Enabled=false;
    var can=typeof(Deadlock.MountedLaneTrooper).GetMethod("CanSiege",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    var candidate=typeof(Deadlock.MountedLaneTrooper).GetMethod("HasFiringPosition",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    var rows=new List<object>();
    int success=0;
    foreach(int team in new[]{2,3})
    {
        routes.Enabled=true;
        var markers=routes.Departures.Where(d=>d.Team==team).OrderBy(d=>d.TrackIndex).ToArray();
        var previous=new Vector3[markers.Length];
        var step=new float[markers.Length];
        var drop=new float[markers.Length];
        var done=new int[markers.Length];
        var entered=new int[markers.Length];
        var failures=markers.Select(_=>new List<string>()).ToArray();
        var blocked=new int[markers.Length];
        var targets=new Deadlock.DeadlockLaneRoutes.Approach[markers.Length];
        for(int i=0;i<markers.Length;i++)
        {
            var track=routes.Tracks[i];
            var side=track.Lane==1 || (track.Lane==4 && track.Slot<2)?"yellow":"purple";
            targets[i]=routes.Approaches.Single(p=>p.Team!=team && p.Target.GetComponent<Deadlock.DeadlockEntity>().TargetName.Contains(side));
            if(!routes.TryDeployTrooper(team,track.Lane,track.Slot,track.Slot==3))throw new Exception("dispatch "+i);
        }
        for(int f=1;f<=3900 && done.Any(t=>t==0);f++)
        {
            Tick();
            for(int i=0;i<markers.Length;i++)
            {
                if(done[i]!=0)continue;
                var unit=routes.UnitAt(markers[i]);
                if(!unit.IsValid())throw new Exception("lost "+i);
                if(!unit.Active)continue;
                var at=unit.WorldPosition;
                if(unit.BlockedPlans+unit.BlockedSteps>blocked[i] && failures[i].Count<3)
                {
                    blocked[i]=unit.BlockedPlans+unit.BlockedSteps;
                    var hull=unit.GetComponent<CapsuleCollider>();
                    var shape=new Capsule(hull.Start,hull.End,hull.Radius-1);
                    var up=scene.Trace.Capsule(shape,at,at+Vector3.Up*24).IgnoreGameObjectHierarchy(unit.GameObject).WithoutTags("trigger").Run();
                    var down=scene.Trace.Capsule(shape,at,at-Vector3.Up*192).IgnoreGameObjectHierarchy(unit.GameObject).WithoutTags("trigger").Run();
                    failures[i].Add($"{f} {at} overlaps={up.StartedSolid} ceiling={up.GameObject?.Name} floor={down.GameObject?.Name} dz={at.z-down.EndPosition.z} normal={down.Normal}");
                }
                // A riding trooper stays in the world now, so the step/drop window starts once its ride lands
                // (RiderSuspended clears); measuring from the spawn tick would span the whole cable ride.
                if(routes.RiderSuspended(markers[i]))continue;
                if(entered[i]==0)entered[i]=f;
                else
                {
                    step[i]=Math.Max(step[i],(at-previous[i]).WithZ(0).Length);
                    drop[i]=Math.Max(drop[i],previous[i].z-at.z);
                }
                previous[i]=at;
                if(f%6!=0 || unit.LaneIndex!=i)continue;
                bool visible=(bool)can.Invoke(unit,new object[]{targets[i]});
                if(visible!=(bool)candidate.Invoke(unit,new object[]{at}))throw new Exception($"Inconsistent firing position {team}/{i} at {at}");
                if(visible)done[i]=f;
            }
        }
        for(int i=0;i<markers.Length;i++)
        {
            var unit=routes.UnitAt(markers[i]);
            rows.Add(new{team,i,entered=entered[i],arrival=done[i],pos=previous[i].ToString(),step=step[i],drop=drop[i],unit.LaneIndex,unit.BlockedPlans,unit.BlockedSteps,failures=failures[i]});
            if(done[i]>entered[i] && entered[i]>0 && step[i]<40 && drop[i]<35)success++;
        }
        routes.Enabled=false;
        Tick();Tick();
    }
    return new{Ready=true,Passed=success==24,success,rows};
}
finally{scene.Destroy();}

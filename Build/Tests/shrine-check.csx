var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Shrines").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(6);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var rows=new List<object>();
    foreach(var shrine in scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>())
    {
        var source=shrine.GetComponent<Deadlock.DeadlockEntity>();
        string name=source?.Get("TrooperApproach");
        if(string.IsNullOrEmpty(name)) continue;
        var anchor=scene.GetAllComponents<Deadlock.DeadlockEntity>().Single(a=>a.TargetName==name);
        var a=anchor.WorldPosition+Vector3.Up*54;
        var closest=shrine.Hull.FindClosestPoint(a);
        var ground=scene.Trace.Ray(a,a-Vector3.Up*300).WithoutTags("trigger").Run();
        rows.Add(new{name,shrine.DefendingTeam,origin=anchor.WorldPosition.ToString(),closest=closest.ToString(),distance=closest.Distance(a),floor=ground.EndPosition.ToString(),ground.StartedSolid});
    }
    var errors=new List<string>();
    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var assign=typeof(Deadlock.MountedLaneTrooper).GetMethod("AssignLane",flags);
    var hostile=typeof(Deadlock.DeadlockPracticeTarget).GetMethod("HostileTo",flags);
    var query=routes.GetType().GetMethod("FindShrine",flags);
    var units=new List<Deadlock.MountedLaneTrooper>();
    var checks=new List<object>();
    int linked=0;
    foreach(var team in new[]{2,3})
    {
        var slug=team==2?"trooper_ally":"medic_trooper";
        var prefab=PrefabFile.Load("mount://deadlock/entities/npcs/"+slug+".prefab");
        var go=GameObject.Clone(prefab,new CloneConfig{StartEnabled=false,Transform=new Transform(Vector3.Up)});
        var npc=go.GetComponent<Deadlock.MountedLaneTrooper>(true);
        go.NetworkSpawn(true,null);
        Tick(2);
        for(int index=0;index<routes.Tracks.Count;index++)
        {
            var track=routes.Tracks[index];
            var end=team==2?track.Points[^1]:track.Points[0];
            assign.Invoke(npc,new object[]{routes,index,team});
            go.WorldPosition=routes.WorldTransform.PointToWorld(end)+Vector3.Up*2;
            var found=query.Invoke(routes,new object[]{npc}) as Deadlock.DeadlockLaneRoutes.Approach;
            string expected=track.Lane==1 || (track.Lane==4 && track.Slot<2)?"yellow":"purple";
            string name=found?.Target.GetComponent<Deadlock.DeadlockEntity>()?.Get("TrooperApproach");
            if(found?.Team==5-team && name.Contains(expected))linked++;
            else errors.Add($"miss {team}/{index} {name}");
            go.WorldPosition+=Vector3.Up*600;
            if(query.Invoke(routes,new object[]{npc})!=null)errors.Add("wrong floor");
            go.WorldPosition=routes.WorldTransform.PointToWorld(team==2?track.Points[0]:track.Points[^1]);
            if(query.Invoke(routes,new object[]{npc})!=null)errors.Add("own base");
        }
        foreach(var path in routes.Approaches)
            if((bool)hostile.Invoke(path.Target,new object[]{npc})!=(path.Team!=team))errors.Add("defense");
        if(npc.ShrineDps!=50 || npc.ShrineRange!=350)errors.Add("profile");
        go.Destroy();
        Tick(2);
    }
    foreach(var team in new[]{2,3})
    foreach(var lane in new[]{1,6})
    {
        int index=routes.Tracks.FindIndex(t=>t.Lane==lane && t.Slot==(lane==1?1:2));
        var track=routes.Tracks[index];
        var at=routes.WorldTransform.PointToWorld(team==2?track.Points[^1]:track.Points[0])+Vector3.Up*2;
        var floor=scene.Trace.Ray(at+Vector3.Up*40,at-Vector3.Up*128).WithoutTags("trigger").Run();
        if(!floor.Hit || floor.StartedSolid)errors.Add("floor");
        at=floor.EndPosition+Vector3.Up;
        var prefab=PrefabFile.Load("mount://deadlock/entities/npcs/"+(team==2?"trooper_ally":"medic_trooper")+".prefab");
        var go=GameObject.Clone(prefab,new CloneConfig{StartEnabled=false,Transform=new Transform(at)});
        var npc=go.GetComponent<Deadlock.MountedLaneTrooper>(true);
        assign.Invoke(npc,new object[]{routes,index,team});
        go.NetworkSpawn(true,null);
        units.Add(npc);
    }
    var peak=new Dictionary<Deadlock.DeadlockPracticeTarget,float>();
    for(int frame=0;frame<120;frame++)
    {
        Tick(1);
        foreach(var path in routes.Approaches)
            peak[path.Target]=Math.Max(path.Target.DamageTaken,peak.GetValueOrDefault(path.Target));
    }
    var can=typeof(Deadlock.MountedLaneTrooper).GetMethod("CanSiege",flags);
    var states=units.Select(n=>n.IsValid()?new{n.Health,n.LaneIndex,pos=n.WorldPosition.ToString(),n.BlockedPlans,n.BlockedSteps,can=can.Invoke(n,new object[]{query.Invoke(routes,new object[]{n})})}:null).ToArray();
    foreach(var path in routes.Approaches)
    {
        var target=path.Target;
        checks.Add(new{path.Team,name=target.GetComponent<Deadlock.DeadlockEntity>().TargetName,target.DamageTaken,peak=peak[target],target.ProtectedRegen,target.ProtectionVisible});
        if(target.DamageTaken<=0 || target.DamageTaken>205)errors.Add("siege");
    }
    var walls=new List<GameObject>();
    foreach(var unit in units)
    {
        var path=(Deadlock.DeadlockLaneRoutes.Approach)query.Invoke(routes,new object[]{unit});
        if(path==null || !(bool)can.Invoke(unit,new object[]{path})){errors.Add("no sight");continue;}
        var wall=new GameObject(true,"Shrine obstruction");
        walls.Add(wall);
        wall.WorldPosition=path.Target.WorldPosition+Vector3.Up*164+
            (unit.WorldPosition-path.Target.WorldPosition).WithZ(0).Normal*185;
        var box=wall.Components.Create<BoxCollider>();
        box.Static=true;
        box.Scale=new Vector3(240,240,660);
    }
    Tick(15);
    int blocked=routes.Approaches.Count(p=>p.Target.DamageTaken<=peak[p.Target]);
    foreach(var wall in walls)wall.DestroyImmediate();
    Tick(60);
    int resumed=routes.Approaches.Count(p=>p.Target.DamageTaken>peak[p.Target]);
    if(blocked!=4 || resumed!=4)errors.Add($"cover blocked {blocked}, resumed {resumed}");
    return new{Ready=true,Passed=rows.Count==4 && routes.Approaches.Count==4 && linked==24 && errors.Count==0,rows,checks,states,linked,blocked,resumed,errors};
}
finally{scene.Destroy();}

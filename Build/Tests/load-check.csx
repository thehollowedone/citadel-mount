var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted!=true) return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    // WORLD_SIGNATURE
    var root=new GameObject(true,"Loader");
    var map=root.Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero="";
    map.MapName="dl_hideout";
    var first=map.LoadMapAsync();
    bool pending=!first.IsCompleted;
    bool joined=!pending || object.ReferenceEquals(first,map.LoadMapAsync());
    map.Enabled=false;
    await first;
    bool empty=!root.Children.Any() && !scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Any();
    map.Enabled=true;
    var cancelled=map.LoadMapAsync();
    map.Enabled=false;
    map.Enabled=true;
    var retry=map.LoadMapAsync();
    bool restarted=!object.ReferenceEquals(cancelled,retry) && object.ReferenceEquals(retry,map.LoadMapAsync());
    await cancelled;
    await retry;
    var world=WorldSignature(root);
    var type=mount.GetType();
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    System.Collections.IDictionary Cache(object host,string name)=>
        (System.Collections.IDictionary)type.GetProperty(name,flags).GetValue(host);
    var solids=Cache(mount,"SolidTextures");
    var scales=Cache(mount,"UvScales");
    int solidCount=solids.Count,scaleCount=scales.Count;
    var isolated=System.Activator.CreateInstance(type);
    var oldSolids=Cache(isolated,"SolidTextures");
    var oldScales=Cache(isolated,"UvScales");
    var files=type.GetField("_files",flags).GetValue(isolated);
    var data=type.GetField("_resolvedVData",flags).GetValue(isolated);
    var close=type.GetMethod("CloseArchives",flags);
    bool readable=false;
    // Stall shutdown at the same lock held by the first VData read. The
    // reader must still be able to enter the file index while it unwinds.
    var worker=new System.Threading.Thread(()=>close.Invoke(isolated,null));
    lock(data)
    {
        worker.Start();
        bool waiting=System.Threading.SpinWait.SpinUntil(()=>
            (worker.ThreadState & System.Threading.ThreadState.WaitSleepJoin)!=0,2000);
        if(waiting && System.Threading.Monitor.TryEnter(files,100))
        {
            System.Threading.Monitor.Exit(files);
            readable=true;
        }
    }
    bool closed=worker.Join(2000);
    oldSolids[(uint)42]=null;
    oldScales["late"]=System.Activator.CreateInstance(oldScales.GetType().GetGenericArguments()[1]);
    bool independent=closed && readable && solidCount>0 && scaleCount>0 &&
        Cache(isolated,"SolidTextures").Count==0 && Cache(isolated,"UvScales").Count==0 &&
        object.ReferenceEquals(solids,Cache(mount,"SolidTextures")) && object.ReferenceEquals(scales,Cache(mount,"UvScales")) &&
        solids.Count==solidCount && scales.Count==scaleCount;
    var dial=scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().SingleOrDefault();
    bool loaded=dial.IsValid();
    await map.LoadMapAsync();
    bool same=loaded && dial.IsValid() && scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().Count()==1;
    int[] Counts()=>new[]{solids.Count,scales.Count}.Concat(new[]{"_reducedModels","_reducedMaterials","_reducedTextures"}
        .Select(n=>((System.Collections.IDictionary)type.GetField(n,flags).GetValue(mount)).Count)).ToArray();
    var cycles=new List<int[]>{Counts()};
    for(int i=0;i<2;i++)
    {
        map.UnloadMap();
        same &= !dial.IsValid() && !root.Children.Any();
        await map.LoadMapAsync();
        dial=scene.GetAllComponents<Deadlock.DeadlockHideoutClock>().SingleOrDefault();
        same &= dial.IsValid();
        cycles.Add(Counts());
    }
    bool stable=cycles.All(c=>c.SequenceEqual(cycles[0]));
    var sibling=new GameObject(root,true,"Host preview");
    sibling.Flags|=GameObjectFlags.NotSaved;
    var owner=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().GameObject;
    bool Drop(GameObject source)=>Deadlock.DeadlockSouls.Emit(source,null,1);
    bool full=Drop(sibling) && Enumerable.Range(0,63).All(i=>Drop(owner)) && !Drop(sibling);
    map.UnloadMap();
    bool preserved=sibling.IsValid() && root.Children.SingleOrDefault()==sibling;
    bool released=!dial.IsValid() && preserved;
    // No update between unloading and reusing the ledger. The unrelated grant still uses one slot.
    bool reclaimed=preserved && Enumerable.Range(0,63).All(i=>Drop(sibling)) && !Drop(sibling);
    return new {Ready=true,Passed=stable && independent && restarted && joined && empty && same && released && full && reclaimed,
        stable,cycles,
        solidCount,scaleCount,closed,readable,independent,
        pending,joined,restarted,empty,loaded,same,released,preserved,full,reclaimed,world};
}
finally { scene.Destroy(); }

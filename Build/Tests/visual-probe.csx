var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var eye=new GameObject(true,"Visual probe eye");
    var camera=eye.Components.Create<CameraComponent>();
    camera.FieldOfView=78;
    camera.EnablePostProcessing=true;
    camera.PostProcessAnchor=eye;
    var map=new GameObject(true,"Visual probe").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    for(int i=0;i<60&&!scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Any();i++)scene.GameTick(1f/60);
    await System.Threading.Tasks.Task.Delay(1200);
    var needles=new[]{"play","christmas","tree","wreath","ranked","shop"};
    var markers=scene.GetAllComponents<Deadlock.DeadlockEntity>()
        .Where(e=>e.IsValid()&&needles.Any(n=>e.TargetName.Contains(n,StringComparison.OrdinalIgnoreCase)))
        .GroupBy(e=>e.TargetName).Select(g=>g.First())
        .Take(8)
        .Select(e=>new{name=e.TargetName,at=e.GameObject.WorldPosition}).ToArray();
    var version=mount.GetType().Assembly.GetName().Version?.ToString();
    var shots=new List<object>();
    foreach(var marker in markers)
    {
        using var image=new Sandbox.Bitmap(960,540);
        // Stand back from the marker toward the map centre and look at it.
        var offset=(marker.at.WithZ(0).Normal.Length>0?marker.at.WithZ(0).Normal:Vector3.Forward)*520;
        eye.WorldPosition=marker.at+offset+Vector3.Up*160;
        eye.WorldRotation=Rotation.LookAt(marker.at+Vector3.Up*40-eye.WorldPosition);
        for(int f=0;f<10;f++)
        {
            scene.GameTick(1f/60);
            if(f%5==4){camera.RenderToBitmap(image,false);await System.Threading.Tasks.Task.Delay(220);}
        }
        camera.RenderToBitmap(image,false);
        var tag=string.Join("_",marker.name.Split(System.IO.Path.GetInvalidFileNameChars()));
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"probe-{tag}-{version}.png"),image.ToPng());
        shots.Add(new{name=marker.name,at=marker.at.ToString()});
    }
    return new{Ready=true,markers=markers.Length,shots};
}
finally{scene.Destroy();}

var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var eye=new GameObject(true,"Label camera");
    var camera=eye.Components.Create<CameraComponent>();
    camera.FieldOfView=78;
    var map=new GameObject(true,"Labels").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    var panels=scene.GetAllComponents<Deadlock.DeadlockEntity>().Where(e=>e.Classname=="point_clientui_world_panel").ToArray();
    var tree=scene.GetAllComponents<Deadlock.DeadlockHolidayTree>().Single();
    var rows=new List<object>();
    var version=mount.GetType().Assembly.GetName().Version.ToString();
    using var image=new Sandbox.Bitmap(768,432);
    using var hidden=new Sandbox.Bitmap(768,432);
    bool passed=panels.Length==9;
    foreach(var panel in panels)
    {
        bool seasonal=panel.Get("css_class")=="seasonal";
        string key=panel.TargetName.Split(']').Last().Split('_').Last();
        var offset=key switch {
            "playLabel"=>new Vector3(336,0,9),
            "watchLabel"=>new Vector3(-149,-89,-50),
            "seasonalLabel"=>new Vector3(252,-72,-32),
            "shopLabel" or "tpLabel"=>new Vector3(0,220,-65),
            "learnLabel" or "voiceLabel"=>new Vector3(-150,-30,-32),
            "rankedLabel"=>new Vector3(0,144,-42),
            _=>panel.WorldRotation.Forward*145
        };
        var target=panel.WorldPosition+Vector3.Up*(key=="playLabel"?51f:0f);
        eye.WorldPosition=panel.WorldPosition+offset;
        eye.WorldRotation=Rotation.LookAt(target-eye.WorldPosition);
        for(int i=0;i<6;i++){scene.GameTick(1f/60);camera.RenderToBitmap(image,false);}
        var sign=(seasonal?tree.GameObject:panel.GameObject).GetComponentsInChildren<TextRenderer>(true).SingleOrDefault();
        var placed=sign.IsValid() && sign.Active && sign.WorldPosition.Distance(target)<.01f &&
            (!seasonal || tree.LabelAnchor==panel.GameObject);
        int pixels=0;
        if(placed)
        {
            sign.GameObject.Enabled=false;
            for(int i=0;i<3;i++){scene.GameTick(.00001f);camera.RenderToBitmap(hidden,false);}
            sign.GameObject.Enabled=true;
            for(int y=186;y<246;y++)
            for(int x=234;x<534;x++)
            {
                var a=image.GetPixel(x,y);
                var b=hidden.GetPixel(x,y);
                if(a.g>.7f && a.g-b.g>.22f) pixels++;
            }
        }
        passed &= placed && pixels>100 && (sign.Billboard!=TextRenderer.BillboardMode.None ||
            Vector3.Dot(-sign.WorldRotation.Forward,offset.Normal)>.94f);
        rows.Add(new{key,placed,pixels,lift=sign?.WorldPosition.z-panel.WorldPosition.z,caption=sign?.Text,billboard=sign?.Billboard.ToString()});
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,key+"-"+version+".png"),image.ToPng());
    }
    map.Enabled=false;
    scene.GameTick(1f/60);
    bool released=!scene.GetAllComponents<TextRenderer>().Any(t=>t.GameObject.Name is "Hideout sign" or "Holiday gift sign");
    return new{Ready=true,Passed=passed&&released,rows,released};
}
finally{scene.Destroy();}

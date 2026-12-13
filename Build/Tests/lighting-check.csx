var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted!=true) return new{ Ready=false };
var passed=true;
var rows=new List<object>();
foreach(var name in new[]{"dl_midtown","dl_hideout"})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var eye=new GameObject(true,"Meter");
        var camera=eye.Components.Create<CameraComponent>();
        camera.PostProcessAnchor=eye;
        camera.EnablePostProcessing=true;
        var meter=camera.AutoExposure;
        meter.Enabled=true;
        meter.MinimumExposure=.35f;
        meter.MaximumExposure=2.25f;
        meter.Rate=2;
        meter.Compensation=.25f;
        var root=new GameObject(true,"Lighting test");
        var map=root.Components.Create<Deadlock.DeadlockMap>();
        map.MapName=name;
        map.SpawnHero="";
        map.LoadMap();
        void Step(){ for(int i=0;i<4;i++)scene.GameTick(1f/60); }
        Step();
        var lights=scene.GetAllComponents<Light>().Where(l=>l.GetComponent<Deadlock.DeadlockEntity>() is {} e
            && e.Classname is "light_barn" or "light_omni2" or "light_rect" && e.Get("fog","0")!="0").ToArray();
        var expected=name=="dl_midtown" ? new float[]{-5,-4,-3.52f,-1.69f,-1.69f,-.41f,.05f,.61f,.61f,.61f} : new float[]{.55f,1.5f,1.8f,5};
        var gains=lights.Select(l=>l.FogStrength).OrderBy(x=>x).ToArray();
        bool fog=gains.Length==expected.Length && gains.Zip(expected,(x,y)=>Math.Abs(x-Math.Pow(2,y))<.0001).All(x=>x);
        var flags=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var pp=scene.GetSystem<PostProcessSystem>();
        var update=typeof(PostProcessSystem).GetMethod("UpdateCamera",flags);
        void MeterAt(Vector3 p){ eye.WorldPosition=p; update.Invoke(pp,new object[]{camera}); }
        var adaptive=scene.GetAllComponents<Deadlock.DeadlockPostProcess>().FirstOrDefault(x=>x.AdaptiveExposureMinimum<x.AdaptiveExposureMaximum);
        bool inside=name=="dl_hideout" && adaptive is null;
        if(adaptive is not null)
        {
            MeterAt(adaptive.WorldTransform.PointToWorld(adaptive.GetComponent<PostProcessVolume>().SceneVolume.Box.Center));
            inside=meter.Enabled && Math.Abs(meter.MinimumExposure-.707107f)<.001f && Math.Abs(meter.MaximumExposure-1.41421f)<.001f;
        }
        MeterAt(name=="dl_midtown"?new Vector3(77,-566,363):new Vector3(11318,-5396,-286));
        bool fixedExposure=!meter.Enabled;
        var second=new GameObject(true,"Edited camera").Components.Create<CameraComponent>();
        second.EnablePostProcessing=true;
        second.AutoExposure.Enabled=true;
        second.WorldPosition=eye.WorldPosition;
        update.Invoke(pp,new object[]{second});
        var edited=!second.AutoExposure.Enabled;
        second.AutoExposure.Rate=4;
        root.DestroyImmediate();
        Step();
        MeterAt(Vector3.Zero);
        bool restored=meter.Enabled && meter.MinimumExposure==.35f && meter.MaximumExposure==2.25f && meter.Rate==2 && meter.Compensation==.25f;
        edited &= second.AutoExposure.Enabled && second.AutoExposure.Rate==4;
        rows.Add(new{name,gains,fog,inside,fixedExposure,restored,edited});
        passed &= fog && inside && fixedExposure && restored && edited;
    }
    finally{scene.Destroy();}
}
return new{Ready=true,Passed=passed,rows};

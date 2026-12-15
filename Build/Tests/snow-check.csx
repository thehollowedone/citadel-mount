var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted!=true) return new {Ready=false};
var scene=new Scene();
var test=new Scene();
try
{
    using var scope=scene.Push();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    var map=new GameObject(true,"Snow check").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";map.SpawnHero="";map.LoadMap();
    Tick(2);
    var snow=scene.GetAllComponents<Deadlock.DeadlockSnowSurface>().SingleOrDefault();
    if(snow==null)return new{Ready=false,reason="no snow surface"};
    var tracks=snow.Step?.Tracks.Length??0;
    bool wired=snow.Volume is ModelCollider {IsTrigger:true} && tracks==12 &&
        snow.Effect=="particles/event/christmas/hideout_snow_run.vpcf" &&
        snow.GetComponent<Deadlock.DeadlockEntity>()?.Get("modifier_name")=="modifier_hideout_snow_run";
    var bounds=snow.Volume.LocalBounds;
    var landed=false;
    var actual=Vector3.Zero;
    var visitor=new GameObject(false,"Hideout visitor");
    var controller=visitor.Components.Create<PlayerController>();
    controller.UseInputControls=false;
    foreach(var offset in new[]{Vector3.Zero,Vector3.Forward,Vector3.Backward,Vector3.Left,Vector3.Right})
    {
        var center=snow.WorldTransform.PointToWorld(bounds.Center+offset*bounds.Size*.25f);
        var ground=scene.Trace.Ray(center+Vector3.Up*80,center+Vector3.Down*250)
            .IgnoreGameObjectHierarchy(visitor).WithoutTags("trigger").Run();
        if(!ground.Hit || ground.StartedSolid || ground.Normal.z<.65f) continue;
        visitor.WorldPosition=ground.EndPosition+Vector3.Up;
        visitor.Enabled=true;
        Tick(12);
        if(controller.IsOnGround && Spray()!=null){landed=true;actual=visitor.WorldPosition;break;}
    }
    visitor.DestroyImmediate();
    Tick(2);
    var floor=new GameObject(true,"Snow stage").Components.Create<BoxCollider>();
    var feet=Vector3.Up*25000;
    floor.Static=true;
    floor.Center=feet-Vector3.Up*16;
    floor.Scale=new Vector3(1200,1200,32);
    var brush=new GameObject(true,"Snow test volume").Components.Create<BoxCollider>();
    brush.Static=true;
    brush.IsTrigger=true;
    brush.Scale=new Vector3(600,300,100);
    brush.Center=feet+Vector3.Up*30;
    snow.Volume=brush;
    var go=new GameObject(false,"Runner");
    go.WorldPosition=feet+Vector3.Up;
    go.Tags.Add("player");
    var pc=go.Components.Create<PlayerController>();
    pc.UseInputControls=false;
    var body=new GameObject(go,true,"Visitor body");
    var model=body.Components.Create<SkinnedModelRenderer>();
    pc.Renderer=model;
    go.Enabled=true;
    Tick(12);
    Deadlock.DeadlockParticleEffect Spray()=>scene.GetAllComponents<Deadlock.DeadlockParticleEffect>()
        .SingleOrDefault(p=>p.Active&&p.GameObject.Name=="Snow underfoot");
    var spray=Spray();
    if(spray==null)return new {Ready=true,Passed=false,wired,tracks,pc.IsOnGround,feet=go.WorldPosition.ToString()};
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var sim=(Deadlock.Particles.ParticleSystemSimulation)spray.GetType().GetField("simulation",flags).GetValue(spray);
    if(sim==null)return new{Ready=true,Passed=false,wired,tracks,reason="not simulating"};
    var idle=sim.Particles.Count;
    int flakes=0,mist=0;
    for(int i=0;i<16;i++)
    {
        go.WorldPosition+=Vector3.Forward*6;
        Tick(1);
        flakes=Math.Max(flakes,sim.Particles.Count);
        mist=Math.Max(mist,sim.Children.Sum(c=>c.Particles.Count));
    }
    var trails=(System.Collections.IDictionary)snow.GetType().GetField("trails",flags).GetValue(snow);
    var trail=trails[go];
    bool sound=trail!=null && trail.GetType().GetField("Voice").GetValue(trail)!=null;
    bool follows=spray.IsValid()&&spray.WorldPosition.Distance(go.WorldPosition)<8;
    go.WorldPosition=feet+Vector3.Right*380;
    Tick(4);
    bool left=Spray()==null&&trails.Count==0;
    go.WorldPosition=feet+Vector3.Up;
    Tick(9);
    var returned=Spray()!=null;
    model.Model=Model.Load("models/citizen/citizen.vmdl");
    int calls=0;
    void Original(SceneModel.FootstepEvent step) => calls++;
    model.OnFootstepEvent+=Original;
    Tick(5);
    var newTrail=trails[go];
    var evt=new SceneModel.FootstepEvent { Volume=1 };
    var handlers=model.OnFootstepEvent?.GetInvocationList().Select(d=>d.Method.Name).ToArray();
    var matching=pc.Renderer==model;
    var subscribed=newTrail!=null && newTrail.GetType().GetField("Renderer").GetValue(newTrail)==model;
    model.OnFootstepEvent?.Invoke(evt);
    var before=calls;
    bool native=newTrail!=null && newTrail.GetType().GetField("Voice").GetValue(newTrail)!=null && calls==1;
    snow.Enabled=false;
    Tick(2);
    model.OnFootstepEvent?.Invoke(evt);
    bool detached=model.OnFootstepEvent?.GetInvocationList().All(d=>d.Target!=newTrail)==true;
    bool clean=Spray()==null&&trails.Count==0&&calls==2&&detached;
    using var testScope=test.Push();
    void Advance(int n){for(int i=0;i<n;i++)test.GameTick(1f/30);}
    var slab=new GameObject(true,"Outdoor stage").Components.Create<BoxCollider>();
    slab.Static=true;
    slab.GameObject.Tags.Add("dlterrain");
    slab.Scale=new Vector3(1200,1200,32);
    slab.Center=Vector3.Down*16;
    var canopy=new GameObject(true,"Roof").Components.Create<BoxCollider>();
    canopy.Static=true;
    canopy.GameObject.Tags.Add("dlterrain");
    canopy.Scale=new Vector3(320,384,16);
    canopy.Center=new Vector3(354,126,200);
    // A 27 degree slope rises 16.3 units per distant cell. An equally high
    // step between horizontal slabs must still leave a gap in the snow mesh.
    var ramp=new GameObject(true,"Snow ramp").Components.Create<BoxCollider>();
    ramp.Static=true;
    ramp.GameObject.Tags.Add("dlterrain");
    ramp.WorldPosition=new Vector3(1584,144,0);
    ramp.WorldRotation=Rotation.FromPitch(27);
    ramp.Scale=new Vector3(400,340,16);
    ramp.Center=Vector3.Down*8;
    foreach(int sign in new[]{-1,1})
    {
        var ledge=new GameObject(true,"Snow ledge").Components.Create<BoxCollider>();
        ledge.Static=true;
        ledge.GameObject.Tags.Add("dlterrain");
        ledge.Scale=new Vector3(160,340,16);
        ledge.Center=new Vector3(1584+sign*80,720,sign*8-8);
    }
    var camera=new GameObject(true,"Powder probe").Components.Create<CameraComponent>();
    camera.ClearFlags=ClearFlags.Color|ClearFlags.Depth;
    camera.BackgroundColor=Color.Black;
    camera.EnablePostProcessing=false;
    camera.WorldRotation=Rotation.FromPitch(90);
    var probe=new Vector3(126,126,0);
    var proxy=new GameObject(true,"Static objective hull").Components.Create<BoxCollider>();
    proxy.Static=true;
    proxy.Scale=new Vector3(84,84,150);
    proxy.Center=probe+Vector3.Up*75;
    camera.WorldPosition=probe+Vector3.Up*80;
    var field=new GameObject(true,"Winter").Components.Create<Deadlock.DeadlockSnowSurface>();
    field.Outdoor=true;
    using var bitmap=new Sandbox.Bitmap(128,128);
    float Light(Vector3 position){
        camera.WorldPosition=position+Vector3.Up*80;
        Advance(2);
        camera.RenderToBitmap(bitmap,false);
        return bitmap.GetPixel(64,64).b;
    }
    Advance(3);
    var covered=Light(probe);
    proxy.GameObject.DestroyImmediate();
    var indoor=Light(new Vector3(234,126,0));
    var runner=new GameObject(false,"Snow runner");
    runner.WorldPosition=probe+Vector3.Up;
    var walker=runner.Components.Create<PlayerController>();
    walker.UseInputControls=false;
    walker.UseCameraControls=false;
    runner.Enabled=true;
    Advance(12);
    var grounded=walker.IsOnGround;
    runner.DestroyImmediate();
    var swept=Light(probe);
    var spot=new Vector3(-126,126,0);
    var fresh=Light(spot);
    var ball=new GameObject(false,"Snow ball");
    ball.WorldPosition=spot+Vector3.Up*14;
    ball.Components.Create<SphereCollider>().Radius=11;
    var rolling=ball.Components.Create<Rigidbody>();
    ball.Enabled=true;
    rolling.Velocity=Vector3.Forward*24;
    Advance(8);
    var contact=ball.GetComponent<Collider>().FindClosestPoint(ball.WorldPosition+Vector3.Down*256).ToString();
    var ballAt=ball.WorldPosition.ToString();
    ball.DestroyImmediate();
    var rolled=Light(spot);
    var fieldTiles=(System.Collections.IDictionary)field.GetType().GetField("tiles",flags).GetValue(field);
    int TrackCount()
    {
        int total=0;
        foreach(object tile in fieldTiles.Values)
        {
            var type=tile.GetType();
            var indices=(ushort[])type.GetField("Tracked",flags).GetValue(tile);
            var cleared=(float[])type.GetField("Cleared",flags).GetValue(tile);
            int count=(int)type.GetField("TrackCount",flags).GetValue(tile);
            if(indices==null && cleared==null && count==0)continue;
            if(indices==null || cleared==null || count<0 || count>indices.Length ||
                indices.Take(count).Distinct().Count()!=count || cleared.Count(t=>t>0)!=count ||
                indices.Take(count).Any(i=>cleared[i]<=0))return -1;
            total+=count;
        }
        return total;
    }
    int initialTracks=TrackCount();
    var tileCount=fieldTiles.Count;
    var history=(System.Collections.IDictionary)field.GetType().GetField("history",flags).GetValue(field);
    var impact=Deadlock.DeadlockParticleSystem.Load("particles/abilities/dynamo/dynamo_gravity_wave.vpcf");
    if(impact?.Carver is not {PositionPoint:0,RadiusPoint:2,Follow:true,Depth:.73f,Scale:.35f})
        return new{Ready=false,reason="snow profile"};
    var firstMark=new Vector3(36,126,0);
    var secondMark=new Vector3(36,36,0);
    var original=Light(firstMark);
    var original2=Light(secondMark);
    var emitter=new GameObject(false,"Follow snow control point"){WorldPosition=probe};
    var carving=emitter.Components.Create<Deadlock.DeadlockParticleEffect>();
    carving.Particle=impact;
    carving.ControlPointValues=new(){new Deadlock.DeadlockControlPointValue{ControlPoint=2,Value=new Vector3(120,0,0)}};
    carving.Loop=true;
    emitter.Enabled=true;
    Advance(3);
    emitter.WorldPosition=firstMark;
    Advance(3);
    emitter.WorldPosition=secondMark;
    Advance(3);
    emitter.DestroyImmediate();
    var markLight=Light(firstMark);
    var markLight2=Light(secondMark);
    var stillClear=Light(probe);
    int stampedTracks=TrackCount();
    bool carved=markLight>0 && markLight<original*.85f && markLight2>0 && markLight2<original2*.85f &&
        stillClear<covered*.3f;
    var distant=new Vector3(3000,3000,0);
    Light(distant);
    var revisited=Light(probe);
    Light(distant);
    var revisitedBall=Light(spot);
    int recalledTracks=TrackCount();
    Light(distant);
    Advance(610);
    var distantCount=fieldTiles.Count;
    // Cross one tile boundary. All overlapping tiles must stay present while
    // the inner and outer rings exchange their meshes over several frames.
    camera.WorldPosition+=Vector3.Forward*288;
    Advance(1);
    bool seamless=fieldTiles.Count>=distantCount-21;
    var partialCover=Light(spot);
    Advance(330);
    var refilled=Light(spot);
    int remainingTracks=TrackCount();
    int IndexCount(int x,int y)
    {
        var tile=fieldTiles[(x,y)];
        return tile==null ? -1 : (int)tile.GetType().GetField("Count",flags).GetValue(tile);
    }
    int farRamp=IndexCount(5,0), farLedge=IndexCount(5,2);
    bool sparse=initialTracks>0 && stampedTracks>initialTracks && recalledTracks>0 && remainingTracks==0;
    bool persisted=history.Count>0 && history.Count<=128 && revisited<covered*.3f && revisitedBall<fresh*.3f &&
        partialCover>fresh*.2f && partialCover<fresh*.85f && Math.Abs(refilled-fresh)<.02f;
    camera.WorldPosition=probe+Vector3.Up*80;
    camera.WorldRotation=Rotation.FromPitch(-90);
    Advance(5);
    var countField=field.GetType().GetField("fallCount",flags);
    var dataField=field.GetType().GetField("fallData",flags);
    int falling=(int)countField.GetValue(field);
    var vertices=(Deadlock.Particles.Renderers.DeadlockParticleVertex[])dataField.GetValue(field);
    var floorMethod=field.GetType().GetMethod("TryFallFloor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
    float? HeightAt(float x,float y)
    {
        object[] args={fieldTiles[(0,0)],x/4f,y/4f,0f};
        return (bool)floorMethod.Invoke(null,args) ? (float)args[3] : null;
    }
    // The canopy begins at x=194. The traces at 192 and 208 straddle its edge.
    bool drift=HeightAt(190,126) is >0 and <1 && HeightAt(194,126)==null &&
        HeightAt(206,126)==null && HeightAt(210,126) is >208 and <209 &&
        HeightAt(-1,126)==null && HeightAt(288,126)==null;
    int leaks=0,roofSamples=0,lit=0,moved=0;
    var previous=new bool[128*128];
    for(int n=0;n<12;n++){
        Advance(3);
        for(int k=0;k<(int)countField.GetValue(field);k++){
            var p=vertices[5*k].Position;
            if(Math.Abs(p.x-354)>151||Math.Abs(p.y-126)>183)continue;
            roofSamples++;
            if(p.z<208) leaks++;
        }
        camera.RenderToBitmap(bitmap,false);
        for(int y=0;y<128;y++)for(int x=0;x<128;x++){
            bool bright=bitmap.GetPixel(x,y).b>.04f;
            if(bright)lit++;
            if(n>0&&bright!=previous[y*128+x])moved++;
            previous[y*128+x]=bright;
        }
    }
    camera.WorldPosition=ramp.WorldPosition+Vector3.Up*160;
    Advance(55);
    int nearRamp=IndexCount(5,0);
    bool slopes=farRamp==9*9*6 && nearRamp==72*72*6 && farLedge==8*9*6;
    field.Enabled=false;
    bool snowfall=drift&&falling>0&&lit>0&&moved>0&&leaks==0&&roofSamples>0&&dataField.GetValue(field)==null;
    camera.WorldRotation=Rotation.FromPitch(90);
    var gone=Light(probe);
    bool powder=covered>.05f&&indoor<.02f&&grounded&&swept<covered*.3f&&fresh>.05f&&rolled<fresh*.3f&&tileCount>0&&distantCount>49&&distantCount<=441&&fieldTiles.Count==0&&gone<.02f;
    persisted &= history.Count==0 && seamless && sparse && slopes;
    return new {Ready=true,Passed=snowfall&&carved&&persisted&&powder&&wired&&landed&&idle==0&&flakes>0&&mist>0&&sound&&follows&&left&&returned&&native&&clean,
        snowfall,drift,falling,lit,moved,leaks,roofSamples,carved,original,original2,markLight,markLight2,stillClear,
        persisted,revisited,revisitedBall,partialCover,refilled,sparse,initialTracks,stampedTracks,recalledTracks,remainingTracks,
        slopes,farRamp,nearRamp,farLedge,
        powder,covered,indoor,grounded,swept,fresh,rolled,tileCount,distantCount,gone,contact,ballAt,
        wired,tracks,landed,actual=actual.ToString(),bounds=bounds.ToString(),idle,flakes,mist,sound,follows,left,returned,native,clean,
        handlers,matching,subscribed,before,calls,detached,pc.IsOnGround};
}
finally { test.Destroy(); scene.Destroy(); }

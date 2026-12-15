var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new { Ready=false };
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Health camera").Components.Create<CameraComponent>();
    camera.IsMainCamera=false;
    camera.Priority=-200;
    var main=new GameObject(true,"Player view").Components.Create<CameraComponent>();
    main.IsMainCamera=true;
    camera.EnablePostProcessing=true;
    camera.FieldOfView=75;
    camera.PostProcessAnchor=camera.GameObject;
    var map=new GameObject(true,"Practice room").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    for(int i=0;i<10;i++)scene.GameTick(1f/60);
    var actors=scene.GetAllComponents<Deadlock.DeadlockTrainee>().ToArray();
    var a=actors.First();
    var b=actors.Last();
    var focus=(a.WorldPosition+b.WorldPosition)*.5f+Vector3.Up*50;
    var side=(a.WorldPosition-b.WorldPosition).WithZ(0).Normal.Cross(Vector3.Up);
    var distance=Math.Clamp(a.WorldPosition.Distance(b.WorldPosition)*1.25f,250,680);
    var facing=new[]{side,-side}.OrderByDescending(d=>scene.Trace.Ray(focus,focus+d*distance).WithoutTags("trigger").Run().Distance).First();
    camera.WorldPosition=focus+facing*distance;
    camera.WorldRotation=Rotation.LookAt(-facing);

    var hud=scene.GetAllComponents<Deadlock.DeadlockEncounters>().First(x=>x.Training);
    if(hud.HintFont!=21 || hud.KeyFont!=16 || hud.KeyRadius!=4 || Math.Abs(hud.ShopAccent.g-168f/255f)>.002f ||
        Math.Abs(hud.HintBackground.a-.8f)>.002f || Math.Abs(hud.KeyBackground.r-.2f)>.002f)
        return new{Ready=true,Passed=false,hud.HintFont,hud.KeyRadius,accent=hud.ShopAccent.ToString()};
    var draw=hud.GetType().GetMethod("DrawNpcHealth",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    int Draw()=>(int)draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});
    using var image=new Sandbox.Bitmap(1280,720);
    a.Health=a.MaxHealth*.6f;
    var preRender=typeof(Scene).GetMethod("PreRender",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    int visible=0;
    for(int i=0;i<50;i++){
        scene.GameTick(1f/60);
        if(i<40){ if(i%5==0)await Task.Delay(50); continue; }
        preRender.Invoke(scene,null);
        visible=Draw();
        camera.RenderToBitmap(image,true);
        await Task.Delay(70);
    }
    System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"health-hud.png"),image.ToPng());
    var prompt=hud.GetType().Assembly.GetType("Deadlock.DeadlockHud").GetMethod("Prompt",
        System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
    int w=(int)Screen.Width,h=(int)Screen.Height;
    if(w<320||h<180||w>8192||h>4320)return new{Ready=false,w,h};
    using(var sample=new Sandbox.Bitmap(w,h)){
        for(int i=0;i<3;i++){
            scene.GameTick(1f/60);
            preRender.Invoke(scene,null);
            prompt.Invoke(null,new object[]{hud,"Talk to shopkeeper","Mouse 4",.68f,true});
            prompt.Invoke(null,new object[]{hud,"Browse items","B",.73f,true});
            scene.Camera.RenderToBitmap(sample,true);
        }
        int Gold(float y){
            int count=0;
            for(int row=(int)(h*(y-.015f));row<h*(y+.015f);row+=2)
                for(int x=w/4;x<w/2;x+=2){
                    var c=sample.GetPixel(x,row);
                    if(c.r>.86f&&c.g>.5f&&c.g<.8f&&c.b<.32f)count++;
                }
            return count;
        }
        int talk=Gold(.68f),browse=Gold(.73f);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"interaction-hints.png"),sample.ToPng());
        if(talk<8||browse<8)return new{Ready=true,Passed=false,w,h,talk,browse};
    }
    var privateInstance=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var store=hud.GetComponent<Deadlock.DeadlockStore>();
    var toggle=store.GetType().GetField("menuToggle",privateInstance);
    var browsing=store.GetType().GetProperty("Browsing");
    bool shopCover;
    var portal=scene.GetAllComponents<Deadlock.DeadlockTrainingPortal>().Single();
    var observer=new GameObject(true,"Prompt observer").Components.Create<PlayerController>();
    observer.UseButton="";
    var hover=typeof(PlayerController).GetMethod("SwitchHovered",privateInstance|System.Reflection.BindingFlags.Public);
    hover.Invoke(observer,new object[]{portal});
    var request=new Component.IPressable.Event(observer,null);
    bool HasHint()=>((Component.IPressable)portal).GetTooltip(request)!=null;
    bool beforeShop=HasHint();
    try
    {
        toggle.SetValue(store,true);
        shopCover=beforeShop && !HasHint() && Draw()==0;
        toggle.SetValue(store,false);
        browsing.SetValue(store,true);
        shopCover &= !HasHint() && Draw()==0;
    }
    finally
    {
        toggle.SetValue(store,false);
        browsing.SetValue(store,false);
    }
    shopCover &= HasHint() && Draw()==visible;
    hover.Invoke(observer,new object[]{null});
    observer.GameObject.DestroyImmediate();
    int ivory=0,red=0;
    for(int y=0;y<400;y++)for(int x=0;x<1280;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.95f && p.g>.9f && p.b>.80f && p.b<.89f)ivory++;
        if(p.r>.86f && p.g<.14f && p.b<.14f)red++;
    }
    var geometry=new List<object>();
    bool grounded=true;
    foreach(var actor in actors)
    {
        var center=actor.Renderer.SceneObject.Bounds.Center;
        camera.WorldPosition=center+facing*160;
        camera.WorldRotation=Rotation.LookAt(-facing);
        for(int i=0;i<8;i++){scene.GameTick(1f/60);camera.RenderToBitmap(image,false);await Task.Delay(70);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,actor.DisplayName.Split(' ')[0]+"-practice.png"),image.ToPng());
        var origin=actor.WorldPosition;
        var floor=scene.Trace.Ray(origin+Vector3.Up*12,origin-Vector3.Up*96)
            .IgnoreGameObjectHierarchy(actor.GameObject).WithoutTags("trigger").Run();
        grounded &= floor.Hit && MathF.Abs(origin.z-floor.EndPosition.z)<1;
        geometry.Add(new {center=center.ToString(),skin=actor.Renderer.SceneObject.GetType().Name,actor.Renderer.Enabled,
            floor.Hit,ground=floor.GameObject?.Name,gap=origin.z-floor.EndPosition.z,
            facing=actor.Renderer.WorldRotation.Forward.ToString()});
    }
    camera.WorldPosition=focus+facing*distance;
    camera.WorldRotation=Rotation.LookAt(-facing);
    var wall=new GameObject(false,"Occluder").Components.Create<BoxCollider>();
    wall.WorldPosition=(camera.WorldPosition+focus)*.5f;
    wall.WorldRotation=camera.WorldRotation;
    wall.Static=true;
    wall.Scale=new Vector3(8,1200,500);
    wall.GameObject.Enabled=true;
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    var hit=scene.Trace.Ray(camera.WorldPosition,focus).Run().GameObject?.Name;
    int hidden=Draw();
    // Exercise the real sightline budget without spawning dozens of extra NPCs.
    var tags=(System.Collections.IList)hud.GetType().GetField("healthTags",privateInstance).GetValue(hud);
    var paint=hud.GetType().GetMethod("DrawVisibleTags",privateInstance);
    var tagType=tags.GetType().GetGenericArguments()[0];
    int Crowd(int blocked,int clear)
    {
        tags.Clear();
        for(int i=0;i<blocked+clear;i++)
        {
            var point=i<blocked ? focus : Vector3.Lerp(camera.WorldPosition,focus,.25f);
            // Synthetic sort keys put every obstructed candidate first.
            tags.Add(System.Activator.CreateInstance(tagType,new object[]{
                a.GameObject,point,point+Vector3.Up,new Vector2(640,360),"Trooper",2,100f,100f,(float)i,0,"trooper",0}));
        }
        return (int)paint.Invoke(hud,new object[]{camera,1f});
    }
    bool crowd=Crowd(24,1)==1 && Crowd(0,25)==24 && Crowd(46,2)==1 && Crowd(48,1)==0;
    tags.Clear();
    var barrier=wall.WorldPosition.ToString();
    wall.GameObject.DestroyImmediate();
    var pawn=new GameObject(false,"Foreground player");
    pawn.Tags.Add("player");
    var hull=pawn.Components.Create<BoxCollider>();
    hull.Static=true;
    hull.Scale=new Vector3(20,20,20);
    var body=a.Renderer;
    var top=body.WorldTransform.PointToWorld(body.Model.Bounds.Center).WithZ(body.SceneObject.Bounds.Maxs.z+7);
    pawn.WorldPosition=(camera.WorldPosition+top)*.5f;
    pawn.Enabled=true;
    for(int i=0;i<3;i++)scene.GameTick(1f/60);
    int foreground=Draw();
    pawn.Enabled=false;
    pawn.WorldPosition=camera.WorldPosition;
    pawn.Enabled=true;
    for(int i=0;i<3;i++)scene.GameTick(1f/60);
    int firstPerson=Draw();
    return new{Ready=true,Passed=shopCover && crowd && grounded && visible==2 && hidden==0 && foreground==1 && firstPerson==2 && ivory>100 && red>100,shopCover,crowd,grounded,visible,hidden,foreground,firstPerson,ivory,red,geometry,hit,eye=camera.WorldPosition.ToString(),barrier,
        actors=actors.Select(x=>new{x.DisplayName,x.Health,x.MaxHealth,tint=x.Renderer.Tint.ToString(),groups=x.Renderer.BodyGroups.ToString(),render=x.Renderer.SceneObject?.Bounds.ToString(),model=x.Renderer.Model.Name,body=x.Renderer.WorldPosition.ToString(),size=x.Renderer.Model.Bounds.Size.ToString(),pos=x.WorldPosition.ToString()}).ToArray()};
}
finally{scene.Destroy();}

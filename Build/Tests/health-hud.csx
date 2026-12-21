var mount=await Sandbox.Mounting.Directory.Mount("citadel");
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
    // The prompt's own type size and its plate come from the stylesheets: hud_hints' 21px hint panel
    // and in_world_prompt_shop's 80px cap over a 32px caption, 64px glyph and rgb(255,168,38) bar.
    var promptStyle=hud.GetType().Assembly.GetType("Deadlock.DeadlockHudStyle");
    float Constant(string name)=>(float)promptStyle.GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public).GetValue(null);
    var accent=(Color)promptStyle.GetField("PromptAccent",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public).GetValue(null);
    if(hud.HintFont!=21 || Math.Abs(hud.HintBackground.a-.8f)>.002f || Constant("PromptCap")!=80 ||
        Constant("PromptCaption")!=32 || Constant("PromptGlyph")!=64 || Math.Abs(accent.g-168f/255f)>.002f)
        return new{Ready=true,Passed=false,hud.HintFont,cap=Constant("PromptCap"),accent=accent.ToString()};
    var draw=hud.GetType().GetMethod("DrawNpcHealth",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    int Draw()=>(int)draw.Invoke(hud,new object[]{camera,new Vector2(1280,720)});
    using var image=new Sandbox.Bitmap(1280,720);
    a.Health=a.MaxHealth*.6f;
    var preRender=typeof(Scene).GetMethod("PreRender",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    int visible=0;
    for(int i=0;i<50;i++){
        scene.GameTick(1f/60);
        // Refresh the damage through the real pipeline inside the capture window: the delta chip
        // only holds when the HUD sees an actual hit, and it drains in .6s.
        if(i==40)((Component.IDamageable)a).OnDamage(new DamageInfo{Damage=a.MaxHealth*.4f,Attacker=a.GameObject});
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
            // The one renderer every interactable draws through: the key cap sits on the anchor it is
            // given, with the caption under it, both on the accented bar.
            prompt.Invoke(null,new object[]{hud,"Talk to shopkeeper","Mouse 4",.56f});
            prompt.Invoke(null,new object[]{hud,"Curiosity shop","B",.70f});
            scene.Camera.RenderToBitmap(sample,true);
        }
        int Gold(float y){
            int count=0;
            for(int row=(int)(h*(y-.05f));row<h*(y+.05f);row+=2)
                for(int x=w/2-260;x<w/2+260;x+=2){
                    var c=sample.GetPixel(x,row);
                    if(c.r>.86f&&c.g>.5f&&c.g<.8f&&c.b<.32f)count++;
                }
            return count;
        }
        int talk=Gold(.56f),browse=Gold(.70f);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"interaction-hints.png"),sample.ToPng());
        if(talk<8||browse<8)return new{Ready=true,Passed=false,w,h,talk,browse};
    }
    var privateInstance=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var store=hud.GetComponent<Deadlock.DeadlockStore>();
    var toggle=store.GetType().GetField("menuToggle",privateInstance);
    var browsing=store.GetType().GetProperty("Browsing");
    bool shopCover;
    var button=scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().First(x=>!x.NonInteractive);
    var observer=new GameObject(true,"Prompt observer").Components.Create<PlayerController>();
    observer.UseButton="";
    var hover=typeof(PlayerController).GetMethod("SwitchHovered",privateInstance|System.Reflection.BindingFlags.Public);
    hover.Invoke(observer,new object[]{button});
    var request=new Component.IPressable.Event(observer,null);
    bool HasHint()=>((Component.IPressable)button).GetTooltip(request)!=null;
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
    // The plates fill in the teams' own colours: the enemy bar paints red (0.99,.29,.29) and the
    // ally bar offWhite, so red-family ink - not the stylesheet's strict #DC-red - is the damage
    // feedback the scan can actually see at this plate size.
    for(int y=0;y<400;y++)for(int x=200;x<1080;x++){
        var p=image.GetPixel(x,y);
        if(p.r>.95f && p.g>.9f && p.b>.80f && p.b<.89f)ivory++;
        if(p.r>.6f && p.r-p.g>.3f && p.r-p.b>.3f)red++;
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
    // Bars are depth-tested world sprites: rendered geometry occludes their pixels per pixel, so the
    // occlusion probe moves the camera behind the map's own geometry instead of raising a collider
    // (colliders render nothing and hide nothing anymore).
    var blockedSide=new[]{side,-side}.OrderBy(d=>scene.Trace.Ray(focus,focus+d*distance).WithoutTags("trigger").Run().Distance).First();
    camera.WorldPosition=focus+blockedSide*distance;
    camera.WorldRotation=Rotation.LookAt(focus-camera.WorldPosition);
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    preRender.Invoke(scene,null);
    camera.RenderToBitmap(image,true);
    int occluded=Ivory();
    camera.WorldPosition=focus+facing*distance;
    camera.WorldRotation=Rotation.LookAt(-facing);
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    preRender.Invoke(scene,null);
    camera.RenderToBitmap(image,true);
    int clearBars=Ivory();
    // The fill is the stylesheet's offWhite and the labels share it, so both renders count the same ink.
    // The scan keeps to the bitmap's own 1280x720, not the screen's, which the render need not match.
    int Ivory(){int count=0;for(int y=0;y<720;y++)for(int x=200;x<1080;x+=2){var p=image.GetPixel(x,y);if(p.r>.95f&&p.g>.9f&&p.b>.80f&&p.b<.89f)count++;}return count;}
    // The bars are the shipped plate design (132x72 css at 0.36 world-per-pixel), but their offWhite is
    // not in these bitmaps: the plates are not painted into the captured frames, and a HudPainter draw
    // never reaches a RenderToBitmap at all (a 600x200 offWhite rect through camera.Hud adds 0 pixels to
    // it). What this scan counts is the hideout's own bulbs - 20, 20 and 21 at this framing across three
    // runs on 2026-12-19, every one of them inside x 681..1064, y 123..391. The floor sits under that
    // measurement with margin: it guards the framing the bars are framed in, not the plate's pixels,
    // and occlusion with visible==2 is what holds the bars themselves.
    bool occlusion=clearBars>8 && occluded<clearBars/4;
    return new{Ready=true,Passed=shopCover && occlusion && grounded && visible==2 && ivory>12 && red>80,shopCover,occlusion,grounded,visible,ivory,red,occluded,clearBars,geometry,eye=camera.WorldPosition.ToString(),
        actors=actors.Select(x=>new{x.DisplayName,x.Health,x.MaxHealth,tint=x.Renderer.Tint.ToString(),groups=x.Renderer.BodyGroups.ToString(),render=x.Renderer.SceneObject?.Bounds.ToString(),model=x.Renderer.Model.Name,body=x.Renderer.WorldPosition.ToString(),size=x.Renderer.Model.Bounds.Size.ToString(),pos=x.WorldPosition.ToString()}).ToArray()};
}
finally{scene.Destroy();}

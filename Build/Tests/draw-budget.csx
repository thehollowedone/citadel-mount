// The frame's two measured costs, held to the figures the mount's own frame probe reports.
//
// DeadlockPerfProbe logs one line a second with the draw counters, the particle systems the scene runs, and the
// bytes each frame subsystem allocated - the HUD scope among them, measured by DeadlockFrameCost.Measure(
// Scope.Hud ) around DeadlockHudLayer's paint. docs/performance.md is the note those numbers go into: §1 is the
// line's format (its sample reads "0 B/frame allocated" and "214 particle systems" on a still Midtown load), §3.5
// makes the particle count the covariate a frame-time change is judged against, and §5 records that no drawn
// frame has been measured yet. This case measures both and holds the particle count to the census of the map's
// own info_particle_system entities, since the scene cannot run more systems than the map placed.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    // Midtown, because that is the map the performance note's line and its memory case are written for.
    var map=new GameObject(true,"Budget map").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    var camera=new GameObject(true,"Budget view").Components.Create<CameraComponent>();
    camera.IsMainCamera=true;
    var floor=new GameObject(true,"Budget floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);
    var errors=new List<string>();

    // 1. The particle systems a still load runs. The probe counts the effects DeadlockParticleLights holds active;
    //    the map's own info_particle_system entities are the ceiling, measured from the map rather than assumed.
    var placed=scene.GetAllComponents<Deadlock.DeadlockEntity>().Count(e=>e.IsValid()&&e.Classname=="info_particle_system");
    Tick(40);
    var effects=scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().Where(e=>e.IsValid()&&e.Active).ToArray();
    // The maps place systems the mount starts, plus the handful gameplay spawns (camps, orbs, a hero's casts).
    const int SpawnedByPlay=64;
    if(placed==0)errors.Add("the map placed no info_particle_system entities, so the particle count has no ceiling to hold to");
    if(effects.Length>placed+SpawnedByPlay)
        errors.Add($"the still load runs {effects.Length} particle systems over the {placed} the map placed: something is spawning effects every frame - look at DeadlockParticleEffect's start paths and the frame line in DeadlockPerfProbe");
    if(effects.Any(e=>!e.IsPlaying)&&effects.Length>0)
    {
        // A system that is neither playing nor asleep is a simulation the probe's line would count as running.
        var stuck=effects.Count(e=>!e.IsPlaying);
        if(stuck>effects.Length/2)errors.Add($"{stuck} of {effects.Length} active particle systems are not playing: the scene is holding simulations nothing started");
    }

    // 2. The HUD's own per-frame allocation, measured around its paint exactly where the probe measures it. The
    //    layer is a scene system; its Draw is private and hooked at FinishUpdate, and the harness's ticks do not
    //    draw, so the paint is called here as the stage would call it.
    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var layer=scene.GetSystem<Deadlock.DeadlockHudLayer>();
    if(layer is null)return new{Ready=false,reason="no DeadlockHudLayer in this scene"};
    var heroGo=new GameObject(false,"Budget hero"){WorldPosition=new Vector3(0,0,8001)};
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_kelvin";
    heroGo.Enabled=true;
    for(var i=0;i<60&&hero.Data is null;i++)Tick(1);
    if(hero.Data is null)return new{Ready=false,hero=hero.Hero};
    Tick(5);
    var draw=layer.GetType().GetMethod("Draw",inst);
    if(draw is null)return new{Ready=true,Passed=false,reason="DeadlockHudLayer has no Draw to measure"};
    var paint=(Action)Delegate.CreateDelegate(typeof(Action),layer,draw);
    // The camera resets its HUD command list once per frame (CameraComponent.ISceneStage.Start), which clears the
    // recorded entries and the painter's instance tables and keeps their capacity. Painted without that reset, the
    // frames of a window accumulate into one frame's list and the case measures the list growing, not the paint.
    var hudList=camera.HudCommandList;
    void Frame(){ hudList.Reset(); paint(); }
    // The paint draws nothing while the scene is the editor's, has no camera, or has no local hero; each is said
    // rather than measured, so a zero here is never mistaken for an allocation-free HUD.
    if(scene.IsEditor)return new{Ready=true,Passed=false,reason="the scene is the editor's, so the HUD paint returns before drawing"};
    if(scene.Camera is null||!scene.Camera.IsValid())
        return new{Ready=true,Passed=false,reason="the scene has no camera, so the HUD paint returns before drawing"};
    // Warm up: textures, glyphs and cached labels are painted once.
    try { for(var i=0;i<10;i++)Frame(); }
    catch(Exception e) { return new{Ready=true,Passed=false,reason="the HUD paint threw, so nothing could be measured: "+e.GetType().Name+" "+e.Message}; }
    var soulsTextField=layer.GetType().GetField("soulsText",inst);
    if(soulsTextField is null||soulsTextField.GetValue(layer) is not string)
        return new{Ready=true,Passed=false,reason="the HUD paint never reached the souls counter, so nothing was drawn to measure"};
    long Window(int frames)
    {
        var start=GC.GetAllocatedBytesForCurrentThread();
        for(var i=0;i<frames;i++)Frame();
        return (GC.GetAllocatedBytesForCurrentThread()-start)/frames;
    }
    const int windowFrames=60;
    var first=Window(windowFrames);
    var second=Window(windowFrames);
    // docs/performance.md §1 prints the probe's hud scope on its frame line and §5 records that no drawn frame has
    // been measured, so the budget below is the note's 0 B/frame plus the room the paint is known to need every
    // frame: the four ability-key labels it rebuilds per frame and the souls counter's nine text passes. 8 KiB a
    // frame is a page of slack over that; a run above it is a real regression and its measured number belongs in
    // the note.
    const long HudFrameCeiling=8192;
    if(first>HudFrameCeiling)
        errors.Add($"the HUD allocates {first} B/frame (budget {HudFrameCeiling}): something in the paint builds a string, a list or a lookup every frame - look at DeadlockHudLayer.Draw's panels and DeadlockAbilityRow's key labels. If that is the paint's real cost rather than a new allocation, record it in docs/performance.md §1 and move this budget to it");
    if(second>first*1.1+64)
        errors.Add($"the HUD's second second of frames allocates {second} B/frame against {first} B/frame in the first: the paint is growing with what it shows, which is the cost docs/performance.md §4.3 says to watch");

    heroGo.Destroy();
    return new{Ready=true,Passed=errors.Count==0,errors,map="dl_midtown",placedSystems=placed,
        particleSystems=effects.Length,playing=effects.Count(e=>e.IsPlaying),
        hudBytesPerFrameA=first,hudBytesPerFrameB=second,hudBudget=HudFrameCeiling,frames=windowFrames};
}
finally{scene.Destroy();}

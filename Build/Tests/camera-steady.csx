// The shot a possessed player sees moves the way their input does, frame by frame.
//
// HeroPossession.ICameraModifier.ModifyCamera is the only writer of the possessed view: the place comes from the
// hero's own transform at its camera height, the look from the possessor pawn's PlayerController.EyeAngles, and the
// view sits on the hero's shoulder and back from there. Anything that also moves the hero's body, the pawn's or the
// view - a ride that leaves the pawn off the hero, a second camera writer, a trace that shortens on a stale pivot -
// shows up here as a frame where the camera steps back, the aim jumps, or the view leaves the shoulder the hero's
// own numbers name.
//
// The camera component's own transform is part of the shot, not a separate concern: Scene.UpdateDefaultListener takes
// the player's ears from it, and the engine's player pass leaves it on the pawn, so a shot that moves while the
// component stays behind is a player hearing the spawn point. It is read here every frame, and the look is probed
// by turning the pawn's eyes on their own, which the hero's copied angles cannot answer for.
//
// A session has no keyboard, so the walk is scripted: the possession's own BuildHostInput copies the pawn's eye
// angles onto the hero every frame, and the move axis a user command would carry is set on the input it returns.
// Then the frame is the production one - the hero's Simulate, the scene's own tick, and ModifyCamera - read back.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var camera=new GameObject(true,"Possessed view").Components.Create<CameraComponent>();
    camera.IsMainCamera=true;
    var floor=new GameObject(true,"Camera floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(0,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    Tick(3);

    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var possessionType=typeof(Deadlock.HeroPossession);
    var heroGo=new GameObject(false,"Camera hero"){WorldPosition=new Vector3(0,0,8001)};
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_kelvin";
    heroGo.Enabled=true;
    var possession=heroGo.Components.Create<Deadlock.HeroPossession>();
    var pawn=new GameObject(true,"Camera pawn"){WorldPosition=new Vector3(0,0,8001)};
    var controller=pawn.Components.Create<PlayerController>();
    pawn.NetworkSpawn(true,null);
    Tick(2);
    for(var i=0;i<60&&(hero.Data is null||!hero.Controller.IsValid());i++)Tick(1);
    if(hero.Data is null||!hero.Controller.IsValid())return new{Ready=false,hero=hero.Hero};
    var errors=new List<string>();

    // The possession is applied the way a peer applies it from the synced possessor.
    possessionType.GetProperty("Possessor")?.SetValue(possession,pawn);
    possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
    Tick(3);
    if(!possession.IsPossessed)
        return new{Ready=true,Passed=false,reason="the hero was not possessed, so there is no possessed shot to read"};
    var buildHostInput=possessionType.GetMethod("BuildHostInput",inst);
    var modifier=(ICameraModifier)possession;
    // Land and settle first, so frame one of the script is a walking frame.
    for(var i=0;i<20;i++){Tick(1);hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Move=new Vector2(1,0)},1f/60);}

    // A steady turn to the left at 0.75 degrees a frame with the forward key held: every frame's input is a
    // continuation of the last, so the view has to be too.
    const int frames=60;
    const float yawStep=.75f;
    var yaw0=controller.EyeAngles.yaw;
    var heroAt=new Vector3[frames];
    var shotAt=new Vector3[frames];
    // The camera component's transform, which is where the scene reads the player's ears.
    var earsAt=new Vector3[frames];
    var yawAt=new float[frames];
    var pitchAt=new float[frames];
    var facingAt=new Vector3[frames];
    for(var i=0;i<frames;i++)
    {
        controller.EyeAngles=new Angles(0f,yaw0+yawStep*(i+1),0f);
        var input=(Deadlock.DeadlockHero.HeroInput)buildHostInput.Invoke(possession,new object[]{hero});
        input.Move=new Vector2(1,0);
        input.Look=default;
        hero.Simulate(input,1f/60);
        Tick(1);
        var shot=default(Sandbox.CameraView);
        modifier.ModifyCamera(camera,ref shot);
        heroAt[i]=hero.WorldPosition;
        shotAt[i]=shot.Position;
        earsAt[i]=camera.WorldPosition;
        yawAt[i]=shot.Rotation.Yaw();
        pitchAt[i]=shot.Rotation.Pitch();
        facingAt[i]=hero.EyeAngles.ToRotation().Forward;
    }

    float Step(float from,float to){var d=(to-from)%360f;return d>180f?d-360f:d<-180f?d+360f:d;}
    // Shoulder and distance are perpendicular offsets from the pivot, so the view sits at their hypotenuse.
    var reach=MathF.Sqrt(hero.CameraShoulder*hero.CameraShoulder+hero.CameraDistance*hero.CameraDistance);
    var walkedBack=new List<int>();
    var aimJumped=new List<int>();
    var offShoulder=new List<int>();
    var doubleWrite=new List<int>();
    var verticalJump=new List<int>();
    var earsAway=new List<int>();
    var earsOffPivot=new List<int>();
    var stalled=new List<int>();
    var slowest=float.MaxValue;
    var pitchMost=0f;
    for(var i=1;i<frames;i++)
    {
        var heroStep=heroAt[i]-heroAt[i-1];
        var along=heroStep.Dot(facingAt[i-1]);
        slowest=MathF.Min(slowest,along);
        // The hero walks the way the input points: a step against the wish direction is a body pushed by something else.
        if(along<-.001f)walkedBack.Add(i);
        if(along<.01f)stalled.Add(i);

        // The aim follows the scripted turn and never reverses; held pitch stays at zero, so no drift there either.
        var turned=Step(yawAt[i-1],yawAt[i]);
        var pitch=MathF.Abs(pitchAt[i]);
        pitchMost=MathF.Max(pitchMost,pitch);
        if(turned<=0f||turned>yawStep*1.5f||pitch>.05f)aimJumped.Add(i);

        // The shot is on the hero's shoulder at its camera height, back along the aim, by the hero's own numbers.
        var pivot=heroAt[i]+Vector3.Up*hero.CameraHeight;
        var rotation=Rotation.FromYaw(yawAt[i]);
        var expected=pivot+rotation.Right*hero.CameraShoulder+rotation.Backward*hero.CameraDistance;
        if(shotAt[i].Distance(expected)>.5f)offShoulder.Add(i);
        // And nothing moves it in or out of the shoulder it was given.
        if(MathF.Abs(shotAt[i].Distance(pivot)-reach)>.5f)offShoulder.Add(i);
        // The step is the hero's own travel plus the swing of the shoulder, and nothing else.
        var allowed=(heroStep.Length+reach*yawStep*MathF.PI/180f)*1.5f+1f;
        if((shotAt[i]-shotAt[i-1]).Length>allowed)doubleWrite.Add(i);
        // Held level: the view stays at the pivot's height rather than riding the body's bob.
        if(MathF.Abs(shotAt[i].z-pivot.z)>.5f)verticalJump.Add(i);

        // The camera component's transform is the shot: Scene.UpdateDefaultListener reads the player's ears from it,
        // so a component left on the pawn is a player hearing where the pawn stands while looking from the hero.
        if(earsAt[i].Distance(shotAt[i])>.05f)earsAway.Add(i);
        if(MathF.Abs(earsAt[i].Distance(pivot)-reach)>.5f)earsOffPivot.Add(i);
    }

    // Walking, not sliding: without real forward travel the monotonic checks below prove nothing.
    if(stalled.Count>frames/4)
        errors.Add($"{stalled.Count} of {frames} frames carried the hero nowhere along the input (slowest {slowest:F3} units); the scripted walk never got going, so the view was not tested");
    if(walkedBack.Count>0)
        errors.Add($"frame {walkedBack[0]} moved the hero against the input (and {walkedBack.Count-1} more): something other than the wish direction is moving the hero - look at DeadlockHero.Simulate/Move and anything that writes the hero's transform");
    if(aimJumped.Count>0)
        errors.Add($"frame {aimJumped[0]} jumped or reversed the aim (and {aimJumped.Count-1} more): the shot must follow the possessor's eye angles one step per frame - look at HeroPossession.ModifyCamera and PlayerController.EyeAngles");
    if(offShoulder.Count>0)
        errors.Add($"frame {offShoulder[0]} put the camera off the hero's shoulder (and {offShoulder.Count-1} more): the view's place is the hero's transform at CameraHeight, CameraShoulder and CameraDistance - look at the traces in HeroPossession.ModifyCamera");
    if(doubleWrite.Count>0)
        errors.Add($"frame {doubleWrite[0]} moved the camera further than the hero's travel plus the shoulder swing (and {doubleWrite.Count-1} more): a second writer is moving the view - look for another ICameraModifier or a camera WorldPosition write");
    if(verticalJump.Count>0)
        errors.Add($"frame {verticalJump[0]} lifted or dropped the camera off the pivot's height (and {verticalJump.Count-1} more): the view is riding something the hero's own numbers do not describe");

    // The ears travel with the hero: a component left where the possession began keeps its distance to the pivot
    // only while the hero stands still.
    var earTravel=(earsAt[frames-1]-earsAt[0]).Length;
    var heroTravel=(heroAt[frames-1]-heroAt[0]).Length;
    // The shoulder swings around the pivot as the aim turns, so the ears' own travel is the hero's plus or minus
    // that arc; a component left where the possession began does not travel at all.
    var earsFollow=heroTravel>0f&&earTravel>heroTravel*.5f;
    if(earsAway.Count>0)
        errors.Add($"frame {earsAway[0]} left the camera component's transform off the shot (and {earsAway.Count-1} more): Scene.UpdateDefaultListener takes the player's ears from it, so they are not where the player is looking - look at the transform writes in HeroPossession.ModifyCamera");
    if(earsOffPivot.Count>0)
        errors.Add($"frame {earsOffPivot[0]} put the camera component off the hero's pivot (and {earsOffPivot.Count-1} more): the player's ears are not riding the hero");
    if(!earsFollow)
        errors.Add($"the camera component travelled {earTravel:F1} units while the hero walked {heroTravel:F1}: the ears stayed behind the hero");

    // The look comes from the pawn's own eye angles and nothing else. They are turned here on their own, after the
    // last frame's copy onto the hero, so a view that read the hero's angles would not move at all.
    controller.EyeAngles=new Angles(0f,controller.EyeAngles.yaw+30f,0f);
    var turnedView=default(Sandbox.CameraView);
    modifier.ModifyCamera(camera,ref turnedView);
    var lookYaw=Step(yawAt[frames-1],turnedView.Rotation.Yaw());
    var lookFromPawn=MathF.Abs(Step(controller.EyeAngles.yaw,turnedView.Rotation.Yaw()))<.5f;
    var earsTurnWith=MathF.Abs(Step(camera.WorldRotation.Yaw(),turnedView.Rotation.Yaw()))<.5f;
    // The hero's angles are still the last frame's copy: the probe only tells the two apart while they differ.
    var heroLookBehind=MathF.Abs(Step(hero.EyeAngles.yaw,turnedView.Rotation.Yaw()))>5f;
    if(!heroLookBehind)
        errors.Add("the hero's own eye angles already carried the turn, so the look probe cannot tell the two apart");
    if(!lookFromPawn||MathF.Abs(lookYaw-30f)>.5f)
        errors.Add($"turning the possessed pawn's eyes 30 degrees moved the view {lookYaw:F2}: the shot's yaw is not the pawn's eye angles - look at HeroPossession.ModifyCamera");
    if(!earsTurnWith)
        errors.Add("the camera component's rotation is not the shot's: the listener does not turn with the view");

    var passed=errors.Count==0;
    pawn.Destroy();
    return new{Ready=true,Passed=passed,errors,possessed=possession.IsPossessed,hero=hero.Hero,frames,
        walked=(heroAt[frames-1]-heroAt[0]).ToString(),slowest=MathF.Round(slowest,3),
        yawSweep=MathF.Round(Step(yawAt[0],yawAt[frames-1]),2),pitchMost=MathF.Round(pitchMost,3),
        firstShot=shotAt[0].ToString(),lastShot=shotAt[frames-1].ToString(),shoulderReach=reach,
        earTravel=MathF.Round(earTravel,1),heroTravel=MathF.Round(heroTravel,1),earsFollow,
        lookYaw=MathF.Round(lookYaw,2),lookFromPawn,heroLookBehind,earsTurnWith};
}
finally{scene.Destroy();}

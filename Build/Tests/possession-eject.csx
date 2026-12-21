// Ejecting a hero gives the player their sandbox back.
//
// A possession parks a pawn: it clears the controller's input and pressing, stops the body's motion, hides the
// renderers, holsters the held weapon, on the host disables every Component.IDamageable on it - the stock
// sandbox Player among them, which is what answers tools, the spawn menu and every sandbox key - and, on the
// possessor's machine, keeps it on the hero's transform so the player's ears ride the hero. HeroPossession.Apply
// takes those and HeroPossession.Restore hands them back. This reads the pawn before and after an eject, after a
// second possession and eject from a hero that has walked off, after the hero is knocked out under the player, and
// after the release that follows the knockout, and requires the state to come back identical every time and the
// ride to be gone.
//
// The handback lands where the player stands: the floor under the hero, not the spot the possession caught the pawn
// on, because the hero crosses the map while the player rides it. The hero's own origin stands a body's height above
// that floor, so a handback row holds the pawn to the hero - directly under it, never above it, and far from the spot
// the possession caught it on once the hero has moved - rather than to the spot it was caught.
//
// The ride is a transform copy of the hero's position and rotation, written on every possessor tick, and never a
// parent: a pawn inside the hero's hierarchy is destroyed with it before any teardown callback runs, so no exit
// could hand the player their pawn back. A row that says the pawn is on the hero therefore asks both halves - its
// parent is not the hero, and its world position is the hero's - and a row that says it is off the hero asks that
// its transform is its own again.
//
// A knockout is not an exit: the pawn takes no damage and rides the hero, so the player goes down with the body and
// comes back with its respawn. Only holding use hands it back, which is the release step 6 reads; the hold itself
// cannot be timed in a headless session, so step 6 asserts what that release is and what a session still has to prove.
//
// The ticks here do not run the possessed hero's own OnUpdate, so the watch is driven the way the live update loop
// drives it (ApplyWatch, and for a knocked-out hero the host's own check, HostTick) and every eject is followed by
// enough frames for the engine's per-frame re-asserts to land before the pawn is read back. The freeze and the ride
// sit behind the possession's local-possessor test, which this session's spawned pawn passes - the eject lands it
// under the hero, which only that branch does - so both are applied here the way that machine's Apply applies them.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Eject map").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    // The map stays parked below; the pawn and the hero stand on this floor far above it.
    var floor=new GameObject(true,"Eject floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);

    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var stat=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
    var possessionType=typeof(Deadlock.HeroPossession);
    var freezeType=possessionType.Assembly.GetType("Deadlock.PawnFreeze");
    // The ride sits behind the same gate the freeze does, inside the same branch of Apply, so the harness reaches
    // both the same way.
    var ridingField=possessionType.GetField("_riding",inst);
    var rideMethod=possessionType.GetMethod("RideHero",inst);
    // The handback rows below judge the landing step Restore puts the pawn on: the floor under the hero. A mount built
    // before that step exists has no such method, and every handback row would then be red for the rule the repository
    // no longer has, so the session stops and says which build it was on instead of blaming the contract.
    var landingMethod=possessionType.GetMethod("Landing",inst);
    if(landingMethod is null)return new{Ready=false,stale=true,
        reason="the installed mount predates the handback under the hero: HeroPossession has no landing step to test"};
    var errors=new List<string>();

    // The pawn the spawn menu hands a player: a controller, the walk mode that crashed behind the old freeze, the
    // stock Player that carries the sandbox's tools, a body to render, and a weapon in hand.
    var pawn=new GameObject(true,"Eject pawn"){WorldPosition=new Vector3(0,0,8001)};
    var controller=pawn.Components.Create<PlayerController>();
    pawn.Components.Create<BoxCollider>();
    pawn.Components.Create<Sandbox.Movement.MoveModeWalk>();
    var bodyGo=new GameObject(true,"Body"){Parent=pawn};
    var skin=bodyGo.Components.Create<SkinnedModelRenderer>();
    skin.Model=Model.Load("mount://citadel/models/npc/trooper/trooper_humanoid.vmdl");
    skin.UseAnimGraph=false;
    var stock=pawn.Components.Create<global::Player>();
    var inventory=pawn.Components.Create<global::PlayerInventory>();
    inventory.Player=stock;
    pawn.NetworkSpawn(true,null);
    Tick(4);
    foreach(var path in new[]{"mount://citadel/entities/weapons/oracle_pulse.prefab",
        "mount://citadel/entities/weapons/ember_lantern.prefab"})
        if(GameObject.GetPrefab(path) is{} prefab&&!inventory.Pickup(prefab,false))errors.Add("the pawn refused "+path);
    Tick(1);
    var held=inventory.Weapons.FirstOrDefault();
    if(held.IsValid())inventory.Switch(held,true);
    else errors.Add("the pawn holds no weapon to compare");
    Tick(2);
    // The spot the possession catches the pawn on. No handback puts it back here once the hero has walked off, so the
    // rows below read it as the spot the handback must leave behind.
    var homeWorld=pawn.WorldPosition;

    var heroGo=new GameObject(false,"Eject hero"){WorldPosition=new Vector3(0,0,8101)};
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_kelvin";
    heroGo.Enabled=true;
    var possession=heroGo.Components.Create<Deadlock.HeroPossession>();
    for(var i=0;i<60&&(hero.Data is null||!hero.Controller.IsValid());i++)Tick(1);
    if(hero.Data is null||!hero.Controller.IsValid())return new{Ready=false,hero=hero.Hero};

    void Possess()
    {
        possessionType.GetProperty("Possessor")?.SetValue(possession,pawn);
        possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
        // The freeze goes on only where the pawn answers to the local connection; a session's spawned pawn answers
        // to the host's, so apply it the way that machine's possession does. Apply reuses and re-hooks a freeze an
        // earlier possession left released, so it is called on every possession, not only the first.
        freezeType?.GetMethod("Apply",stat)?.Invoke(null,new object[]{pawn,possession});
        // The ride is inside that same branch, so it is armed here the way that machine's Apply arms it. Arming is
        // this and nothing else; every Ride() below is the copy alone, so a row reading the pawn off the hero asks
        // whether the ride is still armed and not whether this test can write the pawn's transform.
        ridingField?.SetValue(possession,true);
        Tick(2);
        // Written after the ticks rather than before them: the copy is what the possessor's tick does each frame, and
        // this way the row below reads the pawn on the frame it was written.
        Ride();
    }
    void Ride() => rideMethod?.Invoke(possession,new object[]{pawn});
    // What the release below works from, read the way Restore reads it: where the hero stands, the spot the possession
    // recorded as caught, the landing its own trace finds under the hero, and whether this pawn is the local possessor.
    var probes=new List<string>();
    var landingAt=Vector3.Zero;
    void Eject()
    {
        var caught=possessionType.GetField("_parkedPosition",inst)?.GetValue(possession);
        landingAt=landingMethod.Invoke(possession,new object[]{hero,pawn}) is Vector3 at?at:Vector3.Zero;
        var local=possessionType.GetMethod("IsLocalPossessor",inst)?.Invoke(possession,new object[]{pawn});
        probes.Add("hero "+heroGo.WorldPosition+" pawn "+pawn.WorldPosition+" caught "+caught+" landing "+landingAt+
            " local "+local+" active "+hero.Active);
        possessionType.GetMethod("Release",inst)?.Invoke(possession,null);
        possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
        Tick(10);
    }

    var renderers=pawn.GetComponentsInChildren<ModelRenderer>(true).ToArray();
    var damageables=pawn.GetComponentsInChildren<Component.IDamageable>(true).OfType<Component>().ToArray();
    if(freezeType is null)errors.Add("the possession has no freeze component to apply");
    if(damageables.Length==0)errors.Add("the pawn carries no IDamageable for the possession's shield to take");
    bool FreezeReleased()
    {
        if(freezeType is null||pawn.Components.Get(freezeType) is not Component freeze||!freeze.IsValid())return true;
        return freezeType.GetField("_released",inst)?.GetValue(freeze) is true;
    }
    // Everything a possession may take, read off the pawn rather than off the possession's private state.
    Dictionary<string,string> Snap()
    {
        var s=new Dictionary<string,string>(System.StringComparer.Ordinal);
        var body=controller.Body.IsValid();
        s["input"]=controller.UseInputControls?"on":"off";
        s["pressing"]=controller.EnablePressing?"on":"off";
        s["body"]=body&&controller.Body.Enabled?"on":"off";
        s["motion"]=body&&controller.Body.MotionEnabled?"on":"off";
        // The body still in the physics world, with a dynamic shape to collide with: what a parked body has to be.
        s["solid"]=(body&&controller.Body.PhysicsBody is not null&&
            controller.Body.PhysicsBody.BodyType==PhysicsBodyType.Dynamic)?"yes":"no";
        s["renderers"]=string.Join(",",renderers.Select(r=>r.IsValid()?(r.Enabled?"on":"off"):"gone"));
        // Read from the pawn's own object first: parking disables the renderers, and a disabled renderer has no live
        // scene object to read a tag from, so a count that only looked there read 0 however correct the tag was.
        s["bodytag"]=((pawn.Tags.Has("citadel_possessed_body")?1:0)+renderers.Count(r=>r.IsValid()&&
            r.SceneObject.IsValid()&&r.SceneObject.Tags.Has("citadel_possessed_body"))).ToString();
        s["weapon"]=held.IsValid()&&held.Enabled?"on":"off";
        s["held"]=inventory.ActiveWeapon.IsValid()?inventory.ActiveWeapon.GameObject.Name:"none";
        s["damageables"]=string.Join(",",damageables.Select(c=>c.IsValid()?(c.Enabled?"on":"off"):"gone"));
        s["player"]=stock.IsValid()&&stock.Enabled?"on":"off";
        s["freeze"]=FreezeReleased()?"released":"held";
        s["possessed"]=possession.IsPossessed?"yes":"no";
        // The ride, both halves: the pawn's parent is never the hero, and its world position is the hero's for as
        // long as the possession stands. Only the hero is named, because a pawn put back at the top of the scene
        // reads back with whatever object holds the root.
        s["parent"]=pawn.Parent.IsValid()&&heroGo.IsValid()&&pawn.Parent.Id==heroGo.Id?"hero":"free";
        s["parented"]=pawn.LocalPosition.Distance(pawn.WorldPosition)<=.01f?"no":"yes";
        // Off the possession's own flag rather than off the distance: a pawn handed back under a hero that has not
        // moved stands at the hero's position too, so proximity cannot say whether the ride is still armed. The rows
        // that ask the pawn is on the hero while it is possessed measure that by distance, in steps 1 and 5.
        s["ride"]=ridingField?.GetValue(possession) is true?"on":"off";
        return s;
    }
    void Same(string what,Dictionary<string,string> was,Dictionary<string,string> now)
    {
        foreach(var key in was.Keys)
            if(was[key]!=now[key])errors.Add(what+": "+key+" was "+was[key]+", now "+now[key]);
    }

    // 0. The pawn is playable before anything takes it, so every later comparison has something to hold. The input
    //    probe also says whether this scene's ticks run the control pass that re-asserts a controller's input at all;
    //    step 3 is only judged where they do.
    var before=Snap();
    if(before["input"]!="on"||before["pressing"]!="on"||before["body"]!="on"||before["motion"]!="on"||
        before["solid"]!="yes"||before["weapon"]!="on"||before["player"]!="on"||before["freeze"]!="released"||
        before["possessed"]!="no"||before["bodytag"]!="0"||before["renderers"].Contains("off")||
        before["damageables"].Contains("off"))
        errors.Add("the pawn was not playable before the possession: "+
            string.Join(" ",before.Select(kv=>kv.Key+"="+kv.Value)));
    var tagged=renderers.Any(r=>r.IsValid()&&r.SceneObject.IsValid());
    controller.UseInputControls=false;
    Tick(2);
    var controlPass=controller.UseInputControls;
    controller.UseInputControls=true;

    // Every real release hands the pawn back: nothing of the possession left on it, the ride gone, and the pawn where
    // the player stands. Restore lands it on the floor under the hero, and the hero's own origin stands a body's
    // height above that floor, so this reads the pawn against the hero and never against the spot it was caught on.
    var handbackAt="";
    void HandedBack(string what)
    {
        var now=Snap();
        Same(what,before,now);
        if(now["possessed"]!="no")errors.Add(what+": the hero is still possessed");
        // Kept alongside the position check because a pawn left in the hero's hierarchy reads back under the hero too:
        // a local offset of its own would put it there while its world transform followed the hero.
        if(pawn.Parent.IsValid()&&heroGo.IsValid()&&pawn.Parent.Id==heroGo.Id)
            errors.Add(what+": the pawn is still inside the hero's hierarchy");
        var stoodAt=heroGo.IsValid()?heroGo.WorldPosition:homeWorld;
        handbackAt=what+": pawn "+pawn.WorldPosition+" hero "+stoodAt+" landing "+landingAt;
        // The landing trace is vertical, so the hero's own x and y is where the pawn has to stand.
        var flat=new Vector3(pawn.WorldPosition.x-stoodAt.x,pawn.WorldPosition.y-stoodAt.y,0f).Length;
        if(flat>2f)
            errors.Add(what+": the pawn was handed back at "+pawn.WorldPosition+" and the hero stands at "+stoodAt+
                ", so the handback did not follow the hero");
        // And at the point the release's own landing found, give or take the frames between the handback and this read:
        // the hero is still in the air over this floor, so both of them fall a little before the row is read.
        if(pawn.WorldPosition.Distance(landingAt)>32f)
            errors.Add(what+": the pawn was handed back at "+pawn.WorldPosition+" and the release landed it at "+
                landingAt+", which is not where the release put it");
        // The old contract, and the one this row now says no to: wherever the hero has walked to, the pawn has to be
        // with it rather than back at the spot the possession caught it on. Flat, like the row above: the hero spawns
        // in the air over this floor and is still falling at the read, so its height above the caught spot says
        // nothing about whether it walked off it.
        var walked=new Vector3(stoodAt.x-homeWorld.x,stoodAt.y-homeWorld.y,0f).Length;
        var kept=new Vector3(pawn.WorldPosition.x-homeWorld.x,pawn.WorldPosition.y-homeWorld.y,0f).Length;
        if(walked>64f&&kept<=64f)
            errors.Add(what+": the pawn was handed back at the spot the possession caught it on ("+homeWorld+
                ") while the hero stands at "+stoodAt);
        if(pawn.LocalPosition.Distance(pawn.WorldPosition)>.01f)
            errors.Add(what+": the pawn is still offset by a parent's transform");
    }

    // 1. What a possession takes, it must actually take - or the eject below proves nothing.
    Possess();
    var parked=Snap();
    if(parked["possessed"]!="yes")errors.Add("the hero is not possessed");
    // The ride is what puts the player's ears and view on the hero; without it every handback row below is a
    // comparison of a pawn that never left the ground.
    if(pawn.Parent.IsValid()&&heroGo.IsValid()&&pawn.Parent.Id==heroGo.Id)
        errors.Add("the possession parented the pawn into the hero: a pawn in the hero's hierarchy is destroyed "+
            "with it before any teardown callback can hand it back");
    if(heroGo.IsValid()&&pawn.WorldPosition.Distance(heroGo.WorldPosition)>1f)
        errors.Add("the possession did not ride the pawn onto the hero: the pawn is at "+pawn.WorldPosition+
            " and the hero at "+heroGo.WorldPosition+", so this peer is not the possessor's machine");
    if(parked["freeze"]!="held")errors.Add("no freeze was put on the possessor's pawn");
    foreach(var key in new[]{"input","pressing","motion","weapon","player","renderers","damageables"})
        if(parked[key]==before[key])errors.Add("possessing the hero left "+key+" as it was ("+parked[key]+")");
    // The tag is what keeps the parked body out of the possessor's own view; a model-less renderer has no scene
    // object to tag, so this only says anything where the pawn draws something.
    if(tagged&&parked["bodytag"]==before["bodytag"])errors.Add("the parked pawn's body was not tagged off");

    // 2. The eject. Which is where the player is: input, tools, body, weapon and every damageable back, the pawn off
    //    the hero and standing under it.
    Eject();
    var after=Snap();
    HandedBack("eject");

    // 3. And nothing re-takes the pawn once it is handed back: clear the input the way a lost focus would and let
    //    the engine's own control pass put it back. That pass is Player.OnControl, on the stock sandbox Player - a
    //    freeze still hooked, or a Player the possession left disabled, never brings it back. Pressing is not
    //    re-asserted per pass (only the eject restores it), so it is compared in the snapshot above.
    controller.UseInputControls=false;
    Tick(3);
    var answersAgain=controller.UseInputControls;
    if(controlPass&&!answersAgain)errors.Add("the pawn stopped answering its controller after the eject");
    controller.UseInputControls=true;

    // 4. A second possession takes what the first did, and a second eject leaves what the first left - from a hero
    //    that has walked off since it caught the pawn, which is the case the handback follows the hero for. Four
    //    hundred units along the floor is well outside the row's tolerance, so a pawn put back where the possession
    //    caught it fails here.
    Possess();
    Same("possess again",parked,Snap());
    heroGo.WorldPosition+=new Vector3(400,0,0);
    Tick(2);
    Ride();
    Eject();
    Same("eject again",after,Snap());
    HandedBack("eject again");

    // 5. A knockout is not an exit. The pawn takes no damage and rides the hero, so the player goes down with the
    //    body and comes back with its respawn - possessed, parked, still on the hero's transform, and with the
    //    sandbox still taken from them. The host tick is where the old contract let go of the hero on KnockedOut; it
    //    runs here as the live update loop runs it.
    Possess();
    Same("possess before the knockout",parked,Snap());
    ((Component.IDamageable)hero).OnDamage(new DamageInfo{Damage=hero.MaxHealth*1000,Attacker=hero.GameObject,
        Position=hero.WorldPosition});
    Tick(1);
    var knocked=hero.KnockedOut;
    if(!knocked)errors.Add("the hero did not fall, so the knockout check was never reached");
    possessionType.GetMethod("HostTick",inst)?.Invoke(possession,null);
    possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
    Tick(10);
    // The possessor's tick is not this scene's to run, so the copy is written once more here without re-arming the
    // ride: a knockout that let go of it leaves the pawn where it stands and fails the row below.
    Ride();
    var afterKnockout=Snap();
    Same("hero knockout",parked,afterKnockout);
    if(afterKnockout["possessed"]!="yes")
        errors.Add("the hero's knockout ejected the player: a knockout has to leave the possession standing");
    if(pawn.Parent.IsValid()&&heroGo.IsValid()&&pawn.Parent.Id==heroGo.Id)
        errors.Add("the knockout parented the pawn into the hero, so the hero's removal would take the player's pawn with it");
    if(heroGo.IsValid()&&pawn.WorldPosition.Distance(heroGo.WorldPosition)>1f)
        errors.Add("the ride did not survive the knockout: the pawn is at "+pawn.WorldPosition+" and the hero at "+
            heroGo.WorldPosition+", so the player would stand where the hero fell");

    // 6. The hold is the only way out, and it hands back everything the eject does. The hold is timed from
    //    Connection.Down, the source every host verb reads, and a headless session has neither a keyboard nor a user
    //    command to fill it: hotkey-check.csx says as much of every button, and an action set in this scene never
    //    reaches the command (holdSeconds below stays 0 whatever is pressed). So this row asserts the two halves it
    //    can reach - forty host ticks with the hero down and no input leave the possession standing, so nothing but a
    //    release ends it, and that release, the one call the hold makes once its timer passes, hands the pawn back and
    //    stops the timer - and a session has to prove the 0.4 second hold that reaches it.
    var holdField=possessionType.GetField("_ejectHold",inst);
    var holdSeconds=0f;
    for(var i=0;i<40&&possession.IsPossessed;i++)
    {
        possessionType.GetMethod("HostTick",inst)?.Invoke(possession,null);
        Tick(1);
        if(holdField?.GetValue(possession) is float holdFor)
            holdSeconds=Math.Max(holdSeconds,holdFor);
    }
    if(!possession.IsPossessed)
        errors.Add("the knocked-out possession ended without the key being held: the hold is the one way out of a "+
            "knocked-out hero, and nothing in this session could have held it");
    Eject();
    if(holdField?.GetValue(possession) is float stoppedAt&&stoppedAt!=0f)
        errors.Add("the release left the hold timer at "+stoppedAt.ToString("F2")+"s instead of zero, so the next "+
            "hold would start part way to an eject");
    HandedBack("the hold after the knockout");

    pawn.Destroy();
    return new{Ready=true,Passed=errors.Count==0,errors,host=Networking.IsHost,hero=hero.Hero,knocked,
        controlPass,answersAgain,holdSeconds=MathF.Round(holdSeconds,3),caught=homeWorld,handback=handbackAt,probes,
        damageables=damageables.Select(c=>c.IsValid()?c.GameObject.Name+"/"+c.GetType().Name:"gone"),
        renderers=renderers.Length,before,parked,after,afterKnockout};
}
finally{scene.Destroy();}

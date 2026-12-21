// A possession that ends by the hero going away hands the player everything it took.
//
// possession-eject.csx owns the eject and the hero's knockout. The other two ways out are the hero's GameObject
// destroyed under the player and the possession component disabled (a tool removed, a prefab swapped, a scene torn
// down). Both reach HeroPossession.OnDisabled and must leave the pawn as an eject does: input and pressing handed
// back, motion and solid collisions, renderers and their tag, the held weapon, every Component.IDamageable, the
// freeze released, the ride off the hero, the pawn at the spot it was left. A freeze left hooked is the regression
// where a player loses their spawn menu and tools; a pawn left on the hero's transform is the one where the handback
// reports the hero's position as the player's.
//
// The ride is a transform copy of the hero's position and rotation, written on every possessor tick, and never a
// parent, so a hero's GameObject going away cannot take the pawn with it. The rows below fix what the copy still
// owes: the pawn is on the hero while the possession stands - otherwise the destroy row proves nothing, a pawn that
// never moved has nothing to lose - and off the hero's transform, back where it stood, once it ends.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Handback map").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    var floor=new GameObject(true,"Handback floor").Components.Create<BoxCollider>();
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
    var errors=new List<string>();

    // The pawn the spawn menu hands a player: a controller, the walk mode, a body to render, the stock Player that
    // carries the sandbox's tools, and weapons in hand.
    var pawn=new GameObject(true,"Handback pawn"){WorldPosition=new Vector3(0,0,8001)};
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
        s["solid"]=(body&&controller.Body.PhysicsBody is{} physics&&physics.EnableSolidCollisions)?"yes":"no";
        s["renderers"]=string.Join(",",renderers.Select(r=>r.IsValid()?(r.Enabled?"on":"off"):"gone"));
        s["bodytag"]=renderers.Count(r=>r.IsValid()&&r.SceneObject.IsValid()&&
            r.SceneObject.Tags.Has("citadel_possessed_body")).ToString();
        s["weapon"]=held.IsValid()&&held.Enabled?"on":"off";
        s["damageables"]=string.Join(",",damageables.Select(c=>c.IsValid()?(c.Enabled?"on":"off"):"gone"));
        s["player"]=stock.IsValid()&&stock.Enabled?"on":"off";
        s["freeze"]=FreezeReleased()?"released":"held";
        return s;
    }
    void Same(string what,Dictionary<string,string> was,Dictionary<string,string> now)
    {
        foreach(var key in was.Keys)
            if(was[key]!=now[key])errors.Add(what+": "+key+" was "+was[key]+", now "+now[key]);
    }
    // A sandbox key pressed in the stage before the mount's own hook, read in the stage after it: whether it is
    // still down there is exactly whether the sandbox answers to it.
    bool Freed()
    {
        var down=false;
        using var press=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-320,()=>{
            Input.SetLastAction("SpawnMenu",false);
            Input.SetAction("SpawnMenu",true);
        },"Handback","spawn menu press");
        using var read=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-150,()=>{
            down=Input.Down("SpawnMenu");
            Input.Clear("SpawnMenu");
            Input.SetLastAction("SpawnMenu",false);
        },"Handback","spawn menu read");
        Tick(1);
        return down;
    }
    if(!Input.ActionNames.Contains("SpawnMenu",StringComparer.OrdinalIgnoreCase))
        return new{Ready=true,Passed=false,reason="this project defines no SpawnMenu action, so the hands-back-keys check has nothing to press"};

    var before=Snap();
    var stoodAt=controller.Body.WorldPosition;
    if(before["input"]!="on"||before["pressing"]!="on"||before["motion"]!="on"||before["solid"]!="yes"||
        before["weapon"]!="on"||before["player"]!="on"||before["freeze"]!="released"||before["bodytag"]!="0"||
        before["renderers"].Contains("off")||before["damageables"].Contains("off"))
        errors.Add("the pawn was not playable before the possession: "+string.Join(" ",before.Select(kv=>kv.Key+"="+kv.Value)));
    if(!Freed())errors.Add("the spawn menu key does not reach the sandbox before any possession, so the check below cannot show it coming back");

    // The ride's copy alone, unarmed by this call: a row that reads the pawn off the hero is asking whether the
    // possession still armed the ride, not whether this test can write the pawn's transform.
    void Ride(Deadlock.HeroPossession into) => rideMethod?.Invoke(into,new object[]{pawn});

    // One possession, driven the way a peer applies the synced possessor, then the exit under test.
    (GameObject Hero, Deadlock.DeadlockHero HeroComponent, Deadlock.HeroPossession Possession) Possess(string label)
    {
        var heroGo=new GameObject(false,label+" hero"){WorldPosition=new Vector3(0,0,8101)};
        var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint=false;
        hero.Hero="hero_kelvin";
        heroGo.Enabled=true;
        var possession=heroGo.Components.Create<Deadlock.HeroPossession>();
        for(var i=0;i<60&&(hero.Data is null||!hero.Controller.IsValid());i++)Tick(1);
        if(hero.Data is null||!hero.Controller.IsValid()){errors.Add(label+": the hero never loaded");return (null,null,null);}
        possessionType.GetProperty("Possessor")?.SetValue(possession,pawn);
        possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
        // The freeze goes on only where the pawn answers to the local connection; a session's spawned pawn answers
        // to the host's, so apply it the way that machine's possession does.
        if(freezeType is null||pawn.Components.Get(freezeType) is not Component freeze||!freeze.IsValid())
            freezeType?.GetMethod("Apply",stat)?.Invoke(null,new object[]{pawn,possession});
        // The ride is inside that same branch, so it is armed here the way that machine's Apply arms it, then
        // written the way its possessor tick writes it.
        ridingField?.SetValue(possession,true);
        Tick(2);
        Ride(possession);
        if(!possession.IsPossessed)errors.Add(label+": the hero is not possessed, so the exit below proves nothing");
        // The ride is the discriminator the destroy below rests on: a pawn still standing where the possession
        // caught it has nothing to lose when the hero's GameObject goes, so that row would pass for free.
        if(heroGo.IsValid()&&pawn.WorldPosition.Distance(heroGo.WorldPosition)>1f)
            errors.Add(label+": the possession did not ride the pawn onto the hero - the pawn is at "+
                pawn.WorldPosition+" and the hero at "+heroGo.WorldPosition+", so the destroy below proves nothing");
        var parked=Snap();
        if(parked["freeze"]!="held")errors.Add(label+": no freeze was put on the possessor's pawn");
        foreach(var key in new[]{"input","pressing","motion","weapon","player","renderers","damageables"})
            if(parked[key]==before[key])errors.Add(label+": possessing the hero left "+key+" as it was ("+parked[key]+")");
        return (heroGo,hero,possession);
    }
    void HandedBack(string label)
    {
        // Nothing points the hero's teardown at the pawn now that the ride is a transform copy, so a pawn gone with
        // it is a pawn something parented into the hero.
        if(!pawn.IsValid())
        {
            errors.Add(label+": the player's pawn went with the hero's GameObject - only a pawn in the hero's "+
                "hierarchy is destroyed with it, and the ride never parents");
            return;
        }
        var now=Snap();
        Same(label,before,now);
        // The pawn answers its own controller again: the pass that re-asserts input has nothing left to fight.
        controller.UseInputControls=false;
        Tick(3);
        if(!controller.UseInputControls)errors.Add(label+": the pawn stopped answering its controller");
        controller.UseInputControls=true;
        // And the sandbox's keys are the player's again - a freeze left hooked is what took the tools away.
        if(!Freed())errors.Add(label+": a sandbox key is still taken from the player after the possession ended");
        if(controller.Body.IsValid()&&controller.Body.WorldPosition.Distance(stoodAt)>2f)
            errors.Add(label+": the pawn was handed back at "+controller.Body.WorldPosition+" instead of where it stood ("+stoodAt+")");
        // The ride comes off with everything else: a pawn still carrying a parent's transform is not the one Restore
        // put back, and the position above cannot tell the two apart.
        if(pawn.LocalPosition.Distance(pawn.WorldPosition)>.01f)
            errors.Add(label+": the pawn is still offset by a parent's transform after the handback");
    }

    // 1. The hero's GameObject destroyed under the player, the way a tool removal or a prefab swap reaches it.
    var first=Possess("Removed");
    if(first.Hero is null)return new{Ready=true,Passed=false,errors};
    var heroName=first.HeroComponent.Hero;
    first.Hero.Destroy();
    Tick(6);
    if(first.Possession.IsValid())errors.Add("removed: the possession survived its hero");
    HandedBack("removed");

    // 2. The possession component disabled under a live hero: a prefab or scene change that keeps the hero.
    var second=Possess("Disabled");
    if(second.Hero is null)return new{Ready=true,Passed=false,errors};
    second.Possession.Enabled=false;
    Tick(6);
    var disabledReleased=!second.Possession.IsPossessed;
    if(!disabledReleased)errors.Add("disabled: the possession still holds the pawn while disabled");
    HandedBack("disabled");

    var freed=Freed();
    pawn.Destroy();
    return new{Ready=true,Passed=errors.Count==0,errors,host=Networking.IsHost,hero=heroName,
        disabledReleased,freed,
        damageables=damageables.Select(c=>c.IsValid()?c.GameObject.Name+"/"+c.GetType().Name:"gone"),
        renderers=renderers.Length,before};
}
finally{scene.Destroy();}

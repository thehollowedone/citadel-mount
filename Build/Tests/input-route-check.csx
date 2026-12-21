// Q and 1-4 on a possessed hero: what each press reaches, and what it must not.
//
// The mount takes the sandbox's own actions off those keys every frame (HeroBinds.SuppressSandboxInput, from the
// PawnFreeze hook at Stage.StartUpdate -300). That clear is ahead of every reader in the frame: Scene.SharedTick
// signals StartUpdate first, then runs the components - Player.OnControl is a PreInput there, and it is what reads
// the hotbar's Slot actions - and only then builds the user command; the HUD panels, SpawnMenuHost among them, tick
// after the whole scene update. So a press is injected here in the stage before the mount's hook and read back in
// the stage after it, which is the last point before the sandbox's own readers see it. The hero's melee and
// signature entries are driven directly, because a session with no keyboard never reports a held key.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Key stage").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    // The map stays parked below; every press here is read on this floor far above it.
    var floor=new GameObject(true,"Key floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);

    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var stat=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
    var binds=typeof(Deadlock.HeroBinds);
    var parse=binds.GetMethod("Parse",stat);
    var errors=new List<string>();
    string[] Bound(string key)=>(Input.Keyboard.GetBoundActions(new List<string>{key})??[]).Select(a=>a.Name).ToArray();
    bool Exists(string name)=>Input.ActionNames.Contains(name,StringComparer.OrdinalIgnoreCase);
    (string[] Actions,string[] Keys) Verb(string name)
    {
        var verb=binds.GetField(name,stat)?.GetValue(null);
        if(verb is null){errors.Add(name+" verb missing");return ([],[]);}
        return (ValueTuple<string[],string[]>)parse.Invoke(null,new[]{verb});
    }
    // The sandbox actions the mount takes off its keys, resolved against this project's own action table: the
    // stock Sandbox names are absent from a project that never defined them, and only the rest are ever cleared.
    var suppressed=((string[])binds.GetField("SandboxActions",stat)?.GetValue(null)??[])
        .Where(Exists).ToArray();

    // 1. Q, as the project binds it. The engine's own binding of the key is what the sandbox answers to, and a hero
    //    reads the same key as a physical button - so both routes have to be shown, the action one shut.
    var q=Bound("q");
    var meleeVerb=Verb("Melee");
    // Recorded, not required: a project that defines no Melee action (stock Sandbox does not) leaves the
    // standalone hero on Attack2. The possessed hero reads the key itself, so its melee is the same everywhere.
    var meleeDefined=Exists("Melee");
    var qRow=new{qActions=q,meleeKeys=meleeVerb.Keys,meleeActions=meleeVerb.Actions,meleeDefined,
        spawnMenu=Exists("SpawnMenu"),suppressed};
    if(!meleeVerb.Keys.SequenceEqual(new[]{"q"})||meleeVerb.Actions.Length!=0)
        errors.Add("the melee verb is not the raw key q");
    if(!Exists("SpawnMenu"))errors.Add("this project has no SpawnMenu action, so the row cannot show it taken away");
    else if(!q.Contains("SpawnMenu",StringComparer.OrdinalIgnoreCase))
        errors.Add("Q is not bound to SpawnMenu, so the row cannot show it taken away");
    if(!suppressed.Contains("SpawnMenu",StringComparer.OrdinalIgnoreCase))
        errors.Add("SpawnMenu is not in the mount's suppressed set");

    // 2. The digits, as the project binds them: Slot1-4 for the hotbar, and the ability verbs on the raw digits.
    var digitRows=new List<object>();
    for(var i=0;i<4;i++)
    {
        var name="Ability"+(i+1);
        var digit=(i+1).ToString();
        var verb=Verb(name);
        var key=Bound(digit);
        digitRows.Add(new{verb=name,slot=i+1,keys=verb.Keys,actions=verb.Actions,key,keyActions=key});
        if(!verb.Keys.SequenceEqual(new[]{digit})||verb.Actions.Length!=0)errors.Add(name+" is not the raw key "+digit);
        if(!key.Contains("Slot"+digit,StringComparer.OrdinalIgnoreCase))errors.Add(digit+" is not bound to Slot"+digit);
        if(!suppressed.Contains("Slot"+digit,StringComparer.OrdinalIgnoreCase))
            errors.Add("Slot"+digit+" is not in the mount's suppressed set");
    }

    // 2b. The whole verb table, as data. Every verb that carries keys has to resolve to a key the engine knows -
    //     a verb whose convar or default named a button that does not exist would be unreachable, and nothing else
    //     in the suite would say so - and no two verbs may land on one button. Eject carries none on purpose,
    //     because hold-use is the eject. A key joined by '+' is the game's own chord (ALT+1), not a single button,
    //     so only single keys are checked against the keyboard's bindings.
    var verbRows=new List<object>();
    var owners=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
    var allVerbs=(System.Collections.IEnumerable)binds.GetField("All",stat)?.GetValue(null)??new object[0];
    foreach(var verb in allVerbs)
    {
        var name=(string)verb.GetType().GetField("Name").GetValue(verb);
        var bound=(ValueTuple<string[],string[]>)parse.Invoke(null,new[]{verb});
        verbRows.Add(new{verb=name,keys=bound.Item2,actions=bound.Item1});
        if(bound.Item2.Length==0)continue;
        foreach(var key in bound.Item2)
            if(!key.Contains('+')&&Bound(key).Length==0)
                errors.Add("verb "+name+" answers to the key "+key+", which this project binds to no action at all");
        // One verb presses every button it names together, so two verbs share a button only when they share the
        // whole set: alt+1 and plain 1 both list the button 1 and are different presses.
        var presses=string.Join("+",bound.Item2.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));
        if(!owners.TryGetValue(presses,out var list))owners[presses]=list=new List<string>();
        list.Add(name);
    }
    // One button, one verb - except attack and primary, which are the press half and the held half of mouse1.
    foreach(var shared in owners.Where(pair=>pair.Value.Count>1))
    {
        if(shared.Key.Equals("mouse1",StringComparison.OrdinalIgnoreCase)&&
            shared.Value.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).SequenceEqual(new[]{"attack","primary"}))continue;
        errors.Add("the verbs "+string.Join(" and ",shared.Value)+" all answer to "+shared.Key);
    }

    // 3. The unpossessed case. The standalone hero reads its four signatures from the Slot actions, so those
    //    actions cannot be cleared for everyone - and they do not need to be: the hotbar is a panel over a
    //    PlayerInventory, and a hero only reads keys when the scene has no active player pawn of its own.
    var noPawn=!scene.GetAllComponents<PlayerController>().Any(pc=>pc.Active&&pc.Enabled);
    var noHotbar=!scene.GetAllComponents<global::PlayerInventory>().Any(inv=>inv.Network.IsOwner&&inv.ActiveWeapon.IsValid());
    Input.SetLastAction("Slot3",false);
    Input.SetAction("Slot3",true);
    var standaloneSlot=Deadlock.DeadlockHero.HeroInput.FromActions().Signature;
    Input.Clear("Slot3");
    Input.SetLastAction("Slot3",false);
    var unpossessed=new{heroHasNoPawn=noPawn,hotbarHasNoInventory=noHotbar,standaloneSlot};
    if(!noPawn)errors.Add("a player pawn is active, so the standalone hero row cannot be shown");
    if(!noHotbar)errors.Add("a local inventory with a held tool exists before possession");
    if(standaloneSlot!=3)errors.Add("the standalone hero does not read Slot3 as its third signature");

    // 4. A hero, and its own melee: a quick press is the light swing, holding is the heavy one. This is the path
    //    the Q key reaches once the sandbox's action is off it.
    var heroGo=new GameObject(false,"Key hero");
    heroGo.WorldPosition=new Vector3(0,0,8001);
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_kelvin";
    heroGo.Enabled=true;
    Tick(3);
    if(hero.Data is null||!hero.Controller.IsValid())return new{Ready=false,hero=hero.Hero};
    var heroType=typeof(Deadlock.DeadlockHero);
    var phaseField=heroType.GetField("meleePhase",inst);
    var heavyField=heroType.GetField("meleeHeavy",inst);
    var cooldownField=heroType.GetField("meleeCooldown",inst);
    int Phase()=>(int)phaseField.GetValue(hero);
    bool Heavy()=>(bool)heavyField.GetValue(hero);
    void ResetMelee()
    {
        phaseField.SetValue(hero,System.Enum.ToObject(phaseField.FieldType,0));
        cooldownField.SetValue(hero,0f);
        heavyField.SetValue(hero,false);
    }
    // A swing lands the hero and the next press needs it grounded: settle before each probe.
    void Settle(){for(var i=0;i<30;i++)hero.Simulate(default,1f/60);}
    Settle();
    ResetMelee();
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleePressed=true,MeleeHeld=true},1f/60);
    var armed=Phase()==1;
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleeHeld=false},1f/60);
    var tap=Phase()==3&&!Heavy();
    Settle();
    ResetMelee();
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleePressed=true,MeleeHeld=true},1f/60);
    var charged=false;
    for(var i=0;i<40;i++)
    {
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleeHeld=true},1f/60);
        charged|=Phase()==2;
    }
    var holdHeavy=Phase()==3&&Heavy();
    var meleeRow=new{armed,tap,charged,holdHeavy};
    if(!armed)errors.Add("a melee press did not start the swing wind-up");
    if(!tap)errors.Add("a quick melee press did not swing light");
    if(!charged)errors.Add("holding melee did not charge");
    if(!holdHeavy)errors.Add("holding melee did not swing heavy");

    // 5. A possessor, frozen the way a live one's machine freezes it.
    var possession=heroGo.Components.Create<Deadlock.HeroPossession>();
    var pawn=new GameObject(true,"Key pawn");
    pawn.WorldPosition=new Vector3(0,0,8001);
    var pawnController=pawn.Components.Create<PlayerController>();
    pawn.NetworkSpawn(true,null);
    Tick(2);
    var possessionType=typeof(Deadlock.HeroPossession);
    // The digits and the melee are read on a hero that is up: a knocked-out one answers neither, and its respawn
    // would move the hero - and the pawn riding its transform - in the middle of the row.
    if(hero.KnockedOut)hero.GetType().GetMethod("Revive",inst)?.Invoke(hero,new object[]{1f});
    if(hero.KnockedOut)errors.Add("the hero would not stand up");
    possessionType.GetProperty("Possessor")?.SetValue(possession,pawn);
    possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
    Tick(1);
    var freezeType=possessionType.Assembly.GetType("Deadlock.PawnFreeze");
    var freezeField=possessionType.GetField("_freeze",inst);
    object Freeze()
    {
        if(freezeField?.GetValue(possession) is Component existing&&existing.IsValid())return existing;
        return freezeType?.GetMethod("Apply",stat)?.Invoke(null,new object[]{pawn,possession});
    }
    var freezeApplied=Freeze() is Component;
    // The synced reference need not be this peer's instance of the pawn: the possession names it by id, so the
    // same identity the mount holds the possession by is the one this reads.
    var named=possession.Possessor;
    var possessed=possession.IsPossessed&&(named==pawn||(named.IsValid()&&named.Id==pawn.Id));
    if(!possessed)errors.Add("the hero is not possessed");
    if(!freezeApplied)errors.Add("no freeze was applied to the possessor's pawn");
    var parked=!pawnController.UseInputControls&&!pawnController.EnablePressing;

    // 6. The presses. Injected in the stage before the mount's hook, read in the stage after it: whether the
    //    sandbox would see them there is exactly whether the spawn menu opens or the hotbar moves.
    var rows=new List<object>();
    bool Press(string row,string[] keys,bool survives,bool required=true)
    {
        var live=keys.Where(Exists).ToArray();
        var skipped=keys.Where(k=>!Exists(k)).ToArray();
        var seen=new List<object>();
        var ok=true;
        if(live.Length==0)
        {
            // A name this project never defined has nothing to clear; that is only a failure where the row
            // exists to show the key taken away.
            if(required)errors.Add(row+": none of "+string.Join(",",keys)+" is an action here");
            rows.Add(new{row,checkedAgainst=live,skipped,survives,
                checks="nothing to press: this project defines none of these",note="not in this project"});
            return true;
        }
        using var before=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-320,()=>{
            foreach(var key in live){Input.SetLastAction(key,false);Input.SetAction(key,true);}
            seen.Add(new{stage="injected",down=live.Select(k=>Input.Down(k)).ToArray(),
                pressed=live.Select(k=>Input.Pressed(k)).ToArray()});
        },"Key test","Press before the mount takes the keys");
        using var after=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-150,()=>{
            var down=live.Select(k=>Input.Down(k)).ToArray();
            var pressed=live.Select(k=>Input.Pressed(k)).ToArray();
            seen.Add(new{stage="after the mount",down,pressed});
            ok=down.All(d=>d==survives)&&pressed.All(p=>p==survives);
            foreach(var key in live){Input.Clear(key);Input.SetLastAction(key,false);}
        },"Key test","Read after the mount's hook");
        Tick(1);
        rows.Add(new{row,checkedAgainst=live,skipped,
            checks="pressed before the mount's hook, then "+(survives?"still down and pressed":"off in both")+
                " in the stage after it",survives,seen});
        return ok;
    }
    var qShut=Press("q",new[]{"SpawnMenu"},false);
    var menuShut=Press("q block menu",new[]{"Menu"},false,false);
    var menuClosed=!Sandbox.SpawnMenuHost.IsOpen;
    if(!qShut)errors.Add("a Q press survives to the sandbox while possessed");
    if(!menuShut)errors.Add("the other Q action survives to the sandbox while possessed");
    if(!menuClosed)errors.Add("the sandbox spawn menu is open while possessed");

    //    The digits, on the same possessed frame: off the hotbar's actions, and on the hero's own slot.
    var digitsShut=Press("digits",new[]{"Slot1","Slot2","Slot3","Slot4"},false);

    //    The held tool, behind that: a second weapon in a pawn's inventory stays where it was.
    var holder=new GameObject(true,"Key tools");
    var stock=holder.Components.Create<global::Player>();
    var inventory=holder.Components.Create<global::PlayerInventory>();
    inventory.Player=stock;
    foreach(var path in new[]{"mount://citadel/entities/weapons/oracle_pulse.prefab",
        "mount://citadel/entities/weapons/ember_lantern.prefab"})
        if(GameObject.GetPrefab(path) is{} prefab)inventory.Pickup(prefab,false);
    if(inventory.Weapons.FirstOrDefault() is{} first)inventory.Switch(first,true);
    var heldBefore=inventory.ActiveWeapon;
    Press("digits over a hotbar",new[]{"Slot1"},false);
    Tick(2);
    var heldAfter=inventory.ActiveWeapon;
    var toolHeld=heldBefore.IsValid()&&heldAfter.IsValid()&&heldAfter.GameObject==heldBefore.GameObject;
    if(!heldBefore.IsValid())errors.Add("the pawn never held a tool to compare");
    else if(!toolHeld)errors.Add("a digit changed the held tool while possessed");

    //    The hero's own slot behind the digit: signature 1 starts slot 1 and nothing else.
    var timersField=heroType.GetField("signatureTimers",inst);
    var chargesField=heroType.GetField("signatureCharges",inst);
    ResetMelee();
    if(heroType.GetField("abilities",inst)?.GetValue(hero) is{} casting)casting.GetType().GetMethod("Clear").Invoke(casting,null);
    float[] Timers()=>(float[])timersField.GetValue(hero);
    int[] Charges()=>(int[])chargesField.GetValue(hero);
    Array.Clear(Timers());
    Array.Clear(Charges());
    for(var i=0;i<4;i++)Charges()[i]=Math.Max(1,hero.Data.Signatures[i]?.Charges??1);
    var chargesBefore=(int[])Charges().Clone();
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Signature=1},1f/60);
    var slotStarted=Timers()[0]>0f||Charges()[0]<chargesBefore[0];
    var slotSpread=Enumerable.Range(1,3).Where(j=>Timers()[j]>0f||Charges()[j]!=chargesBefore[j]).Select(j=>j+1).ToArray();
    var abilityRow=new{slot=1,started=slotStarted,reached=slotSpread};
    if(!digitsShut)errors.Add("a digit press survives to the sandbox hotbar while possessed");
    if(!slotStarted)errors.Add("the first signature key did not start slot 1");
    if(slotSpread.Length>0)errors.Add("the first signature key reached slot "+string.Join(",",slotSpread));

    // 7. No tools mode. The removed H toggle used to hand the spawn menu key back to the possessor's own tools;
    //    possession now has no state to swap, so the same press is still off a frame later. The only route back
    //    to the sandbox's tools is to eject, which the next section checks hands the pawn its input back.
    Tick(1);
    var heldShut=Press("possessed, second frame",new[]{"SpawnMenu"},false);
    if(!heldShut)errors.Add("the spawn menu key came back while the hero was still possessed");
    // The toggle's three homes: the synced property on the possession, the copy the freeze read each frame, and
    // the tools verb with its citadel_bind_tools convar. None of them is meant to exist any more.
    var anyInstance=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
    var toggleGone=possessionType.GetProperty("SandboxTools",anyInstance)==null
        && freezeType?.GetProperty("SandboxTools",anyInstance)==null
        && binds.GetField("Tools",stat)==null;
    if(!toggleGone)errors.Add("the sandbox-tools toggle still exists on the possession, the freeze or the verbs");

    possessionType.GetMethod("Release",inst)?.Invoke(possession,null);
    possessionType.GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
    Tick(1);
    var restored=pawnController.UseInputControls&&pawnController.EnablePressing;
    if(!restored)errors.Add("ejecting did not hand the pawn its input back");
    // 8. And the sandbox's own keys answer again. Input.Clear lasts one input sample, so there is nothing for the
    //    eject to give back there - what took the keys away was the possession disabling the pawn's stock Player,
    //    the component that answers the spawn menu and the weapon hotbar. If it stayed disabled, this press lands
    //    in a void: the player has no tools and no spawn menu and nothing in the suite said so until now.
    var sandboxBack=Press("after the eject",new[]{"Slot1","SpawnMenu"},true);
    if(!sandboxBack)errors.Add("a sandbox key is still taken after ejecting: the pawn's own Player was left disabled - look at HeroPossession.Restore");
    pawn.Destroy();
    holder.Destroy();

    return new{Ready=true,Passed=errors.Count==0,errors,q=qRow,digits=digitRows,unpossessed,melee=meleeRow,
        possessed,freezeApplied,parked,qShut,menuShut,menuClosed,digitsShut,
        heldTool=heldBefore.IsValid()?heldBefore.DisplayName:null,
        heldAfter=heldAfter.IsValid()?heldAfter.DisplayName:null,
        ability=abilityRow,heldShut,toggleGone,restored,sandboxBack,verbs=verbRows,rows};
}
finally{scene.Destroy();}

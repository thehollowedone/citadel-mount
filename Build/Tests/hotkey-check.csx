// Every ability hotkey, from the key to the cast it starts: HeroBinds reads a possessed hero's keys as physical
// buttons, turns the first one down into a signature 1-4 (HeroBinds.Table.Signature), and the hero casts slot
// (signature-1) of the game's m_mapBoundAbilities.
//
// A headless session has no keyboard, so Connection.KeyPressed is never true and no digit can be held down
// here: the key -> verb -> signature link is asserted as data, from each verb's own HeroBinds.Parse and the
// engine's binding of the digit names in Input.Keyboard.GetBoundActions. The verb's name carries its slot;
// from the signature down every step runs through the hero's own code.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Hotkey stage").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(var i=0;i<n;i++)scene.GameTick(1f/60);}
    // The map stays parked below; every cast here runs on this floor far above it.
    var floor=new GameObject(true,"Hotkey floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);
    var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var stat=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
    var heroType=typeof(Deadlock.DeadlockHero);
    var binds=typeof(Deadlock.HeroBinds);
    var parse=binds.GetMethod("Parse",stat);
    var errors=new List<string>();

    // 1. The key each ability verb answers to, and the signature that verb stands for. A verb must resolve to the
    //    game's digit as a physical button and to no input action at all: an action is what the possessor clears
    //    on 1-4 (HeroBinds.SuppressSandboxInput), the buttons are what the hero reads.
    var keyRows=new List<object>();
    for(var i=0;i<4;i++)
    {
        var verb=binds.GetField("Ability"+(i+1),stat)?.GetValue(null);
        if(verb is null){errors.Add("ability"+(i+1)+" verb missing");continue;}
        var name=(string)verb.GetType().GetField("Name").GetValue(verb);
        var bound=(ValueTuple<string[],string[]>)parse.Invoke(null,new[]{verb});
        var digit=(i+1).ToString();
        var engineActions=(Input.Keyboard.GetBoundActions(new List<string>{digit})??[]).Select(a=>a.Name).ToArray();
        keyRows.Add(new{verb=name,slot=i+1,keys=bound.Item2,actions=bound.Item1,digit,engineActions});
        if(name!="ability"+(i+1))errors.Add("verb "+(i+1)+" is "+name);
        if(bound.Item2.Length!=1||bound.Item2[0]!=digit||bound.Item1.Length!=0)errors.Add("key "+digit+" parses to another bind");
        if(!engineActions.Any(a=>string.Equals(a,"Slot"+digit,StringComparison.OrdinalIgnoreCase)))
            errors.Add("the engine does not know "+digit+" as Slot"+digit);
    }

    // 1b. The upgrade keys: the game binds AbilityUpgrade1-4 to ALT+1-4 and runs trainorupgradeability on the
    //     slot the digit names (cfg/citadel_keys.lst, Templates/DEFAULT/Keys). They are physical buttons too -
    //     ALT plus the digit, and no input action - so the hero reads the pair the way it reads the cast key.
    var upgradeRows=new List<object>();
    for(var i=0;i<4;i++)
    {
        var verb=binds.GetField("Upgrade"+(i+1),stat)?.GetValue(null);
        if(verb is null){errors.Add("upgrade"+(i+1)+" verb missing");continue;}
        var name=(string)verb.GetType().GetField("Name").GetValue(verb);
        var bound=(ValueTuple<string[],string[]>)parse.Invoke(null,new[]{verb});
        var digit=(i+1).ToString();
        var wanted=new[]{"alt",digit};
        upgradeRows.Add(new{verb=name,slot=i+1,keys=bound.Item2,actions=bound.Item1,wanted});
        if(name!="upgrade"+(i+1))errors.Add("upgrade verb "+(i+1)+" is "+name);
        if(!bound.Item2.SequenceEqual(wanted)||bound.Item1.Length!=0)
            errors.Add("ALT+"+digit+" parses to another bind");
    }

    // 1c. What those keys spend: the curve pays four ability unlocks, the last at level 8 for the ultimate,
    //     and a slot's first rank takes one unlock while its next three take 1, 2 and 5 points. Read from the
    //     same VData the hero does, so a curve that changes under the key shows up here.
    object curve=null;
    var curveData=Deadlock.DeadlockHeroData.Load("hero_kelvin");
    if(curveData is null)errors.Add("no hero data to read the curve from");
    else
    {
        var unlocks=new[]{curveData.UnlocksAt(1),curveData.UnlocksAt(3),curveData.UnlocksAt(5),curveData.UnlocksAt(8)};
        var costs=Enumerable.Range(1,4).Select(r=>Deadlock.DeadlockHeroData.Slot.RankCost(r)).ToArray();
        var maxLevels=Enumerable.Range(0,4).Select(i=>curveData.Signatures[i]?.MaxLevel??0).ToArray();
        curve=new{unlocks,ultimateLevel=curveData.UltimateLevel,rankCost=costs,maxLevels};
        if(!unlocks.SequenceEqual(new[]{1,2,3,4}))errors.Add("the curve does not pay unlocks at 1, 3, 5 and 8");
        if(curveData.UltimateLevel!=8)errors.Add("the ultimate unlock is level "+curveData.UltimateLevel);
        if(!costs.SequenceEqual(new[]{0,1,2,5}))errors.Add("ranks cost "+string.Join(",",costs));
        if(maxLevels.Any(m=>m!=4))errors.Add("a signature slot has "+string.Join(",",maxLevels)+" ranks");
    }

    // 2. A possessed hero with a live connection: the input path runs, and with nothing held it asks for no
    //    signature rather than a stale one.
    var heroGo=new GameObject(false,"Hotkey hero");
    heroGo.WorldPosition=new Vector3(0,0,8001);
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_kelvin";
    heroGo.Enabled=true;
    Tick(3);
    if(hero.Data is null||hero.Data.Signatures.Count!=4||!hero.Controller.IsValid())return new{Ready=false,hero=hero.Hero};
    var possession=heroGo.Components.Create<Deadlock.HeroPossession>();
    var pawn=new GameObject(true,"Hotkey pawn");
    pawn.Components.Create<PlayerController>();
    pawn.NetworkSpawn(true,null);
    Tick(2);
    possession.GetType().GetProperty("Possessor")?.SetValue(possession,pawn);
    possession.GetType().GetMethod("ApplyWatch",inst)?.Invoke(possession,null);
    Tick(2);
    var connection=possession.GetType().GetMethod("PossessorConnection",inst)?.Invoke(possession,null) as Connection;
    var hostInput=possession.GetType().GetMethod("BuildHostInput",inst)?.Invoke(possession,new object[]{hero});
    var tableType=binds.GetNestedType("Table",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
    var table=tableType is null?null:Activator.CreateInstance(tableType,new object[]{""});
    var signature=connection is null||table is null?-1:(int)tableType.GetMethod("Signature").Invoke(table,new object[]{connection});
    if(connection is null)errors.Add("no possessor connection");
    else if(!possession.IsPossessed||hostInput is null)errors.Add("the possessed hero has no input path");
    else if(signature!=0)errors.Add("a signature with no key held");

    // 3. The signature the hero's own path produces reaches its own slot, and only its own slot, for every key. A
    //    slot the mount has no cast for must leave the hero alone: a passive is not a cast, and must not fall
    //    through to the gun or to a neighbouring slot.
    var abilitiesField=heroType.GetField("abilities",inst);
    var timersField=heroType.GetField("signatureTimers",inst);
    var chargesField=heroType.GetField("signatureCharges",inst);
    // The hero's own state on the frame of a press, recorded with every row: a press answered by nothing is
    // either a slot the hero has not trained, a hero that is down, or a frame the hero is not free to cast on.
    var phaseField=heroType.GetField("meleePhase",inst);
    var delayField=heroType.GetField("actionDelay",inst);
    var ranksProperty=heroType.GetProperty("SlotRanks",inst);
    object State()=>new{ko=hero.KnockedOut,hp=hero.Health,max=hero.MaxHealth,
        ranks=(int?)ranksProperty?.GetValue(hero)??-1,
        trained=Enumerable.Range(0,4).Select(s=>hero.SignatureTrained(s)).ToArray(),
        move=hero.MoveState.ToString(),
        melee=(int?)phaseField?.GetValue(hero)??-1,
        delay=(float?)delayField?.GetValue(hero)??-1f};
    float[] Timers()=>(float[])timersField.GetValue(hero);
    int[] Charges()=>(int[])chargesField.GetValue(hero);
    int Running()
    {
        if(abilitiesField.GetValue(hero) is not{} abilities)return 0;
        var running=(abilities.GetType().GetField("running",inst).GetValue(abilities) as System.Collections.IEnumerable)?.Cast<object>().Count()??0;
        return running+(abilities.GetType().GetField("movement",inst).GetValue(abilities) is null?0:1);
    }
    void Reset()
    {
        if(abilitiesField.GetValue(hero) is{} abilities)abilities.GetType().GetMethod("Clear").Invoke(abilities,null);
        Array.Clear(Timers());
        Array.Clear(Charges());
        for(var i=0;i<4;i++)Charges()[i]=Math.Max(1,hero.Data.Signatures[i]?.Charges??1);
    }
    // Kelvin stands in for a hero whose four slots all cast; Atlas for one with a passive slot, whose other
    // casts include one that needs an ally (Sinner's Sacrifice) and so refuses in an empty scene; Hornet for a
    // hero the mount has no cast for at all. Only the first and last are strict about a bound slot starting a
    // cast: a cast refusing for its own reasons is the ability's condition, not the key's, so for Atlas that
    // is recorded rather than failed.
    var probes=new List<object>();
    foreach(var name in new[]{"hero_kelvin","hero_atlas","hero_hornet"})
    {
        var strict=name!="hero_atlas";
        hero.Hero=name;
        heroGo.WorldPosition=new Vector3(0,0,8001);
        hero.Transform.ClearInterpolation();
        Tick(3);
        if(hero.Data?.Name!=name){errors.Add(name+" did not load");continue;}
        hero.EyeAngles=new Angles(-45,0,0);
        for(var i=0;i<4;i++)
        {
            Reset();
            var wasTimers=(float[])Timers().Clone();
            var wasCharges=(int[])Charges().Clone();
            var wasRunning=Running();
            var uses=hero.PrimaryUses;
            var press=State();
            hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Signature=i+1},1f/60);
            var started=Running()>wasRunning||Timers()[i]>0||Charges()[i]<wasCharges[i];
            var reached=new List<int>();
            for(var j=0;j<4;j++)
                if(j!=i&&(Timers()[j]>wasTimers[j]||Charges()[j]!=wasCharges[j]))reached.Add(j+1);
            var slot=hero.Data.Signatures[i];
            var bound=Deadlock.DeadlockAbilities.Implements(slot);
            var row=new{hero=name,key=i+1,kind=slot?.Kind,bound,started,reached=reached.ToArray(),fired=hero.PrimaryUses!=uses,
                state=press};
            probes.Add(row);
            if(reached.Count>0)errors.Add(name+" key "+(i+1)+" reached slot "+string.Join(",",reached));
            if(row.fired)errors.Add(name+" key "+(i+1)+" fired the gun");
            if(strict&&bound&&!started)errors.Add(name+" key "+(i+1)+" did not cast slot "+(i+1));
            if(!bound&&started)errors.Add(name+" key "+(i+1)+" cast with no cast class");
            for(var t=0;t<3;t++)hero.Simulate(default,1f/60);
        }
    }

    // 4. Coverage: every playable hero, its four slot classes, and whether the mount has a cast for each.
    var heroes=Deadlock.DeadlockHero.AvailableHeroes?.Invoke();
    var coverage=new List<object>();
    var tally=new Dictionary<int,int>();
    var withCasts=0;
    if(heroes is null)errors.Add("the hero list is not available");
    else foreach(var (name,title) in heroes)
    {
        var data=Deadlock.DeadlockHeroData.Load(name);
        if(data is null){errors.Add(name+" did not load");continue;}
        var slots=new List<object>();
        var count=0;
        for(var i=0;i<4;i++)
        {
            var slot=i<data.Signatures.Count?data.Signatures[i]:null;
            var bound=Deadlock.DeadlockAbilities.Implements(slot);
            if(bound)count++;
            slots.Add(new{slot=i+1,key=slot?.Key,kind=slot?.Kind,bound});
        }
        tally[count]=tally.GetValueOrDefault(count)+1;
        withCasts+=count;
        coverage.Add(new{hero=name,title,bound=count,slots=slots.ToArray()});
    }

    return new{Ready=true,Passed=errors.Count==0,errors,keys=keyRows,upgrades=upgradeRows,curve,possessed=possession.IsPossessed,
        connection=connection is null?"none":connection.ToString(),signatureWithNothingHeld=signature,probes,
        heroes=coverage.Count,slotsWithCasts=withCasts,tally,coverage};
}
finally{scene.Destroy();}

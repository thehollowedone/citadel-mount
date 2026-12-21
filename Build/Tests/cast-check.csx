var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Cast stage").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    void Tick30(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    // The map stays parked below; every cast runs on this floor far above it.
    var floor=new GameObject(true,"Cast floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    Tick(3);
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var heroGo=new GameObject(false,"Caster");
    heroGo.WorldPosition=new Vector3(0,0,8001);
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_atlas";
    heroGo.Enabled=true;
    Tick(3);
    if(hero.Data==null||hero.Data.Signatures.Count!=4||!hero.Controller.IsValid())
        return new{Ready=false,hero=hero.Hero,data=hero.Data!=null};
    var staticFlags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
    var property=typeof(Deadlock.DeadlockHeroData).GetMethod("AbilityProperty",staticFlags);
    if(property==null)return new{Ready=false,missing="AbilityProperty"};
    float Prop(Deadlock.DeadlockHeroData.Slot slot,string name,float fallback)
        =>(float)property.Invoke(null,new object[]{slot.Data,name,fallback});
    var type=hero.GetType();
    var timersField=type.GetField("signatureTimers",flags);
    var chargesField=type.GetField("signatureCharges",flags);
    float[] Timers()=>(float[])timersField.GetValue(hero);
    int[] Charges()=>(int[])chargesField.GetValue(hero);
    // The slot the game binds each cast to, by its ability class in scripts/abilities.vdata.
    int Slot(string kind)=>hero.Data.Signatures.ToList().FindIndex(s=>s?.Kind==kind);
    void AimAt(float pitch,float yaw)=>hero.EyeAngles=new Angles(pitch,yaw,0);
    // A cast leaves evidence behind: a cooldown timer, or one charge less for a charged slot.
    bool Cast(int index)
    {
        int before=Charges()[index];
        float beforeTimer=Timers()[index];
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput{Signature=index+1},1f/60);
        return hero.Data.Signatures[index].Charges>1 ? Charges()[index]==before-1 : beforeTimer==0&&Timers()[index]>0;
    }
    // The gate the last press was refused by, empty when it cast: a refused press leaves no other trace.
    string Refusal()=>typeof(Deadlock.DeadlockHero).GetProperty("CastRefusal",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.GetValue(hero) as string??"";
    object Probe(string suffix)
    {
        var abilities=type.GetField("abilities",flags).GetValue(hero);
        var source=abilities.GetType().GetField("running",flags).GetValue(abilities) as System.Collections.IEnumerable;
        foreach(var ability in source)
            if(ability.GetType().Name.EndsWith(suffix,StringComparison.Ordinal))return ability;
        var single=abilities.GetType().GetField("movement",flags).GetValue(abilities);
        return single!=null&&single.GetType().Name.EndsWith(suffix,StringComparison.Ordinal)?single:null;
    }
    Deadlock.DeadlockPracticeTarget Dummy(Vector3 at,Vector3 scale)
    {
        var go=new GameObject(true,"Cast dummy");
        go.WorldPosition=at;
        var shape=go.Components.Create<BoxCollider>();
        shape.Static=true;
        shape.Scale=scale;
        var target=go.Components.Create<Deadlock.DeadlockPracticeTarget>();
        target.Capacity=100000;
        return target;
    }
    var errors=new List<string>();
    var rows=new List<object>();

    // Abrams Charge: a movement cast that carries the hero and ends on its own.
    int charge=Slot("citadel_ability_bull_charge");
    if(charge<0)return new{Ready=true,Passed=false,missing="bull_charge"};
    var duration=hero.Data.Signatures[charge].Duration;
    AimAt(0,0);
    bool moving=Cast(charge);
    int ran=0;
    for(;ran<160&&Probe("Charge")!=null;ran++)Tick(1);
    var start=hero.WorldPosition;
    Tick(2);
    var rest=hero.WorldPosition;
    float chargeTimer=Timers()[charge];
    rows.Add(new{cast="charge",moving,ran,distance=(rest-start).Length,chargeTimer,duration});
    if(!moving||Probe("Charge")!=null||ran>=160||rest.x<600||chargeTimer<=0)
        errors.Add("charge run");

    // The charge damages the first enemy in its path for the slot's damage and stalls against it.
    heroGo.WorldPosition=new Vector3(20000,0,8001);
    hero.Transform.ClearInterpolation();
    Timers()[charge]=0;
    var body=Dummy(new Vector3(20140,0,8001),new Vector3(60,60,120));
    Tick(2);
    AimAt(0,0);
    bool charged=Cast(charge);
    for(ran=0;ran<160&&Probe("Charge")!=null;ran++)Tick(1);
    Tick(2);
    bool stopped=hero.WorldPosition.x>20050&&hero.WorldPosition.x<20110;
    rows.Add(new{cast="charge victim",charged,ran,damage=body.DamageTaken,at=hero.WorldPosition.x});
    if(!charged||Probe("Charge")!=null||MathF.Abs(body.DamageTaken-hero.Data.Signatures[charge].Damage)>.01f||!stopped)
        errors.Add("charge victim");
    body.GameObject.DestroyImmediate();

    // A wall ends the charge early, well before its duration.
    heroGo.WorldPosition=new Vector3(40000,0,8001);
    hero.Transform.ClearInterpolation();
    Timers()[charge]=0;
    var wall=new GameObject(true,"Charge wall").Components.Create<BoxCollider>();
    wall.Static=true;
    wall.WorldPosition=new Vector3(40120,0,8001);
    wall.Scale=new Vector3(8,600,240);
    Tick(2);
    AimAt(0,0);
    // Nothing but the wall is in reach here, so any health the charge takes is the caster taking its own hit,
    // and the stun that hit leaves is what refuses the next press.
    var healthy=hero.Health;
    bool slammed=Cast(charge);
    var slamRefusal=Refusal();
    for(ran=0;ran<160&&Probe("Charge")!=null;ran++)Tick(1);
    var rested=hero.WorldPosition;
    Tick(2);
    var hurt=healthy-hero.Health;
    rows.Add(new{cast="charge wall",slammed,refusal=slamRefusal,hurt,ran,at=rested.x,limit=duration*60});
    if(!slammed||slamRefusal!=""||hurt>0.5f||Probe("Charge")!=null||ran>=duration*60||rested.x<40005||rested.x>40116)
        errors.Add("charge wall");
    wall.GameObject.DestroyImmediate();

    // Seismic Impact: the hero leaves the ground, holds the entry's hover and comes down on its impact, missing a
    // body its own ImpactHeight clears. The four windows - startup 0.2, boost 1.5, hover 3, landing 0.7 - are 5.4 s
    // of flight, and the cast may not outlive them.
    int leap=Slot("citadel_ability_bull_leap");
    if(leap<0)return new{Ready=true,Passed=false,missing="bull_leap",errors};
    // One press from a stand on the floor to the cast's end: the peak over that floor, where the hero came down and
    // how many frames the cast held it.
    (float Peak,Vector3 Down,int Ran) Leap()
    {
        heroGo.WorldPosition=new Vector3(60000,0,8001);
        hero.Transform.ClearInterpolation();
        // A teleport leaves the hero a unit above the floor, and the leap starts from it: at 800 units a second of
        // gravity the fall takes three frames, so waiting two pressed the key in the air and nothing cast.
        Tick(1);
        for(int fell=1;fell<40&&!hero.Controller.IsOnGround;fell++)Tick(1);
        // The last flight's post-cast window is over and the slot is off cooldown before the press is taken.
        Tick(45);
        Timers()[leap]=0;
        // Angles.pitch is the engine's: positive looks down, so 20 aimed 20 degrees at the floor ahead.
        AimAt(20,0);
        if(!Cast(leap))return (-1f,hero.WorldPosition,0);
        float top=0;
        int frames=0;
        for(;frames<600&&Probe("Leap")!=null;frames++)
        {
            Tick(1);
            top=MathF.Max(top,hero.WorldPosition.z-8001);
        }
        return (top,hero.WorldPosition,frames);
    }
    var flight=Leap();
    var refusal=Refusal();
    rows.Add(new{cast="leap",leapt=flight.Peak>=0,refusal,ran=flight.Ran,peak=flight.Peak,z=flight.Down.z});
    if(flight.Peak<0)errors.Add($"the leap refused at its {refusal} gate");
    else if(flight.Peak<100)errors.Add($"the leap peaked at {flight.Peak} units, so the hero never left the ground");
    else if(Probe("Leap")!=null)errors.Add($"the leap still held the hero after {flight.Ran} frames");
    else if(flight.Down.z<7996||flight.Down.z>8010)errors.Add($"the leap came down at {flight.Down.z}");

    // The impact lands where the hero comes down: the body beside it takes the entry's damage, and one the impact's
    // own height clears takes none. That height is the entry's ImpactHeight 6m at 39.37 units to the metre, 236, and
    // the body stands 300 from the landing so it is inside the 9m (354) sphere: the height filter is what drops it.
    var low=Dummy(flight.Down+new Vector3(0,200,0),new Vector3(60,60,120));
    var high=Dummy(flight.Down+new Vector3(0,150,260),new Vector3(60,60,40));
    var impact=Leap();
    Tick(2);
    rows.Add(new{cast="leap impact",peak=impact.Peak,low=low.DamageTaken,high=high.DamageTaken,z=hero.WorldPosition.z});
    if(impact.Peak<100||MathF.Abs(low.DamageTaken-hero.Data.Signatures[leap].Damage)>.01f||high.DamageTaken!=0)
        errors.Add("leap impact");
    low.GameObject.DestroyImmediate();
    high.GameObject.DestroyImmediate();

    // Sinner's Sacrifice: the hero bleeds itself and heals an allied hero nearby.
    int sacrifice=Slot("citadel_ability_bull_heal");
    if(sacrifice<0)return new{Ready=true,Passed=false,missing="bull_heal",errors};
    heroGo.WorldPosition=new Vector3(80000,0,8001);
    hero.Transform.ClearInterpolation();
    var allyGo=new GameObject(false,"Ally");
    allyGo.WorldPosition=new Vector3(80000,120,8001);
    var ally=allyGo.Components.Create<Deadlock.DeadlockHero>();
    ally.StartAtSpawnPoint=false;
    ally.Hero="hero_atlas";
    allyGo.Enabled=true;
    Tick(3);
    ((Component.IDamageable)ally).OnDamage(new DamageInfo{Attacker=heroGo,Damage=300,Position=ally.WorldPosition});
    var bitten=ally.Health;
    var healthyAtChannel=hero.Health;
    AimAt(0,0);
    bool channeled=Cast(sacrifice);
    Tick(120);
    var mended=ally.Health;
    var bleeding=hero.Health;
    Tick(180);
    var drained=hero.Health;
    Tick(90);
    var settled=hero.Health;
    rows.Add(new{cast="sacrifice",channeled,bitten,mended,bleeding=healthyAtChannel-bleeding,drained=healthyAtChannel-drained,
        after=settled-drained,timer=Timers()[sacrifice],knockedOut=hero.KnockedOut});
    if(!channeled||healthyAtChannel-bleeding<10||mended<=bitten+5||settled<drained-.01f||hero.KnockedOut||
        Timers()[sacrifice]<=0)
        errors.Add("sacrifice");
    allyGo.DestroyImmediate();

    // Kelvin: the remaining two casts run on the same body after a hero switch.
    hero.Hero="hero_kelvin";
    Tick(3);
    if(hero.Data?.Name!="hero_kelvin")return new{Ready=true,Passed=false,errors,switched=hero.Data?.Name};

    // Ice Path: a road of the game's own tiles along the aim, speeding the hero while they stand on it.
    int path=Slot("ability_icepath");
    if(path<0)return new{Ready=true,Passed=false,missing="icepath",errors};
    var slot=hero.Data.Signatures[path];
    var icePath=slot.Data is { } iceData?Deadlock.KVObjectExtensions.GetSubCollection(iceData,"m_IcePathModifier"):null;
    var bodyModel=icePath is null?null:Deadlock.KVObjectExtensions.GetStringProperty(icePath,"m_BodyModel");
    if(string.IsNullOrWhiteSpace(bodyModel))return new{Ready=true,Passed=false,errors,missing="ice path body"};
    heroGo.WorldPosition=new Vector3(120000,0,8001);
    hero.Transform.ClearInterpolation();
    Tick(2);
    AimAt(-45,0);
    var spacing=MathF.Max(Prop(slot,"IcePathInterval",0)*Deadlock.DeadlockHeroData.UnitsPerMeter,8f);
    var across=(hero.Aim(slot.Range>0?slot.Range:hero.Data.Primary?.Range??4000).EndPosition-hero.WorldPosition).WithZ(0).Length;
    int expect=0;
    for(var d=spacing*.5f;d<across&&expect<64;d+=spacing)expect++;
    bool paved=Cast(path);
    // The press starts the entry's own cast delay and the road appears at the cast point, so the row waits it:
    // the framework parks a delay the ability does not play itself (DeadlockAbilities.Cast).
    var pathDelay=Prop(slot,"AbilityCastDelay",0);
    int reached=0;
    for(;reached<Math.Max(1,(int)MathF.Ceiling(pathDelay*60)+4)&&Probe("IcePath")==null;reached++)Tick(1);
    var road=Probe("IcePath");
    var shards=(road?.GetType().GetField("shards",flags).GetValue(road) as List<GameObject>)?.ToArray()??[];
    int tiles=scene.GetAllComponents<ModelRenderer>()
        .Count(mr=>mr.GameObject.Name=="Ice"&&mr.Model.ResourcePath==Deadlock.DeadlockMounts.Path(bodyModel));
    var abilities=type.GetField("abilities",flags).GetValue(hero);
    float bonus=(float)abilities.GetType().GetProperty("MoveSpeedBonus").GetValue(abilities);
    float expected=Prop(slot,"MoveSpeedBonus",2f*Deadlock.DeadlockHeroData.UnitsPerMeter);
    rows.Add(new{cast="ice path",paved,reached,pathDelay,shards=shards.Length,tiles,expect,across,bonus,expected});
    if(!paved)errors.Add("the ice path's press was refused, so the slot was never spent");
    if(road==null)errors.Add($"the ice path never reached its cast point: no road {reached} ticks into a {pathDelay}s delay");
    if(road!=null&&(shards.Length!=expect||tiles!=expect||MathF.Abs(bonus-expected)>.01f))
        errors.Add("ice path");
    int melted=0;
    for(;melted<700&&shards.Any(s=>s.IsValid());melted++)Tick30(1);
    shards=(road?.GetType().GetField("shards",flags).GetValue(road) as List<GameObject>)?.ToArray()??[];
    bonus=(float)abilities.GetType().GetProperty("MoveSpeedBonus").GetValue(abilities);
    rows.Add(new{cast="ice path expiry",melted,left=shards.Length,bonus});
    if(shards.Length!=0||bonus!=0f)
        errors.Add("ice path expiry");

    // Ice Grenade: a charged slot that throws a real projectile twice, then refuses a third throw.
    int grenade=Slot("ability_ice_grenade");
    if(grenade<0)return new{Ready=true,Passed=false,missing="ice grenade",errors};
    var blast=hero.Data.Signatures[grenade];
    heroGo.WorldPosition=new Vector3(160000,0,8001);
    hero.Transform.ClearInterpolation();
    Tick(2);
    var victim=Dummy(new Vector3(160090,80,8001),new Vector3(60,60,120));
    AimAt(45,0);
    int charges=Charges()[grenade];
    bool threw=Cast(grenade);
    // The throw leaves at the entry's cast point (AbilityCastDelay 0.1), so the projectile is looked for after it.
    var bombDelay=Prop(blast,"AbilityCastDelay",0);
    int maxWait=Math.Max(1,(int)MathF.Ceiling(bombDelay*60)+4);
    int armed=0;
    for(;armed<maxWait&&Probe("Grenade")==null;armed++)Tick(1);
    var bomb=Probe("Grenade");
    var projectile=bomb?.GetType().GetField("projectile",flags).GetValue(bomb) as GameObject;
    bool flown=projectile.IsValid()&&projectile.Name=="Ice Grenade";
    for(ran=0;ran<40&&projectile.IsValid();ran++)Tick(1);
    bool burst=!projectile.IsValid()&&ran<40;
    float hit=victim.DamageTaken;
    bool reloaded=Cast(grenade);
    int thrown=0;
    for(;thrown<maxWait&&Probe("Grenade")==null;thrown++)Tick(1);
    bomb=Probe("Grenade");
    projectile=bomb?.GetType().GetField("projectile",flags).GetValue(bomb) as GameObject;
    bool flown2=projectile.IsValid();
    for(ran=0;ran<40&&projectile.IsValid();ran++)Tick(1);
    bool burst2=!projectile.IsValid()&&ran<40;
    float hit2=victim.DamageTaken;
    bool refused=!Cast(grenade)&&Charges()[grenade]==0&&victim.DamageTaken==hit2;
    rows.Add(new{cast="grenade",charges,bombDelay,threw,armed,thrown,flown,burst,hit,hit2,flown2,burst2,refused});
    if(charges!=2||!threw||!flown||!burst||MathF.Abs(hit-blast.Damage)>.01f||!reloaded||!flown2||!burst2||
        MathF.Abs(hit2-2*blast.Damage)>.01f||!refused)
        errors.Add("grenade");    victim.GameObject.DestroyImmediate();

    // Frank: the slots whose HUD panel forces the game's default cast bar. Jumpstart has no cast delay and no
    // channel, so the bar has nothing of the cast's own to follow; its panel sets m_bForceDrawDefaultCastBars, and
    // the bar then covers the cast's own AbilityDuration. Pain Aura is the same shape of running cast with the flag
    // off, and draws nothing - the pair is what shows the flag is what the bar reads.
    hero.Hero="hero_frank";
    Tick(3);
    if(hero.Data?.Name!="hero_frank")return new{Ready=true,Passed=false,errors,switched=hero.Data?.Name};
    int selfzap=Slot("ability_frank_selfzap"),aura=Slot("ability_frank_painaura");
    if(selfzap<0||aura<0)return new{Ready=true,Passed=false,errors,missing="frank slots"};
    // The hero's own update is what ticks a cast, and it takes its delta as an argument, so the bar's fill is
    // stepped at a known rate instead of whatever the scene's frame clock does.
    void Step(int n){for(var i=0;i<n;i++)hero.Simulate(new Deadlock.DeadlockHero.HeroInput{},1f/60);}
    bool Flag(string suffix)
    {
        var ability=Probe(suffix);
        return ability!=null&&(bool)(ability.GetType().GetProperty("ForcesDefaultCastBar",flags)?.GetValue(ability)??false);
    }
    if(hero.CastProgress.HasValue)errors.Add("a cast bar is up before the first cast");
    bool jumped=Cast(selfzap);
    var jumpBar=hero.CastProgress;
    bool jumpFlag=Flag("SelfZap");
    float jumpLength=hero.Data.Signatures[selfzap].Duration;
    float jumpElapsed=jumpBar.HasValue?jumpBar.Value.Item2:-1f;
    float jumpTotal=jumpBar.HasValue?jumpBar.Value.Item3:-1f;
    bool jumpChannel=jumpBar.HasValue&&jumpBar.Value.Item4;
    rows.Add(new{cast="jumpstart",jumped,jumpFlag,jumpLength,jumpTotal,jumpElapsed,channel=jumpChannel});
    if(!jumped)errors.Add("the Jumpstart cast refused, so the forced bar has nothing to cover");
    if(!jumpFlag)errors.Add("the Jumpstart cast does not read m_bForceDrawDefaultCastBars from its HUD panel");
    if(!jumpBar.HasValue)
        errors.Add("a cast whose panel forces the default cast bar draws nothing: the bar follows only a delay or a channel, and Jumpstart has neither");
    else
    {
        if(MathF.Abs(jumpTotal-jumpLength)>.01f)
            errors.Add($"the forced bar covers {jumpTotal}s, and the cast's own AbilityDuration is {jumpLength}s");
        if(jumpElapsed<0f||jumpElapsed>.1f)
            errors.Add($"the forced bar starts at {jumpElapsed}s instead of the cast point");
        if(jumpChannel)errors.Add("the forced bar shows the cancel hint on a cast that takes no cancel press");
    }
    Step(30);
    var midBar=hero.CastProgress;
    float midElapsed=midBar.HasValue?midBar.Value.Item2:-1f;
    rows.Add(new{cast="jumpstart mid",midElapsed});
    if(MathF.Abs(midElapsed-.5f)>.1f)
        errors.Add($"the forced bar reads {midElapsed}s half a second into a {jumpLength}s cast");
    Step(250);
    bool gone=!hero.CastProgress.HasValue;
    rows.Add(new{cast="jumpstart end",gone});
    if(!gone)errors.Add("the forced bar outlived the cast it covers");
    // The control: a running cast whose panel leaves the flag off draws no bar.
    bool toggled=Cast(aura);
    bool auraFlag=Flag("PainAura");
    bool auraBar=hero.CastProgress.HasValue;
    Step(3);
    bool auraBarAfter=hero.CastProgress.HasValue;
    rows.Add(new{cast="pain aura",toggled,auraFlag,bar=auraBar,after=auraBarAfter});
    if(!toggled)errors.Add("the Pain Aura cast refused, so the control has no running cast");
    if(auraFlag)errors.Add("ability_frank_painaura is read as forcing the default cast bar, and its panel sets the flag false");
    if(auraBar||auraBarAfter)
        errors.Add("a running cast whose panel does not force the bar draws one anyway: the flag is not what the bar reads");

    // The other flagged entry is a passive: Victor's Reanimation holds the hero down for RespawnDelay (3) and asks
    // for the same bar over that window. The knockout runs on the hit itself, so the bar is read before a tick can
    // spend any of it.
    Step(600);
    ((Component.IDamageable)hero).OnDamage(new DamageInfo{Attacker=heroGo,Damage=100000,Position=hero.WorldPosition});
    bool down=hero.KnockedOut;
    var reviveBar=hero.CastProgress;
    float reviveTotal=reviveBar.HasValue?reviveBar.Value.Item3:-1f;
    float reviveElapsed=reviveBar.HasValue?reviveBar.Value.Item2:-1f;
    bool reviveChannel=reviveBar.HasValue&&reviveBar.Value.Item4;
    int revived=0;
    for(;revived<4000&&hero.KnockedOut;revived++)Tick(1);
    bool reviveBarGone=!hero.CastProgress.HasValue;
    rows.Add(new{cast="revive",down,reviveTotal,reviveElapsed,channel=reviveChannel,revived,
        stillDown=hero.KnockedOut,gone=reviveBarGone});
    if(!down)errors.Add("a lethal hit left the hero standing, so the reanimation never ran");
    if(!reviveBar.HasValue)
        errors.Add("the reanimation holds the hero down for 3 s and the cast bar shows nothing: nothing else on the death screen counts that window");
    else
    {
        if(MathF.Abs(reviveTotal-3f)>.01f)errors.Add($"the revive bar covers {reviveTotal}s, and the reanimation's RespawnDelay is 3s");
        if(reviveElapsed<0f||reviveElapsed>.5f)errors.Add($"the revive bar starts at {reviveElapsed}s instead of the knockout");
        if(reviveChannel)errors.Add("the revive bar shows the cancel hint on a countdown that takes no cancel press");
    }
    if(hero.KnockedOut)errors.Add($"the hero was still down after {revived} ticks, so the revive bar was never read to its end");
    if(!reviveBarGone)errors.Add("the revive bar outlived the reanimation it covers");
    return new{Ready=true,Passed=errors.Count==0,errors,rows};
}
finally{scene.Destroy();}

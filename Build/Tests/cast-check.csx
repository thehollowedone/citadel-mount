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
    hero.Hero="hero_abrams";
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
    bool slammed=Cast(charge);
    for(ran=0;ran<160&&Probe("Charge")!=null;ran++)Tick(1);
    var rested=hero.WorldPosition;
    Tick(2);
    rows.Add(new{cast="charge wall",slammed,ran,at=rested.x,limit=duration*60});
    if(!slammed||Probe("Charge")!=null||ran>=duration*60||rested.x<40005||rested.x>40116)
        errors.Add("charge wall");
    wall.GameObject.DestroyImmediate();

    // Seismic Impact: the hero leaves the ground and crashes on the aim, missing targets overhead.
    int leap=Slot("citadel_ability_bull_leap");
    if(leap<0)return new{Ready=true,Passed=false,missing="bull_leap",errors};
    heroGo.WorldPosition=new Vector3(60000,0,8001);
    hero.Transform.ClearInterpolation();
    Tick(2);
    var low=Dummy(new Vector3(60239,120,8001),new Vector3(60,60,120));
    var high=Dummy(new Vector3(60239,120,8301),new Vector3(60,60,80));
    AimAt(-20,0);
    bool leapt=Cast(leap);
    float peak=0;
    for(ran=0;ran<220;ran++)
    {
        Tick(1);
        peak=MathF.Max(peak,hero.WorldPosition.z-8001);
        if(Probe("Leap")==null&&ran>10)break;
    }
    Tick(2);
    var landed=hero.WorldPosition;
    rows.Add(new{cast="leap",leapt,ran,peak,low=low.DamageTaken,high=high.DamageTaken,z=landed.z});
    if(!leapt||peak<100||MathF.Abs(low.DamageTaken-hero.Data.Signatures[leap].Damage)>.01f||high.DamageTaken!=0||
        landed.z<7996||landed.z>8010)
        errors.Add("leap");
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
    ally.Hero="hero_abrams";
    allyGo.Enabled=true;
    Tick(3);
    ((Component.IDamageable)ally).OnDamage(new DamageInfo{Attacker=heroGo,Damage=300,Position=ally.WorldPosition});
    var bitten=ally.Health;
    var healthy=hero.Health;
    AimAt(0,0);
    bool channeled=Cast(sacrifice);
    Tick(120);
    var mended=ally.Health;
    var bleeding=hero.Health;
    Tick(180);
    var drained=hero.Health;
    Tick(90);
    var settled=hero.Health;
    rows.Add(new{cast="sacrifice",channeled,bitten,mended,bleeding=healthy-bleeding,drained=healthy-drained,
        after=settled-drained,timer=Timers()[sacrifice],knockedOut=hero.KnockedOut});
    if(!channeled||healthy-bleeding<10||mended<=bitten+5||settled<drained-.01f||hero.KnockedOut||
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
    var bodyModel=slot.Data?.GetSubCollection("m_IcePathModifier")?.GetStringProperty("m_BodyModel");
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
    var road=Probe("IcePath");
    var shards=(road?.GetType().GetField("shards",flags).GetValue(road) as List<GameObject>)?.ToArray()??[];
    int tiles=scene.GetAllComponents<ModelRenderer>()
        .Count(mr=>mr.GameObject.Name=="Ice"&&mr.Model.ResourcePath==Deadlock.DeadlockMounts.Path(bodyModel));
    var abilities=type.GetField("abilities",flags).GetValue(hero);
    float bonus=(float)abilities.GetType().GetProperty("MoveSpeedBonus").GetValue(abilities);
    float expected=Prop(slot,"MoveSpeedBonus",2f*Deadlock.DeadlockHeroData.UnitsPerMeter);
    rows.Add(new{cast="ice path",paved,shards=shards.Length,tiles,expect,across,bonus,expected});
    if(!paved||shards.Length!=expect||tiles!=expect||MathF.Abs(bonus-expected)>.01f)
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
    AimAt(-45,0);
    int charges=Charges()[grenade];
    bool threw=Cast(grenade);
    var bomb=Probe("Grenade");
    var projectile=bomb?.GetType().GetField("projectile",flags).GetValue(bomb) as GameObject;
    bool flown=projectile.IsValid()&&projectile.Name=="Ice Grenade";
    for(ran=0;ran<40&&projectile.IsValid();ran++)Tick(1);
    bool burst=!projectile.IsValid()&&ran<40;
    float hit=victim.DamageTaken;
    bool reloaded=Cast(grenade);
    bomb=Probe("Grenade");
    projectile=bomb?.GetType().GetField("projectile",flags).GetValue(bomb) as GameObject;
    bool flown2=projectile.IsValid();
    for(ran=0;ran<40&&projectile.IsValid();ran++)Tick(1);
    bool burst2=!projectile.IsValid()&&ran<40;
    float hit2=victim.DamageTaken;
    bool refused=!Cast(grenade)&&Charges()[grenade]==0&&victim.DamageTaken==hit2;
    rows.Add(new{cast="grenade",charges,threw,flown,burst,hit,hit2,flown2,burst2,refused});
    if(charges!=2||!threw||!flown||!burst||MathF.Abs(hit-blast.Damage)>.01f||!reloaded||!flown2||!burst2||
        MathF.Abs(hit2-2*blast.Damage)>.01f||!refused)
        errors.Add("grenade");
    victim.GameObject.DestroyImmediate();
    return new{Ready=true,Passed=errors.Count==0,errors,rows};
}
finally{scene.Destroy();}

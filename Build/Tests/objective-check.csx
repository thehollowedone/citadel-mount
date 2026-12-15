var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Defense test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";map.SpawnHero="";map.LoadMap();
    void Tick(int frames){for(int i=0;i<frames;i++)scene.GameTick(1f/30);}
    Tick(3);
    var hud=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single();
    var payout=hud.GetType().GetMethod("CampValue",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
    int Value(float reward,float growth,int minute)=>(int)payout.Invoke(null,new object[]{
        new Deadlock.DeadlockNeutralProfile{Reward=reward,RewardGrowth=growth},minute});
    bool bounty=Value(100,5,0)==100 && Value(100,5,2)==110 && Value(100,5,-1)==0 &&
        Value(100,0,30)==100 && Value(10000,100,30)==10000 && Value(float.NaN,5,0)==0 &&
        hud.UnitVisibility[".team_neutral #NeutralBounty"] && hud.CampIcons.Count==3 &&
        hud.CampIcons.Values.Distinct().Count()==3 && hud.CampIcons.Values.All(x=>x.StartsWith("mount://deadlock/panorama/images/"));
    var resolve=hud.GetType().GetMethod("StyleFor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    object Style(string role)=>resolve.Invoke(hud,new object[]{role});
    T Field<T>(object style,string key)=>(T)style.GetType().GetProperty(key).GetValue(style);
    var troopStyle=Style("trooper");
    var walkerStyle=Style("boss_tier2");
    bool layout=hud.UnitSizes["#UnitHealthbarInner:width"]==69 && hud.UnitSizes["#UnitHealthbarInner:margin-top"]==3.5f &&
        hud.LargeHealthThreshold==4000 && System.Math.Abs(hud.EnemyNameColor.g-106f/255f)<.001f &&
        Field<float>(Style("health_total_lg"),"MajorWidth")==1.5f && Field<float>(Style("health_total_lg"),"MinorWidth")==1 &&
        Field<float>(troopStyle,"Width")==79 && Field<float>(troopStyle,"FillWidth")==69 &&
        Field<float>(troopStyle,"FillHeight")==12 && Field<float>(troopStyle,"InsetX")==6 &&
        !Field<bool>(troopStyle,"Named") && Field<bool>(walkerStyle,"Named") &&
        Field<float>(walkerStyle,"MajorWidth")==1.5f && Field<float>(walkerStyle,"MinorWidth")==1 &&
        Field<float>(troopStyle,"MinorWidth")==2 && Field<bool>(Style("neutral_weak"),"Named") &&
        Field<float>(Style("neutral_strong"),"Scale")==1 && !Field<bool>(Style("midboss"),"Visible");
    var classify=hud.GetType().GetMethod("StructureRole",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
    string Display(string entity)=>(string)classify.Invoke(null,new object[]{entity});
    bool overhead=bounty && layout && Display("npc_barrack_boss")==null && Display("npc_base_defense_sentry")==null &&
        Display("npc_boss_tier3")==null && Display("info_neutral_trooper_spawn")==null &&
        Display("info_super_trooper_spawn")=="boss_tier1" && Display("npc_boss_tier2")=="boss_tier2" &&
        hud.UnitSizes[".boss_tier1 #UnitStatus:ui-scale"]==180 && hud.UnitSizes[".boss_tier2 #UnitStatus:ui-scale"]==180 &&
        hud.UnitSizes[".neutral_normal #UnitStatus:ui-scale"]==80 && hud.UnitSizes[".neutral_weak #UnitStatus:ui-scale"]==80 &&
        !hud.UnitVisibility["#name"] && hud.UnitVisibility[".team_neutral #name"] &&
        hud.UnitVisibility[".boss_tier1 #name"] && !hud.UnitVisibility[".midboss #UnitStatus"];
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where(t=>!t.Vault).ToArray();
    string Role(Deadlock.DeadlockPracticeTarget t)=>t.GetComponent<Deadlock.DeadlockEntity>().Classname;
    var groups=targets.GroupBy(Role).Select(g=>new{role=g.Key,count=g.Count(),hp=g.Select(t=>t.Capacity).Distinct().ToArray()}).ToArray();
    bool stats=targets.Length==39 && targets.All(t=>t.Capacity==(Role(t) switch{
        "npc_barrack_boss"=>4000,"npc_base_defense_sentry"=>1000,"destroyable_building"=>8000,
        "npc_boss_tier2"=>6000,"npc_boss_tier3"=>12000,"info_super_trooper_spawn"=>5500,"info_neutral_trooper_spawn"=>12500,_=>0}));
    bool phases=true;
    bool shields=true;
    var attacker=new GameObject(true,"Shield test");
    void DamageFrom(Deadlock.DeadlockPracticeTarget t, float value) =>
        ((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=attacker,Damage=value,Position=t.WorldPosition});
    Vector3 Center(ModelCollider c)=>c.WorldTransform.PointToWorld(c.Model.PhysicsBounds.Center);
    var mid=targets.Single(t=>Role(t)=="info_neutral_trooper_spawn");
    attacker.WorldPosition=Vector3.Up*24000;
    DamageFrom(mid,100);
    shields &= mid.ShieldActive && mid.DamageTaken==0;
    if(mid.Shield.IsValid())attacker.WorldPosition=Center(mid.Shield);
    DamageFrom(mid,100);
    shields &= mid.DamageTaken==100;
    var patrons=targets.Where(t=>Role(t)=="npc_boss_tier3").ToArray();
    foreach(var target in patrons)
    {
        target.ResetDelay=1;
        phases &= target.TotalHealth==24000 && !target.PhaseTwo && target.BlockingBrush.Enabled;
        attacker.WorldPosition=Vector3.Up*24000;
        shields &= !target.ShieldActive;
        DamageFrom(target,30000);Tick(2);
        phases &= target.PhaseTwo && target.DamageTaken==12000 && !target.BlockingBrush.Enabled && target.Body.Enabled && target.Hull.Enabled &&
            target.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true).Any(f=>f.GameObject.Name=="Exposed core" && f.Particle!=null);
        DamageFrom(target,30000);Tick(2);
        shields &= target.ShieldActive && target.DamageTaken==12000 && target.Shield.GetComponent<Deadlock.DeadlockEntity>().Get("teamnumber")==
            target.GetComponent<Deadlock.DeadlockEntity>().Get("teamnumber");
        if(target.Shield.IsValid())attacker.WorldPosition=Center(target.Shield);
        DamageFrom(target,30000);Tick(2);
        phases &= !target.Body.Enabled && !target.Hull.Enabled && !target.BlockingBrush.Enabled;
        Tick(34);
        phases &= target.Body.Enabled && target.Hull.Enabled && target.BlockingBrush.Enabled && target.DamageTaken==0;
    }
    void Strike(Deadlock.DeadlockPracticeTarget t,float amount) =>
        ((Component.IDamageable)t).OnDamage(new DamageInfo{Damage=amount,Position=t.WorldPosition});
    var counters=scene.GetAllComponents<Deadlock.DeadlockShrineCounter>().ToArray();
    var shrines=counters.SelectMany(c=>c.Shrines).ToArray();
    bool links=counters.Length==2 && counters.All(c=>c.Value==0 && c.Shrines.Count==2 && c.Shrines.All(s=>
        s.IsValid() && Role(s)=="destroyable_building" && s.BlockingBrush.IsValid() && s.BlockingBrush.Enabled &&
        s.GetComponent<Deadlock.DeadlockEntity>().Outputs.Any(o=>o.Output=="OnDestroyed" && o.Input=="Add" &&
            o.Target==c.GetComponent<Deadlock.DeadlockEntity>().TargetName))) &&
        shrines.Distinct().Count()==4 && shrines.Select(s=>s.BlockingBrush).Distinct().Count()==4;
    var wired=shrines.Where(s=>s.GetComponent<Deadlock.DeadlockEntity>().Outputs.Any(o=>o.Input=="SetBrightness")).ToArray();
    bool lighting=wired.Length==2;
    foreach(var shrine in wired)
    {
        var data=shrine.GetComponent<Deadlock.DeadlockEntity>();
        Deadlock.DeadlockEntity Receiver(string input)
        {
            var entity=new GameObject(true,"Mode light").Components.Create<Deadlock.DeadlockEntity>();
            entity.TargetName=data.Outputs.Single(o=>o.Input==input).Target;
            entity.Classname="light_barn";
            entity.KeyValues["brightness"]="2";
            entity.KeyValues["fogscale"]="2";
            var lamp=entity.GameObject.Components.Create<SpotLight>();
            lamp.LightColor=new Color(4,2,1);
            lamp.FogStrength=.75f;
            return entity;
        }
        var main=Receiver("SetBrightness");
        var fill=Receiver("Disable");
        var spot=main.GetComponent<SpotLight>();
        var rim=fill.GetComponent<SpotLight>();
        lighting &= !wired.First(s=>s!=shrine).BindShrineLight(main) && shrine.BindShrineLight(main);
        shrine.ResetDelay=1;
        Strike(shrine,shrine.Capacity);Tick(2);
        lighting &= spot.LightColor.r==1 && spot.LightColor.g==.5f && shrine.BindShrineLight(fill) &&
            !rim.Enabled && rim.FogStrength==.0625f && shrine.BindShrineLight(fill);
        Tick(34);
        lighting &= rim.Enabled && rim.FogStrength==.75f && spot.LightColor.r==4 && spot.LightColor.g==2;
        rim.Enabled=false;
        Strike(shrine,shrine.Capacity);Tick(2);
        shrine.Enabled=false;
        lighting &= !rim.Enabled && rim.FogStrength==.75f && spot.LightColor.r==4;
        shrine.Enabled=true;Tick(2);
        lighting &= spot.LightColor.r==1;
        Tick(34);
        lighting &= !rim.Enabled && spot.LightColor.r==4;
        main.GameObject.DestroyImmediate();
        fill.GameObject.DestroyImmediate();
    }
    bool count=links;
    if(links) foreach(var c in counters)
    {
        var other=counters.Single(x=>x!=c);
        var a=c.Shrines[0]; var b=c.Shrines[1];
        a.ResetDelay=1; b.ResetDelay=2;
        Strike(a,a.Capacity-1);Tick(1);
        count &= c.Value==0 && a.BlockingBrush.Enabled;
        Strike(a,1);Strike(a,a.Capacity);Tick(2);
        count &= c.Value==1 && !a.BlockingBrush.Enabled && b.BlockingBrush.Enabled && other.Value==0;
        Strike(b,b.Capacity);Tick(2);
        count &= c.Value==2 && !b.BlockingBrush.Enabled && other.Value==0;
        Tick(32);
        count &= c.Value==1 && a.BlockingBrush.Enabled && !b.BlockingBrush.Enabled;
        Tick(33);
        count &= c.Value==0 && b.BlockingBrush.Enabled;
    }
    var guards=targets.Where(t=>Role(t)=="npc_barrack_boss").ToArray();
    bool brushes=guards.Length==12 && guards.All(t=>t.BlockingBrush.IsValid() && t.BlockingBrush.Enabled) &&
        guards.Select(t=>t.BlockingBrush).Distinct().Count()==12;
    if(brushes)
    {
        guards[0].ResetDelay=1;
        Strike(guards[0],guards[0].Capacity);Tick(2);
        brushes &= !guards[0].BlockingBrush.Enabled && guards.Skip(1).All(t=>t.BlockingBrush.Enabled);
        Tick(34);
        brushes &= guards.All(t=>t.BlockingBrush.Enabled);
    }
    var shops=scene.GetAllComponents<Deadlock.DeadlockLaneShop>().ToArray();
    var lanes=shops.Where(s=>!s.SafeZone).ToArray();
    var centers=shops.Where(s=>s.SafeZone).ToArray();
    bool shopLinks=lanes.Length==6 && centers.Length==2 && lanes.All(s=>s.Defender.IsValid() &&
        Role(s.Defender)=="info_super_trooper_spawn" && s.Defender.GameObject==s.GameObject) &&
        shops.All(s=>s.Open && s.ItemTrigger.IsValid() && s.ItemTrigger.Enabled &&
            s.ItemTrigger.GetComponent<Deadlock.DeadlockMapTrigger>() is { IsShop:true } && s.Skin.IsValid()) &&
        shops.Select(s=>s.ItemTrigger).Distinct().Count()==8 && shops.Select(s=>s.Skin).Distinct().Count()==8;
    bool closure=shopLinks, reopen=shopLinks, contest=shopLinks;
    var clips=new List<string>();
    if(shopLinks)
    {
        var lane=lanes[0];
        var zone=centers[0];
        lane.SetContested(true); Tick(1);
        closure &= lane.Open && !lane.Contested;
        lane.Defender.ResetDelay=1;
        Strike(lane.Defender,lane.Defender.Capacity); Tick(2);
        clips.Add(lane.Skin.Sequence.Name);
        closure &= !lane.Open && !lane.ItemTrigger.Enabled && lane.Skin.Sequence.Name=="close" &&
            !lane.Skin.Sequence.Looping && shops.Where(s=>s!=lane).All(s=>s.ItemTrigger.Enabled);
        zone.SetContested(true); Tick(2);
        clips.Add(zone.Skin.Sequence.Name);
        contest &= !zone.Open && !zone.ItemTrigger.Enabled && centers[1].Open && zone.Skin.Sequence.Name=="close";
        Tick(28);
        clips.Add(lane.Skin.Sequence.Name);
        reopen &= lane.Open && lane.ItemTrigger.Enabled && lane.Skin.Sequence.Name=="open";
        Tick((int)Math.Ceiling(zone.Skin.Sequence.Duration*60)+4);
        clips.Add(zone.Skin.Sequence.Name);
        contest &= zone.Skin.Sequence.Name=="closed" && !zone.ItemTrigger.Enabled;
        zone.SetContested(false); Tick(2);
        contest &= zone.Open && zone.ItemTrigger.Enabled && zone.Skin.Sequence.Name=="open";
        zone.SetContested(true); Tick(1); zone.SetContested(false); Tick(2);
        Tick((int)Math.Ceiling(zone.Skin.Sequence.Duration*60)+4);
        clips.Add(zone.Skin.Sequence.Name);
        reopen &= shops.All(s=>s.Open && s.ItemTrigger.Enabled && s.Skin.Sequence.Name=="idle" && s.Skin.Sequence.Looping);
    }
    bool occupied=centers.Length==2, teams=occupied, departure=occupied, release=occupied;
    foreach(var shop in centers)
    {
        var volume=shop.GetComponent<ModelCollider>();
        if(volume is not { Active:true,IsTrigger:true }) {occupied=false;continue;}
        var point=volume.WorldTransform.PointToWorld(volume.Model.PhysicsBounds.Center)-Vector3.Up*32;
        GameObject Visitor(){
            var go=new GameObject(false,"Shop visitor");
            go.WorldPosition=point;
            go.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
            go.Enabled=true;
            return go;
        }
        var left=Visitor();
        var right=Visitor();
        int team=1;
        shop.TeamOf=go=>go==left?1:go==right?team:0;
        void Hold(){
            for(int i=0;i<6;i++){left.WorldPosition=point;right.WorldPosition=point;Tick(1);}
        }
        Hold();
        teams &= shop.Open;
        team=2;
        Hold();
        occupied &= shop.Contested && !shop.ItemTrigger.Enabled;
        team=0;
        Hold();
        teams &= shop.Open;
        shop.SetContested(true);
        Hold();
        teams &= !shop.Open;
        shop.SetContested(false);
        team=2;
        Hold();
        shop.TeamOf=null;
        Tick(1);
        release &= shop.Open && shop.ItemTrigger.Enabled;
        shop.TeamOf=go=>go==left?1:go==right?2:0;
        Hold();
        departure &= !shop.Open;
        right.DestroyImmediate();
        Tick(6);
        departure &= shop.Open && shop.ItemTrigger.Enabled;
        left.DestroyImmediate();
        shop.TeamOf=null;
    }
    var areas=scene.GetAllComponents<Deadlock.DeadlockRegions>().Single();
    var totals=areas.Volumes.GroupBy(r=>r.Type.ToString()).ToDictionary(g=>g.Key,g=>g.Count());
    bool regions=totals.GetValueOrDefault("Shop")==9 && totals.GetValueOrDefault("ShopTunnel")==13 &&
        totals.GetValueOrDefault("Interior")==19 && totals.GetValueOrDefault("District")==45 &&
        totals.GetValueOrDefault("Base")==3 && totals.GetValueOrDefault("NoPortals")==31 &&
        totals.GetValueOrDefault("IgnoreOutOfPlay")==3 && totals.GetValueOrDefault("PingLocation")==5 &&
        totals.GetValueOrDefault("IdolReturn")==2 && totals.GetValueOrDefault("TrooperDetector")==2;
    var contacts=new List<Deadlock.DeadlockRegions.Region>();
    var visitor=new GameObject(false,"Region probe");
    visitor.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
    visitor.WorldPosition=Vector3.Up*24000;
    visitor.Enabled=true;
    Tick(3);
    var covered=new HashSet<string>();
    foreach(var r in areas.Volumes)
    {
        if(covered.Contains(r.Type.ToString()))continue;
        var middle=r.Volume.WorldTransform.PointToWorld(r.Volume.Model.PhysicsBounds.Center);
        if(!areas.Contains(r.Type,middle,r.Team,r.Index))continue;
        visitor.WorldPosition=middle-Vector3.Up*32;
        areas.GetContacts(visitor,contacts);
        if(!contacts.Contains(r))continue;
        covered.Add(r.Type.ToString());
        r.Volume.Enabled=false;
        areas.GetContacts(visitor,contacts);
        regions &= !contacts.Contains(r);
        r.Volume.Enabled=true;
    }
    visitor.DestroyImmediate();
    areas.GetContacts(visitor,contacts);
    regions &= covered.Count==9 && !covered.Contains("TrooperDetector") && contacts.Count==0 &&
        !areas.Contains(Deadlock.DeadlockRegions.Kind.ShopTunnel,Vector3.Zero,999) &&
        scene.GetAllComponents<Deadlock.DeadlockMapTrigger>().Count(t=>t.ShopEffectTarget=="[PR#]1380417_29041_shop_ambient_fx")==1;
    var points=scene.GetAllComponents<Deadlock.DeadlockCapturePoint>().ToArray();
    // Exercise the support pulse without concurrent combat damage from streamed camps.
    scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Enabled=false;
    var checks=new List<object>();
    bool capture=points.Length==2;
    foreach(var cp in points){
        var origin=Center(cp.Volume)-Vector3.Up*32;
        Deadlock.DeadlockPracticeTarget Post(int team){
            var post=new GameObject(true,"Escort test post");
            post.WorldPosition=Vector3.Up*24000;
            post.Components.Create<Deadlock.DeadlockEntity>().KeyValues["teamnumber"]=team.ToString();
            var item=post.Components.Create<Deadlock.DeadlockPracticeTarget>();
            item.DefendsArea=true;
            item.Capacity=8000;
            return item;
        }
        var amber=Post(2);var blue=Post(3);
        var expected=cp.GetComponent<Deadlock.DeadlockEntity>().TargetName=="[PR#]cp_york"?"[PR#]west_end_neutrals":"[PR#]east_end_neutrals";
        var signals=new List<string>();
        var deployment=Vector3.Zero;
        cp.SetDisabled+=(name,off)=>{if(!off && cp.Escort.IsValid()) deployment=cp.Escort.WorldPosition;};
        cp.SetDisabled+=(name,off)=>signals.Add(name+off);
        capture &= cp.Initial==new Vector2(840,960) && cp.Respawn==new Vector2(60,180) && cp.Warning==10 &&
            cp.Players==new Vector2(1,6) && cp.Seconds==new Vector2(12,2) && cp.Phase==Deadlock.DeadlockCapturePoint.State.Open;
        cp.Respawn=new Vector2(6,6);
        cp.Warning=1;
        GameObject Pawn(){
            var pawn=new GameObject(false,"Capture visitor");
            pawn.WorldPosition=origin;
            pawn.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
            pawn.Enabled=true;
            return pawn;
        }
        var a=Pawn();var b=Pawn();
        int other=0;
        int side=expected.Contains("west")?2:3;
        cp.TeamOf=p=>p==a?side:p==b?other:0;
        cp.FriendlyToListener=t=>t==side;
        void Stay(int n){for(int i=0;i<n;i++){a.WorldPosition=origin;b.WorldPosition=origin;Tick(1);}}
        Stay(36);
        float solo=cp.Progress;
        capture &= cp.Capturing && cp.FriendlyLoop?.Tracks?.Length==1;
        other=5-side; Stay(15);
        bool held=cp.Contested && !cp.Capturing && cp.Progress==solo;
        cp.TeamOf=p=>0; Stay(18);
        float decayed=cp.Progress;
        cp.TeamOf=p=>p==a||p==b?side:0;
        Stay(36);
        float paired=cp.Progress-decayed;
        Stay(252);
        bool captured=cp.Phase==Deadlock.DeadlockCapturePoint.State.Captured && cp.Team==side && cp.Progress==1;
        var escort=cp.Escort;
        var from=escort.IsValid()?escort.WorldPosition:Vector3.Zero;
        bool deployed=escort.IsValid() && cp.EscortTeam==side && escort.MaxHealth==5000 && cp.Pace==512 &&
            escort.GetDisposition(a)==Sandbox.Npcs.Disposition.Friendly;
        var participant=a.GetComponent<Deadlock.DeadlockHero>();
        ((Component.IDamageable)participant).OnDamage(new DamageInfo{Damage=50,Attacker=attacker});
        float before=participant.Health;
        if(escort.IsValid())escort.Health=4900;
        Stay(9);
        float gain=participant.Health-before;
        bool recovered=escort.IsValid() && escort.Health>4900 && gain>0;
        float recoveredHp=escort.IsValid()?escort.Health:0;
        var losses=new List<object>();
        for(int n=0;n<120 && escort.IsValid();n++){
            var hp=escort.Health;var position=escort.WorldPosition;
            Stay(1);
            if(escort.Health<hp)losses.Add(new{n,position,loss=hp-escort.Health,after=escort.WorldPosition});
        }
        float movement=escort.IsValid()?deployment.Distance(escort.WorldPosition):0;
        int route=escort.IsValid()?escort.LaneIndex:-1;
        a.Destroy();b.Destroy();
        Tick(33);
        var paused=escort.IsValid()?escort.WorldPosition:Vector3.Zero;
        bool arriving=cp.Phase==Deadlock.DeadlockCapturePoint.State.Arriving;
        Tick(34);
        bool reopened=cp.Phase==Deadlock.DeadlockCapturePoint.State.Open && cp.Team==0 && cp.Progress==0;
        bool heldBack=escort.IsValid() && cp.Holding && cp.EscortTeam==side && paused.Distance(escort.WorldPosition)<1;
        amber.WorldPosition=paused+Vector3.Left*55;
        blue.WorldPosition=paused+Vector3.Right*55;
        Tick(10);
        bool selective=side==2?amber.DamageTaken==0 && blue.DamageTaken>0:blue.DamageTaken==0 && amber.DamageTaken>0;
        capture &= selective;
        amber.GameObject.Destroy();blue.GameObject.Destroy();
        bool blockedTransfer=true;
        if(side==2){
            // Cover all five deployment ray origins while leaving the capture volume accessible.
            var lid=new GameObject(false,"Blocked escort spawn");
            lid.WorldPosition=Center(cp.Volume)+Vector3.Up*48;
            var slab=lid.Components.Create<BoxCollider>();
            slab.Static=true;
            slab.Scale=new Vector3(256,256,10);
            lid.Enabled=true;
            a=Pawn();b=Pawn();
            cp.TeamOf=p=>p==a||p==b?5-side:0;
            cp.Seconds=new Vector2(.5f,.5f);
            Stay(24);
            blockedTransfer=cp.Phase==Deadlock.DeadlockCapturePoint.State.Captured && cp.Team==5-side &&
                !escort.IsValid() && !cp.Escort.IsValid() && cp.EscortTeam==0;
            a.Destroy();b.Destroy();lid.Destroy();
        }
        cp.Enabled=false;Tick(2);
        bool retired=!escort.IsValid();
        capture &= deployed && recovered && heldBack && retired && route>=0 && movement>1;
        capture &= solo>.08f && solo<.12f && held && decayed<solo && paired>solo && captured && arriving && reopened &&
            blockedTransfer && signals.SequenceEqual(side==2 ? new[]{expected+"False",expected+"True",expected+"False"} : new[]{expected+"False",expected+"True"});
        checks.Add(new{solo,held,decayed,paired,captured,arriving,reopened,signals,cp.Initial,cp.Seconds,tracks=cp.FriendlyLoop?.Tracks,
            deployed,deployment,recovered,recoveredHp,gain,from,movement,route,heldBack,selective,retired,blockedTransfer,losses,cp.Profile});
    }
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
    var probe=new GameObject(true,"Arrival path").Components.Create<Deadlock.DeadlockParticleEffect>();
    probe.Particle=Deadlock.DeadlockParticleSystem.Load("mount://deadlock/particles/npc/escort/escort_arriving_entry_model.vpcf");
    var effect=typeof(Deadlock.DeadlockParticleEffect);
    effect.GetMethod("Create",flags).Invoke(probe,null);
    var sim=(Deadlock.Particles.ParticleSystemSimulation)effect.GetField("simulation",flags).GetValue(probe);
    var ops=(System.Collections.IEnumerable)sim.GetType().GetField("constraints",flags).GetValue(sim);
    var constraint=ops.Cast<object>().Single(x=>x.GetType().Name=="ConstrainDistanceToPath");
    var particles=new Deadlock.Particles.ParticleCollection(new Deadlock.Particles.Particle(),3);
    sim.RenderState.SetControlPointValue(10,new System.Numerics.Vector3(100,0,0));
    sim.RenderState.SetControlPointValue(0,System.Numerics.Vector3.Zero);
    for(int i=0;i<3;i++){
        particles.Add();
        particles.Current[i]=new Deadlock.Particles.Particle{Position=System.Numerics.Vector3.UnitY,Lifetime=1,Age=i*.25f};
    }
    constraint.GetType().GetMethod("ApplyConstraint",flags).Invoke(constraint,new object[]{particles,1f/60,sim.RenderState});
    var samples=particles.Current.ToArray().Select(p=>p.Position.X).ToArray();
    bool path=samples.SequenceEqual(new float[]{100,50,0});
    return new{Ready=true,overhead,lighting,shields,capture,checks,samples,path,Passed=overhead && lighting && path && shields && capture && regions && stats && phases && patrons.Length==2 && count && brushes && closure && reopen && contest && occupied && teams && departure && release,
        regions,totals,covered,
        occupied,teams,departure,release,
        stats,groups,phases,links,count,brushes,shopLinks,lanes=lanes.Length,centers=centers.Length,closure,reopen,contest,clips};
}
finally{scene.Destroy();}

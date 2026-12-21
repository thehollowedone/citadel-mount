var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Timed objectives").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";map.SpawnHero="";map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var boss=scene.GetAllComponents<Deadlock.DeadlockMidboss>().Single();
    var store=scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
    if(store.Dealers.Count!=4 || store.DealerOffer?.Primary!=155)
        return new{Ready=true,Passed=false,reason="dealer bindings",count=store.Dealers.Count};
    var dealer=store.Dealers[0];
    store.DealerOpensAt=2;
    var rift=scene.GetAllComponents<Deadlock.DeadlockRift>().Single();
    var points=scene.GetAllComponents<Deadlock.DeadlockCapturePoint>().ToArray();
    var camps=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Spots;
    foreach(var cp in points){cp.Initial=Vector2.Zero;cp.Seconds=new Vector2(.5f,.5f);}
    var errors=new List<string>();
    void Check(bool pass,string name){if(!pass)errors.Add(name);}
    Check(boss.BaseHealth==12500 && boss.Interval==420 && boss.Minimum==300 && boss.Count==3 &&
        boss.BuffDuration==180 && boss.Recovery.Length==3 && boss.TrooperHealth.Length==3,"pit data");
    Check(rift.Locations.Count==2 && rift.Duration==12 && rift.GiveUp==60 &&
        rift.Health.Length==4 && rift.Damage.Length==4,"rift data");
    boss.InitialDelay=2;boss.Interval=7;boss.Minimum=7;boss.DeathDelay=.3f;boss.DropTime=.6f;boss.BuffDuration=3;
    rift.First=1;rift.Duration=1;rift.Interval=6;rift.GiveUp=4;
    var away=Vector3.Up*16000;
    GameObject Spawn(int team)
    {
        var g=new GameObject(false,"Participant"){WorldPosition=away+Vector3.Right*team*128};
        var h=g.Components.Create<Deadlock.DeadlockHero>();
        h.StartAtSpawnPoint=false;h.SpawnTeam=team;g.Enabled=true;
        return g;
    }
    var amber=Spawn(2);var blue=Spawn(3);
    Tick(3);
    if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="start"};
    var buyer=blue.GetComponent<Deadlock.DeadlockHero>();
    var baseHealth=buyer.MaxHealth;
    var entrance=dealer.WorldTransform.PointToWorld(dealer.Volume.LocalBounds.Center);
    blue.WorldPosition=entrance;
    Check(!store.TryClaim(dealer,blue) && store.Dealers.All(d=>!d.Open),"early dealer claim");
    void Hit(Component.IDamageable target,float amount,bool melee=false)
    {
        var hit=new DamageInfo{Attacker=amber,Damage=amount,Position=amber.WorldPosition};
        if(melee)hit.Tags.Add("melee");
        target.OnDamage(hit);
    }
    var location=rift.Location;
    var center=rift.Locations[location].WorldPosition;
    var pit=boss.Target.Shield;
    var inside=pit.WorldTransform.PointToWorld(pit.Model.PhysicsBounds.Center)-Vector3.Up*30;
    amber.WorldPosition=inside;
    Hit(boss.Target,200);
    Check(boss.Waiting && boss.Target.DamageTaken==0,"early damage");
    for(int i=0;i<50;i++){amber.WorldPosition=center;blue.WorldPosition=center+Vector3.Right*80;Tick(1);}
    Check(rift.Contested && rift.Progress==0,"contested");
    blue.WorldPosition=away;
    for(int i=0;i<42;i++){amber.WorldPosition=center;Tick(1);}
    Check(rift.EmpoweredTeam==2 && !boss.Waiting,"capture and spawn");
    Check(store.Dealers.All(d=>d.Open) && !store.TryClaim(dealer,blue),"dealer range");
    blue.WorldPosition=entrance;
    Tick(2);
    bool claimed=store.TryClaim(dealer,blue);
    int grantBalance=scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance(blue);
    // The dealer's grant is free (DealerOffer.Price 0), so one grant leaves citadel_player_starting_gold 600 whole.
    Check(claimed && !store.TryClaim(dealer,blue) && buyer.MaxHealth==baseHealth+155 &&
        store.Items(blue).Length==1 && grantBalance==600,"single dealer grant");
    blue.WorldPosition=away;
    Hit(boss.Target,200);
    Check(boss.Target.DamageTaken==0,"outside shield");
    amber.WorldPosition=inside;
    Hit(boss.Target,100000);
    Check(boss.Waiting,"defeat");
    Tick(15);
    var rewards=scene.GetAllComponents<Deadlock.DeadlockMidbossDrop>().ToArray();
    var drops=rewards.Length;
    Check(drops==3 && rewards.All(d=>!d.Landed),"drop creation");
    Check(rewards.All(d=>d.Start.z>d.Landing.z && rewards.All(other=>other==d ||
        other.Landing.DistanceSquared(d.Landing)>=64*64)),"separate landing sites");
    foreach(var d in rewards)Hit(d,10,true);
    Check(boss.AmberStacks==0,"air claim");
    Tick(22);
    Check(rewards.All(d=>d.IsValid() && d.Landed),"landing");
    foreach(var d in rewards)
    {
        if(!d.IsValid())continue;
        amber.WorldPosition=d.WorldPosition-Vector3.Up*44+Vector3.Right*50;
        Hit(d,10);
        Check(d.IsValid(),"ranged claim");
        Hit(d,10,true);
    }
    Tick(2);
    Check(boss.AmberStacks==3 && boss.SapphireStacks==0 && !scene.GetAllComponents<Deadlock.DeadlockMidbossDrop>().Any(),"claims");
    amber.WorldPosition=away+Vector3.Right*128;
    Tick(270);
    Check(boss.AmberStacks==0 && !boss.Waiting && boss.Target.DamageTaken==0,"expiry and respawn");
    Check(rift.Location!=location && rift.State==Deadlock.DeadlockRift.Phase.Expired,"rotation and timeout");
    Check(points.Length==2 && points.All(cp=>camps.Count(s=>s.Capture==cp && s.Suspended)==3),"paired camp suspension");
    var point=points[0];
    Vector3 Center(ModelCollider c)=>c.WorldTransform.PointToWorld(c.Model.PhysicsBounds.Center)-Vector3.Up*32;
    var zone=Center(point.Volume);
    for(int i=0;i<12;i++){amber.WorldPosition=zone;blue.WorldPosition=zone;Tick(1);}
    Check(point.Contested && point.Progress==0,"team contest without override");
    amber.WorldPosition=away;
    for(int i=0;i<25;i++){blue.WorldPosition=zone;Tick(1);}
    Check(point.Team==3 && point.Phase==Deadlock.DeadlockCapturePoint.State.Captured &&
        camps.Count(s=>s.Suspended)==3 && !camps.Any(s=>s.Capture==point && s.Suspended),"capture releases one camp");
    var gate=scene.GetAllComponents<Deadlock.DeadlockLaneShop>().First(s=>s.SafeZone);
    zone=Center(gate.GetComponent<ModelCollider>());
    for(int i=0;i<12;i++){amber.WorldPosition=zone;blue.WorldPosition=zone;Tick(1);}
    Check(gate.Contested && !gate.Open,"automatic shop contest");
    routes.EndMatch();Tick(3);
    Check(!camps.Any(s=>s.Suspended) && gate.Open,"practice releases all camps and shops");
    Check(store.Dealers.All(d=>!d.Open) && store.Items(blue).Length==0 && buyer.MaxHealth==baseHealth &&
        !store.TryClaim(dealer,blue),"dealer reset");
    Check(rift.EmpoweredTeam==0 && !boss.Waiting && boss.AcceptsHits,"practice reset");
    return new{Ready=true,Passed=errors.Count==0,drops,claimed,balance=grantBalance,errors};
}
finally{scene.Destroy();}

var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(2048,2048,32);
    floor.Center=Vector3.Down*16;
    GameObject PlayerAt(float x)
    {
        var go=GameObject.Clone(PrefabFile.Load("prefabs/engine/player.prefab"),
            new CloneConfig{StartEnabled=false,Transform=new Transform(new Vector3(x,0,1))});
        foreach(var c in go.GetComponentsInChildren<Component>(true))
            if(c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk)
                c.Enabled=false;
        go.Enabled=true;
        return go;
    }
    var player=PlayerAt(-200);
    var ally=PlayerAt(100);
    var held=new GameObject(player,true,"Held tool");
    var station=new GameObject(true,"Remote profile").Components.Create<Deadlock.DeadlockOrbStation>();
    station.WorldPosition=Vector3.Up*3000;
    station.Radius=12;
    station.Lifetime=.7f;
    station.Immunity=.2f;
    station.Speed=65;
    station.SideSpeed=40;
    station.SideDuration=.3f;
    station.Offset=30;
    station.BurstMultiplier=1.5f;
    station.BurstDuration=.2f;
    Tick(4);
    var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    Deadlock.DeadlockSouls Launch(int team,int amount)=>Deadlock.DeadlockSouls.LaunchLane(station,Vector3.Zero,Vector3.Right,team,amount,held);
    void Hit(Component.IDamageable orb)=>orb.OnDamage(new DamageInfo{Damage=1,Attacker=held});
    bool practice=Launch(2,7)==null && Deadlock.DeadlockSouls.Emit(player,player,5);
    Tick(40);
    practice &= ledger.Balance(player)==5;
    ledger.BeginRound();
    bool isolated=ledger.Balance(player)==0 && Launch(1,7)==null && Launch(2,0)==null;
    var orb=Launch(3,17);
    if(!orb.IsValid())return new{Ready=true,Passed=false,reason="missing lane orb"};
    Tick(8);
    Hit(orb);
    var pos=orb.WorldPosition;
    var glow=orb.GetComponentInChildren<Deadlock.DeadlockParticleEffect>();
    var sim=(Deadlock.Particles.ParticleSystemSimulation)typeof(Deadlock.DeadlockParticleEffect).GetField("simulation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(glow);
    var body=sim.Children.Single(c=>c.Name.Contains("ambient_model"));
    var before=body.Particles.Current.ToArray();
    var diagnostic=new{orb.Total,valid=glow.IsValid(),path=glow?.Particle?.ResourcePath,playing=glow?.IsPlaying,models=before.Length,cp=sim.GetControlPoint(1).Position.ToString()};
    bool burst=orb.Total==0 && pos.z>39 && pos.z<46 && glow.IsValid() &&
        glow.Particle.ResourcePath.Contains("spirit_orb_ambient_enemy") && glow.IsPlaying;
    Tick(16);
    var after=body.Particles.Current.ToArray();
    burst &= before.Length>0 && after.Length>0 && after[0].Position.Z>before[0].Position.Z+10;
    bool lateral=Math.Abs(orb.WorldPosition.WithZ(0).Length-16)<.01f;
    ledger.TeamOf=_=>0;
    Hit(orb);
    bool spectator=orb.Total==0;
    ledger.TeamOf=null;
    Hit(orb);Hit(orb);
    bool denied=orb.Denied && orb.Total==17 && orb.Recipient==player && ledger.Balance(player)==17 &&
        !orb.GetComponent<SphereCollider>(true).Enabled;
    Tick(25);
    var reward=orb.GameObject.Children.FirstOrDefault(g=>g.Name=="Soul received");
    bool flight=reward.IsValid() && reward.WorldPosition.Distance(player.WorldPosition+Vector3.Up*36)<2 &&
        reward.GetComponent<Deadlock.DeadlockParticleEffect>()?.Particle.ResourcePath.Contains("spirit_xp_denied")==true;
    var friendly=Launch(2,9);
    // A claim holds its souls for the game's secure window (citadel_secure_gold_fixed 1.28 s), so the settle has to
    // outlast the hold before the balance moves.
    Tick(150);
    bool secured=friendly.Total==26 && friendly.Recipient==player && !friendly.Denied &&
        ledger.Balance(player)==26 && ledger.Balance(ally)==0;
    var opposing=Launch(3,12);
    Tick(150);
    bool missed=!opposing.IsValid() && ledger.Balance(player)==26;
    station.TrooperShares=new[]{1f,.54f,.36f,.25f,.2f,.16f};
    var split=Launch(2,100);
    Tick(150);
    bool shared=split.Credited==54 && split.Total==80 && ledger.Balance(player)==80 && ledger.Balance(ally)==54;
    ledger.TeamOf=p=>p==ally?3:2;
    var single=Launch(2,100);
    Tick(150);
    shared &= single.Credited==100 && ledger.Balance(player)==180 && ledger.Balance(ally)==54;
    ledger.TeamOf=null;
    var pending=Launch(2,80);
    ledger.EndRound();
    Tick(50);
    bool restored=!pending.IsValid() && ledger.Balance(player)==5;
    ledger.BeginRound();
    restored &= ledger.Balance(player)==0;
    ledger.TeamOf=_=>3;
    station.TrooperShares=Array.Empty<float>();
    var enemy=Launch(2,19);
    Tick(16);
    string Visual(Deadlock.DeadlockSouls soul,string child)=>soul.GameObject.Children.FirstOrDefault(g=>g.Name==child)
        ?.GetComponent<Deadlock.DeadlockParticleEffect>()?.Particle?.ResourcePath??"";
    bool perspective=Visual(enemy,"Soul").Contains("spirit_orb_ambient_enemy.vpcf");
    Hit(enemy);
    Tick(2);
    perspective &= enemy.Denied && Visual(enemy,"Soul impact").Contains("spirit_orb_ambient_hit_enemy.vpcf");
    var own=Launch(3,12);
    Tick(16);
    perspective &= Visual(own,"Soul").Contains("spirit_orb_ambient.vpcf");
    Hit(own);
    Tick(150);
    perspective &= !own.Denied && Visual(own,"Soul impact").Contains("spirit_orb_ambient_hit.vpcf") &&
        ledger.Balance(player)==31;
    ledger.TeamOf=null;
    ledger.EndRound();
    return new{Ready=true,Passed=practice && isolated && burst && lateral && spectator && denied && flight && secured && missed && shared && restored && perspective,shared,perspective,
        practice,isolated,burst,lateral,spectator,denied,flight,secured,missed,restored,diagnostic,position=pos.ToString()};
}
finally{scene.Destroy();}

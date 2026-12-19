var mount=await Sandbox.Mounting.Directory.Mount("citadel");
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var root=new GameObject(false,"Camp");
    var camps=root.Components.Create<Deadlock.DeadlockEncounters>();
    var cam=new GameObject(true,"Observer").Components.Create<CameraComponent>();
    cam.WorldPosition=Vector3.Up*100;
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(5000,5000,32);
    floor.Center=Vector3.Down*16;
    foreach(var x in new[]{"neutral_plant_weak","neutral_barrel_01_normal","neutral_mushroom_normal","neutral_drain_creature_normal","neutral_lantern_normal","neutral_underground_normal","trooper_ally"})
    {
        var a=new GameObject(root,true,x);
        a.WorldPosition=new Vector3(160,camps.Spots.Count*120,2);
        camps.Spots.Add(new Deadlock.DeadlockEncounters.Spot {Anchor=a,Camp="Test",Slug=x});
    }
    root.Enabled=true;
    void Step(int n){for(int f=0;f<n;f++)scene.GameTick(1f/60);}
    Step(130);
    var actors=scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Select(x=>x.DisplayName).ToArray();
    int active=camps.ActiveCount;
    var injured=scene.GetAllComponents<Deadlock.MountedPlantNpc>().First();
    var key=injured.Profile.Key;
    var maximum=injured.MaxHealth;
    injured.Health=37;
    cam.WorldPosition=Vector3.Up*3500;
    Step(65);
    int far=camps.ActiveCount;
    cam.WorldPosition=Vector3.Up*100;
    Step(100);
    int near=camps.ActiveCount;
    var returned=scene.GetAllComponents<Deadlock.MountedPlantNpc>().Single(x=>x.Profile.Key==key);
    bool preserved=returned.Health==37 && returned.MaxHealth==maximum;
    var distant=new GameObject(true,"Far observer");
    distant.WorldPosition=Vector3.Forward*4400;
    distant.Components.Create<PlayerController>();
    var local=new GameObject(false,"Mounted observer");
    local.WorldPosition=Vector3.Up*2;
    local.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
    local.Enabled=true;
    Step(65);
    bool mixed=camps.ActiveCount==6;
    local.Enabled=false;
    Step(65);
    bool unloaded=camps.ActiveCount==0;
    bool noStreamingReward=!scene.GetAllComponents<Deadlock.DeadlockSouls>().Any();
    var spot=camps.Spots.First(s=>s.Slug=="neutral_plant_weak");
    spot.Profile=new Deadlock.DeadlockNeutralProfile{Key="reward_test",Reward=85};
    spot.Center=spot.Anchor;
    local.Enabled=true;
    Step(60);
    var defender=scene.GetAllComponents<Deadlock.MountedPlantNpc>().Single(n=>n.Profile.Key=="reward_test");
    ((Component.IDamageable)defender).OnDamage(new DamageInfo{Damage=100000,Attacker=local,Position=defender.WorldPosition});
    Step(2);
    bool reward=noStreamingReward && scene.GetAllComponents<Deadlock.DeadlockSouls>().Count(s=>s.Amount==85)==1;
    distant.DestroyImmediate();
    local.DestroyImmediate();
    root.Enabled=false;
    Step(2);
    var after=scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Count();
    var target=new GameObject(false,"Practice");
    var practice=target.Components.Create<Deadlock.DeadlockPracticeTarget>();
    practice.Body=target.Components.Create<ModelRenderer>();
    practice.Body.Model=Model.Cube;
    practice.Hull=target.Components.Create<BoxCollider>();
    practice.Capacity=40;
    practice.Vault=true;
    practice.ResetDelay=15;
    target.Enabled=true;
    Step(3);
    ((Component.IDamageable)practice).OnDamage(new DamageInfo{Damage=50f,Attacker=root});
    Step(5);
    var down=new{practice.DamageTaken,body=practice.Body.Enabled,hull=practice.Hull.Enabled,gifts=scene.GetAllComponents<Prop>().Count()};
    Step(926);
    var up=new{practice.DamageTaken,body=practice.Body.Enabled,hull=practice.Hull.Enabled,gifts=scene.GetAllComponents<Prop>().Count()};
    return new{Passed=mixed&&unloaded&&reward, mixed,unloaded,reward,scene.IsEditor,Networking.IsHost,camera=scene.Camera!=null,actors,active,far,near,after,down,up,preserved};
}
finally{scene.Destroy();}

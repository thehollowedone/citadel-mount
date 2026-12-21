var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready=false };
var rows = new List<object>();
bool passed = true;
foreach (var name in new[]{"dl_hideout","dl_midtown"})
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        void Tick(int n) { for(int i=0;i<n;i++) scene.GameTick(1f/60); }
        var map = new GameObject(true,"Rewards").Components.Create<Deadlock.DeadlockMap>();
        map.MapName=name;
        map.SpawnHero="";
        map.LoadMap();
        Tick(2);
        int crateGifts=0, toughGifts=0, wrongModel=0;
        foreach(var anchor in scene.GetAllComponents<Deadlock.DeadlockEntity>())
        {
            if(anchor.Classname is not ("citadel_breakable_prop" or "citadel_breakable_prop_hideout")) continue;
            string kind=anchor.KeyValues.GetValueOrDefault("subclass_name");
            var prop=anchor.GetComponent<Prop>() ?? anchor.GetComponentInChildren<Prop>();
            var path=prop?.Model?.ResourcePath ?? "";
            bool gift=path.Contains("/xmas_giftbox",StringComparison.OrdinalIgnoreCase);
            bool tough=path.Contains("/item_crate_tough_christmas",StringComparison.OrdinalIgnoreCase);
            if(kind=="citadel_breakable_prop_wooden_crate" && gift) crateGifts++;
            else if(kind is ("citadel_breakable_prop_tough_crate" or "citadel_breakable_prop_tough_crate_hideout") && tough) toughGifts++;
            else if(gift || tough || kind is "citadel_breakable_prop_wooden_crate" or "citadel_breakable_prop_tough_crate" or "citadel_breakable_prop_tough_crate_hideout") wrongModel++;
        }
        passed &= crateGifts>0 && toughGifts>0 && wrongModel==0;
        rows.Add(new{name,crateGifts,toughGifts,wrongModel});
        var stations=scene.GetAllComponents<Deadlock.DeadlockOrbStation>().ToArray();
        bool wired=stations.Length==(name=="dl_hideout"?1:2) && stations.All(s=>s.Active && s.Radius==12 && s.Speed==65 && s.Lifetime==.7f &&
            s.Vent is {Enabled:true} && s.Vent.LocalScale.x==1.5f && s.Vent.GetComponent<ModelRenderer>().Model.IsError==false &&
            s.Practice is {Radius:12, Speed:65, LaunchSpeed:115, VisualRadius:1.2f, Offset:30, ClaimWindow:.06f, Hit.Tracks.Length:>0} &&
            s.Practice.FriendlyGlow!=s.Practice.EnemyGlow && s.Practice.FriendlyHit!=s.Practice.EnemyHit &&
            s.PracticeValue==10 && s.PracticeLifetime==.7f && s.PracticeImmunity==.2f && s.PracticeDelayMin==.4f && s.PracticeDelayMax==.7f);
        if (!wired) return new{Ready=true,Passed=false,name,count=stations.Length};
        var station=stations.First();
        var origin=new Vector3(0,0,8000);
        station.WorldPosition=origin;
        var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Scale=new Vector3(1500,1500,32);
        floor.WorldPosition=origin+Vector3.Down*16;
        var player=GameObject.Clone(PrefabFile.Load("prefabs/engine/player.prefab"),
            new CloneConfig{ StartEnabled=false,Transform=new Transform(origin+Vector3.Backward*190+Vector3.Up) });
        foreach (var c in player.GetComponentsInChildren<Component>(true))
            if(c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk)
                c.Enabled=false;
        var owner=player.GetComponent<Player>(true);
        typeof(Player).GetProperty("PlayerData").SetValue(owner,new GameObject(true,"Test stats").Components.Create<PlayerData>());
        player.Enabled=true;
        var pc=player.GetComponent<PlayerController>();
        var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
        Deadlock.DeadlockSouls Orb()=>scene.GetAllComponents<Deadlock.DeadlockSouls>().FirstOrDefault(o=>o.Flying);
        for(int i=0;i<30 && Orb()==null;i++) Tick(1);
        var orb=Orb();
        if(orb==null) return new{Ready=true,Passed=false,name,missing=true};
        var first=orb.WorldPosition;
        var launchShape=orb.GetComponent<SphereCollider>(true);
        var delay=orb.RiseDelay;
        bool rise=orb.Stage==Deadlock.DeadlockSouls.PracticeStage.Rising && !launchShape.Enabled &&
            delay>=station.PracticeDelayMin-.0001f && delay<=station.PracticeDelayMax+.0001f;
        int frames=0;
        void Hit(Component.IDamageable t,float amount=1)=>t.OnDamage(new DamageInfo{Damage=amount,Attacker=player});
        Hit(orb);
        bool immune=orb.Total==0 && !orb.Claimable && orb.OwnerTeam==2;
        for(;frames<65 && orb.IsValid() && !orb.Claimable;frames++) Tick(1);
        immune &= orb.Claimable && launchShape.Enabled && MathF.Abs(frames/60f-delay-station.PracticeImmunity)<.035f;
        Tick(1);
        var delta=orb.WorldPosition-first;
        var trace=scene.Trace.Ray(pc.EyePosition,orb.WorldPosition).IgnoreGameObjectHierarchy(player).WithoutTags("trigger").UseHitboxes().Run();
        bool traced=trace.GameObject==orb.GameObject;
        var wall=new GameObject(true,"Wall").Components.Create<BoxCollider>();
        wall.Static=true;
        wall.Scale=new Vector3(6,500,250);
        wall.WorldPosition=origin+Vector3.Backward*95+Vector3.Up*100;
        Tick(2);
        Hit(orb);
        bool blocked=orb.Total==0;
        wall.GameObject.DestroyImmediate();
        Tick(2);
        Hit(orb);Hit(orb);
        // citadel_player_starting_gold is 600 in the game; a mounted midtown round opens on that.
        int opening=name=="dl_midtown"?600:0;
        bool pending=orb.Stage==Deadlock.DeadlockSouls.PracticeStage.Processing && !orb.Claimable &&
            !launchShape.Enabled && ledger.Balance(player)==opening;
        Tick(3);
        Hit(orb);
        pending &= ledger.Balance(player)==opening;
        Tick(1);
        bool paid=orb.Total==opening+10 && !orb.Denied && ledger.Balance(player)==opening+10 && station.Practice.Hit is { Tracks.Length: > 0 } &&
            station.Practice.Hit.Tracks.All(t=>SoundFile.Load(t) is {IsValid:true});
        for(int i=0;i<200 && Orb() is not {OwnerTeam:3,Claimable:true};i++) Tick(1);
        var other=Orb();
        bool replay=other.IsValid() && other!=orb && other.OwnerTeam==3 && other.Claimable;
        if (replay) { Hit(other); Tick(4); }
        replay &= other.IsValid() && other.Denied && ledger.Balance(player)==opening+20;
        for(int i=0;i<180 && Orb() is not {Total:0};i++) Tick(1);
        var free=Orb();
        if(!free.IsValid()) return new{Ready=true,Passed=false,name,missing="next practice orb"};
        float peak=0;
        int openFrames=0;
        bool visible=false;
        float size=0;
        var duration=free.Lifetime;
        int hz=name=="dl_hideout"?144:60;
        int trailCount=0;
        for(int i=0;i<hz*2+8 && free.IsValid();i++)
        {
            if(free.Claimable) openFrames++;
            peak=Math.Max(peak,free.WorldPosition.z-origin.z);
            if(i==hz*7/4)
            {
                var fx=free.GetComponentInChildren<Deadlock.DeadlockParticleEffect>();
                var sim=(Deadlock.Particles.ParticleSystemSimulation)typeof(Deadlock.DeadlockParticleEffect)
                    .GetField("simulation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(fx);
                var model=sim.Children.Single(c=>c.Name.Contains("ambient_model")).Particles.Current.ToArray();
                trailCount=sim.Children.Single(c=>c.Name.Contains("trail_dark")).Particles.Current.ToArray().Length;
                size=model.Length==0?0:model[0].Radius;
                visible=fx.IsPlaying && Math.Abs(size-.72f)<.005f && model.Length>0 && Math.Abs(sim.GetControlPoint(1).Position.Y-1.2f)<.001f &&
                    Math.Abs(model[0].Position.Z-free.WorldPosition.z)<10;
            }
            scene.GameTick(1f/hz);
        }
        bool missed=!free.IsValid() && ledger.Balance(player)==opening+20 && duration==2 && peak>180 && openFrames>=hz && visible && trailCount>=2;
        for(int frame=0;frame<180 && Orb() is not {Claimable:true};frame++) Tick(1);
        var cancelled=Orb();
        if(cancelled is {Claimable:true}) Hit(cancelled);
        bool queued=cancelled is {Stage:Deadlock.DeadlockSouls.PracticeStage.Processing};
        station.Enabled=false;
        Tick(5);
        bool clean=queued && Orb()==null && ledger.Balance(player)==opening+20;
        passed &= rise && pending && immune && delta.z>12 && traced && blocked && paid && replay && missed && clean;
        rows.Add(new{name,wired,rise,delay,duration,peak,hz,openFrames,visible,trailCount,size,frames,pending,queued,immune,delta=delta.ToString(),traced,blocked,paid,replay,missed,clean});
        var trooper=GameObject.Clone(PrefabFile.Load("mount://citadel/entities/npcs/trooper.prefab"),
            new CloneConfig{StartEnabled=false,Transform=new Transform(origin+Vector3.Forward*150+Vector3.Up)});
        trooper.NetworkSpawn(true,null);
        station.WorldPosition=origin+Vector3.Forward*1600;
        station.Enabled=true;
        Tick(3);
        Hit(trooper.GetComponent<Deadlock.MountedLaneTrooper>(),100000);
        Tick(3);
        bool dropped=Orb()!=null && Orb().WorldPosition.Distance(origin)<300;
        rows.Add(new{name,dropped});
        passed &= dropped;
        if(name=="dl_hideout")
        {
            var tree=scene.GetAllComponents<Deadlock.DeadlockHolidayTree>().Single();
            var gifts=tree.Presents;
            var user=new GameObject(true,"Opener").Components.Create<CameraComponent>();
            user.IsMainCamera=true;
            user.Priority=-100;
            user.WorldPosition=tree.WorldPosition+Vector3.Up*48;
            var use=new Component.IPressable.Event(user,null);
            bool ready=tree.Available==3 && tree.GetComponent<Collider>().IsValid() && ((Component.IPressable)tree).Press(use);
            int Drops()=>scene.GetAllComponents<Deadlock.DeadlockSouls>().Count(o=>!o.Flying);
            var before=Drops();
            Hit(gifts[0],41); Hit(gifts[0],41);
            user.WorldPosition=gifts[1].WorldPosition+Vector3.Up*20;
            var button=(Component.IPressable)gifts[1].GetComponent<Deadlock.DeadlockHideoutButton>();
            bool opened=button.Press(use) && !button.Press(use);
            user.WorldPosition=tree.WorldPosition+Vector3.Up*48;
            Tick(2);
            var added=Drops()-before;
            var caption=(TextRenderer)tree.GetType().GetField("caption",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(tree);
            bool sign=caption.IsValid() && caption.Active && caption.GameObject.Parent==tree.GameObject && caption.Text=="1 present ready";
            var text=caption?.Text;
            Tick(245);
            bool restored=caption.IsValid() && caption.Text=="Gifts from Santa 2026";
            rows.Add(new{ready,opened,tree.Available,added,sign,restored,captionName=caption?.GameObject.Name,text,parent=caption?.GameObject.Parent?.Name,camera=scene.Camera?.GameObject.Name});
            passed &= ready && opened && tree.Available==1 && added==2 && sign && restored;
        }
        else
        {
            foreach(var s in stations) s.Enabled=false;
            Tick(100);
            var root=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().GameObject;
            var crates=scene.GetAllComponents<Deadlock.DeadlockBreakableRespawn>()
                .Where(x=>x.Active && x.GetComponent<Deadlock.DeadlockEntity>()?.Classname=="citadel_breakable_prop")
                .Select(x=>x.GetComponent<Prop>() ?? x.GetComponentInChildren<Prop>()).Where(x=>x.IsValid()).Take(2).ToArray();
            var positions=crates.Select(x=>x.WorldPosition).ToArray();
            var filled=Enumerable.Range(0,65).Count(i=>Deadlock.DeadlockSouls.Emit(root,null,2,Vector3.Up*25000));
            Deadlock.DeadlockSouls[] Live()=>scene.GetAllComponents<Deadlock.DeadlockSouls>().ToArray();
            foreach(var crate in crates) ((Component.IDamageable)crate).OnDamage(new DamageInfo{Attacker=map.GameObject,Damage=2});
            Tick(10);
            bool pressure=filled==64 && crates.Length==2 && Live().Length==64;
            for(int i=1;i<=3;i++)
            {
                Live().First(x=>x.Amount==2).GameObject.DestroyImmediate();
                Tick(12);
                pressure &= Live().Length==64-i+Math.Min(i,2) && Live().Count(x=>x.Amount==1)==Math.Min(i,2);
            }
            pressure &= positions.All(p=>Live().Any(x=>x.Amount==1 && x.WorldPosition.Distance(p)<50));
            rows.Add(new{filled,pressure,crates=crates.Length,live=Live().Length,retries=Live().Count(x=>x.Amount==1)});
            passed &= pressure;
        }
        map.Enabled=false;
        Tick(3);
        bool unloaded=!scene.GetAllComponents<Deadlock.DeadlockSouls>().Any();
        rows.Add(new{name,unloaded});
        passed &= unloaded && !scene.GetAllComponents<Deadlock.DeadlockHolidayTree>().Any();
    }
    finally {scene.Destroy();}
}
return new{Ready=true,Passed=passed,rows};

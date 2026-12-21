var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
bool passed=true;
var rows=new List<object>();
// WORLD_SIGNATURE
var worlds=new Dictionary<string,object>();
foreach(var name in new[]{"dl_hideout","dl_midtown"})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var map=new GameObject(true,"Region check").Components.Create<Deadlock.DeadlockMap>();
        map.MapName=name;map.SpawnHero="";map.LoadMap();
        worlds[name]=WorldSignature(map.GameObject);
        void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
        Tick(3);
        var areas=scene.GetAllComponents<Deadlock.DeadlockRegions>().Single();
        Vector3 Center(ModelCollider c)=>c.WorldTransform.PointToWorld(c.Model.PhysicsBounds.Center);
        var contacts=new List<Deadlock.DeadlockRegions.Region>();
        var pawn=new GameObject(false,"Visitor");
        pawn.WorldPosition=Vector3.Up*24000;
        pawn.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
        pawn.Enabled=true;
        Tick(2);
        if(name=="dl_hideout")
        {
            var zone=areas.Volumes.Single(r=>r.Type==Deadlock.DeadlockRegions.Kind.Hideout);
            var suspend=areas.Volumes.Single(r=>r.Type==Deadlock.DeadlockRegions.Kind.SuspendHideout);
            var at=Center(suspend.Volume);
            pawn.WorldPosition=at-Vector3.Up*32;
            areas.GetContacts(pawn,contacts);
            var suspended=contacts.Contains(suspend)&&!areas.InHideout(at);
            bool overlap=contacts.Contains(zone);
            suspend.Volume.Enabled=false;
            bool resumed=areas.InHideout(Center(zone.Volume))&&(!overlap||areas.InHideout(at));
            zone.Volume.Enabled=false;
            bool cleared=!areas.InHideout(at);
            passed &= suspended && resumed && cleared;
            rows.Add(new{name,suspended,overlap,resumed,cleared});
            continue;
        }
        scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single().Enabled=false;
        var camera=new GameObject(true,"Protection view").Components.Create<CameraComponent>();
        camera.IsMainCamera=true;
        camera.Priority=-100;
        var follow=new GameObject(true,"Visitor camera").Components.Create<CameraComponent>();
        follow.IsMainCamera=false;
        pawn.GetComponent<Deadlock.DeadlockHero>().Camera=follow;
        Deadlock.DeadlockParticleEffect Effect(Deadlock.DeadlockPracticeTarget target,string label)=>
            target.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true).FirstOrDefault(f=>f.GameObject.Name==label);
        Deadlock.Particles.ParticleSystemSimulation Sim(Deadlock.DeadlockParticleEffect fx)=>fx==null?null:
            (Deadlock.Particles.ParticleSystemSimulation)fx.GetType().GetField("simulation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(fx);
        var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where(t=>t.DefendingTeam>0).ToArray();
        var links=targets.Count(t=>t.Detector.IsValid());
        var radial=targets.Count(t=>t.ProtectionRange>0);
        var indices=areas.Volumes.Where(r=>r.Type==Deadlock.DeadlockRegions.Kind.PingLocation).Select(r=>r.Index).Order().ToArray();
        passed &= links==18 && radial>0 && indices.SequenceEqual(new[]{1,1,2,2,5});
        foreach(int team in new[]{2,3})
        {
            var detector=areas.Volumes.Single(r=>r.Type==Deadlock.DeadlockRegions.Kind.TrooperDetector&&r.Team==team);
            var linked=targets.Where(t=>t.Detector==detector.Volume).ToArray();
            var posts=linked.Where(t=>t.ProtectedRegen==65).ToArray();
            var core=linked.Single(t=>t.PhaseTwoHealth>0);
            var post=posts.First();
            // The class the intake resist is read from, so a row that says 43.75 shows which unit said it.
            var unit=post.GetComponent<Deadlock.DeadlockEntity>()?.Classname;
            var stats=linked.Length==9 && posts.Length==6 && linked.All(t=>t.DefendingTeam==team) &&
                core.ProtectedRegen==75 && core.RestDelay==20 && core.RestRegen==120 && post.Mitigation==65;
            void Hit(Deadlock.DeadlockPracticeTarget t,float amount)=>
                ((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=pawn,Damage=amount,Position=t.WorldPosition});
            camera.WorldPosition=post.WorldPosition+Vector3.Up*200;
            Tick(10);
            var aura=Effect(post,"Objective protection");
            var dimensions=aura?.ControlPointValues.OrderBy(x=>x.ControlPoint).Select(x=>x.Value.x).ToArray()??Array.Empty<float>();
            var live=Sim(aura)?.Particles.Count??0;
            Hit(post,100);
            var reduced=post.DamageTaken;
            Tick(2);
            var impact=Effect(post,"Protection impact");
            var burst=Sim(impact)?.Children.Sum(c=>c.Particles.Count)??0;
            var hitPoint=Sim(impact)?.GetControlPoint(4);
            Vector3 hitOrigin=hitPoint?.Position??default;
            Vector3 forward=hitPoint?.Orientation??default;
            bool oriented=hitOrigin.Distance(post.WorldPosition)<.1f &&
                forward.Dot((pawn.WorldPosition-post.WorldPosition).Normal)>.99f;
            rows.Add(new{post.AuraPath,post.AuraConfig,post.ImpactPath,post.ProtectionVisible,
                camera=scene.Camera==camera,distance=scene.Camera?.WorldPosition.Distance(post.WorldPosition),
                loaded=aura?.Particle!=null,
                aura=aura.IsValid(),impact=impact.IsValid(),children=Sim(impact)?.Children.Count});
            Tick(7);
            var healed=post.DamageTaken;
            Hit(post,10);
            Hit(post,10);
            Tick(2);
            bool reused=impact.IsValid() && Effect(post,"Protection impact")==impact &&
                post.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true).Count(f=>f.GameObject.Name=="Protection impact")==1;
            var point=Center(detector.Volume);
            Deadlock.MountedLaneTrooper Spawn(int side)
            {
                var slug=side==2?"heavy_trooper_ally":"heavy_trooper";
                var go=GameObject.Clone(PrefabFile.Load("mount://citadel/entities/npcs/"+slug+".prefab"),
                    new CloneConfig{StartEnabled=false,Transform=new Transform(point)});
                var npc=go.GetComponent<Deadlock.MountedLaneTrooper>(true);
                npc.WeaponChoices=[];
                npc.IdleBehaviour=Sandbox.Npcs.BaseCombatNpc.IdleBehaviours.HoldPost;
                go.NetworkSpawn(true,null);
                return npc;
            }
            var friend=Spawn(team);
            Tick(2);
            friend.WorldPosition=point;
            bool friendly=post.Protected();
            // An assigned attacker can retain the friendly prefab faction.
            var assignment=friend.GetType().GetProperty("MapTeam");
            assignment.SetValue(friend,5-team);
            bool assignedThreat=!post.Protected();
            assignment.SetValue(friend,0);
            friendly &= assignedThreat && post.Protected();
            var enemy=Spawn(5-team);
            Tick(2);
            enemy.WorldPosition=point;
            areas.GetContacts(enemy.GameObject,contacts);
            bool detected=contacts.Contains(detector)&&!post.Protected();
            for(int i=0;i<10;i++){enemy.WorldPosition=point;Tick(1);}
            bool hidden=!Effect(post,"Objective protection").IsValid();
            float before=post.DamageTaken;
            Hit(post,100);
            float full=post.DamageTaken-before;
            detector.Volume.Enabled=false;
            areas.GetContacts(enemy.GameObject,contacts);
            bool disabled=!post.Protected()&&!contacts.Contains(detector);
            detector.Volume.Enabled=true;
            enemy.WorldPosition=Vector3.Up*22000;
            bool left=post.Protected();
            var outer=targets.First(t=>t.DefendingTeam==team && t.ProtectionRange>0 && t.ProtectionDelay==10);
            for(int i=0;i<10;i++){enemy.WorldPosition=outer.WorldPosition+Vector3.Up*128;Tick(1);}
            bool nearby=!outer.Protected();
            enemy.GameObject.DestroyImmediate();
            friend.GameObject.DestroyImmediate();
            bool delayed=!outer.Protected();
            Tick(285);
            delayed &= !outer.Protected();
            Tick(27);
            bool restored=outer.Protected();
            detector.Volume.Enabled=false;
            Hit(core,2000);
            Tick(585);
            float resting=core.DamageTaken;
            Tick(45);
            float recovered=core.DamageTaken;
            detector.Volume.Enabled=true;
            bool rest=resting==2000 && recovered<1950 && recovered>1800;
            Tick(10);
            bool visual=live>0 && dimensions.SequenceEqual(new float[]{75,120}) && burst>0 && hidden && oriented &&
                Effect(post,"Objective protection").IsValid() && !Effect(post,"Protection impact").IsValid();
            passed &= rest && visual && reused;
            rows.Add(new{team,dimensions,live,burst,hidden,visual,oriented,hitOrigin,forward,resting,recovered,rest,reused});
            var tier2=targets.First(t=>t.DefendingTeam==team && t.AuraConfig=="tier2");
            foreach(var target in new[]{post,tier2,core})
            {
                camera.WorldPosition=target.WorldPosition+Vector3.Up*200;
                Tick(12);
                var fx=Effect(target,"Objective protection");
                var sizes=fx?.ControlPointValues.OrderBy(v=>v.ControlPoint).Select(v=>v.Value.x).ToArray()??Array.Empty<float>();
                var expected=target==post?new float[]{75,120}:target==core?new float[]{250,200}:new float[]{250,350};
                var particles=Sim(fx)?.Particles.Current.ToArray();
                var spread=particles?.Select(p=>((Vector3)p.Position).Distance(target.WorldPosition)).DefaultIfEmpty(0).Max()??0;
                if(target==tier2)
                {
                    var crown=Effect(target,"Walker crown");
                    var skin=target.Body as SkinnedModelRenderer;
                    var head=skin?.GetAttachment("head_fx");
                    var graph=target.GetComponent<Deadlock.DeadlockAnimator>();
                    string path=team==2?"tier2_boss_head_enemy_ambient.vpcf":"tier2_boss_head_ambient.vpcf";
                    float lift=(head?.Position.z??target.WorldPosition.z)-target.WorldPosition.z;
                    bool anchored=crown.IsValid() && crown.IsPlaying && crown.Particle.ResourcePath.Contains(path) &&
                        head.HasValue && crown.WorldPosition.Distance(head.Value.Position)<2 && lift>235 && lift<355 &&
                        Math.Abs(target.WorldScale.z-.85f)<.001f && graph.IsValid() && graph.IsPlaying &&
                        graph.GetId("boss_activity")=="idle_shielded";
                    rows.Add(new{team,anchored,lift,crown=crown?.Particle?.ResourcePath,activity=graph?.GetId("boss_activity")});
                    passed &= anchored;
                }
                camera.WorldPosition=Vector3.Up*24000;
                Tick(10);
                bool culled=!Effect(target,"Objective protection").IsValid();
                if(target==tier2)culled &= !Effect(target,"Walker crown").IsValid();
                passed &= sizes.SequenceEqual(expected) && spread>1 && spread<1000 && culled;
                rows.Add(new{team,target.AuraConfig,sizes,spread,culled});
            }
            Action beatHit=null;
            bool transforming=false;
            // Phase one's dying beat is the unit's four stages, 5 + 1 + 3.4 + 4.1 = 13.5 s on Time.Now, which
            // only resolves inside a tick and does not move with the scene's own frames.
            using var beat=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-100,()=>{transforming=core.Transforming;var hit=beatHit;beatHit=null;hit?.Invoke();},"Region check","Phase one beat");
            void Beat(Action hit){beatHit=hit;scene.GameTick(1f/30);}
            Beat(()=>Hit(core,50000));
            pawn.WorldPosition=Center(core.Shield);
            Beat(null);
            bool inBeat=transforming;
            Beat(()=>Hit(core,100));
            float exposed=core.DamageTaken;
            bool refused=exposed==core.Capacity && inBeat;
            pawn.WorldPosition=Vector3.Up*24000;
            System.Threading.Thread.Sleep(13600);
            Tick(412);
            bool opened=!transforming;
            pawn.WorldPosition=Center(core.Shield);
            Beat(null);
            Beat(()=>Hit(core,100));
            float second=core.DamageTaken-exposed;
            // The core keeps its own 65% protection inside the open pool, so a hero hit of 100 lands there as 35.
            bool phase=refused && opened && core.PhaseTwo && !core.BlockingBrush.Enabled && MathF.Abs(second-35)<.01f;
            // The 65-protected post is a watcher, whose m_flPlayerDamageResistPct -25 lands on intake: a hero's
            // 100 becomes 125, and 65% mitigation of that leaves 43.75.
            passed &= stats && MathF.Abs(reduced-43.75f)<.01f && healed<reduced && healed>0 && friendly && detected &&
                MathF.Abs(full-125)<.01f && disabled && left && nearby && delayed && restored && phase;
            rows.Add(new{name,team,unit,links,radial,indices,stats,reduced,healed,friendly,detected,full,disabled,left,nearby,delayed,restored,refused,opened,phase,exposed,second});
        }
    }
    finally{scene.Destroy();}
}
return new{Ready=true,Passed=passed,rows,worlds};

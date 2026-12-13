var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new{Ready=false};
var results=new List<object>();
foreach(var name in new[]{"dl_hideout","dl_midtown"})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var observer=new GameObject(true,"Practice observer");
        var camera=observer.Components.Create<CameraComponent>();
        camera.EnablePostProcessing=true;
        camera.PostProcessAnchor=observer;
        observer.Components.Create<AudioListener>();
        var mapRoot=new GameObject(true,"Map check");
        var map=mapRoot.Components.Create<Deadlock.DeadlockMap>();
        map.SpawnHero="";
        map.MapName=name;
        map.LoadMap();
        var encounters=scene.GetAllComponents<Deadlock.DeadlockEncounters>().Single();
        var anchor=encounters.Spots.First(s=>s.Anchor.Active);
        observer.WorldPosition=anchor.Anchor.WorldPosition+Vector3.Up*56;
        void Step(int n){for(int f=0;f<n;f++)scene.GameTick(1f/60);}
        Step(5);
        var spawned=scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Select(x=>x.DisplayName).ToArray();
        var active=encounters.ActiveCount;
        object practice=null;
        if(name=="dl_hideout")
        {
            var actors=scene.GetAllComponents<Sandbox.Npcs.BaseCombatNpc>().ToArray();
            var ally=actors.Single(x=>x.Faction==Sandbox.Npcs.Factions.Ally);
            var rival=actors.Single(x=>x.Faction==Sandbox.Npcs.Factions.Enemy);
            var markers=scene.GetAllComponents<Deadlock.DeadlockEntity>().Where(x=>x.Classname=="info_hero_testing_point").ToArray();
            bool Near(Sandbox.Npcs.BaseCombatNpc npc,string type,string id)=>markers.Any(x=>x.Get("PointType")==type &&
                x.Get("HeroID")==id && (x.WorldPosition-npc.WorldPosition).WithZ(0).Length<2);
            var paired=Near(ally,"3","0") && Near(rival,"1","6");
            var health=ally.Health;
            var before=rival.Health;
            Step(45);
            var peaceful=health==ally.Health && before==rival.Health;
            ((Component.IDamageable)rival).OnDamage(new DamageInfo{Damage=5,Attacker=ally.GameObject,Position=rival.WorldPosition});
            Step(65);
            var after=rival.Health;
            var passive=health==ally.Health && after==before-5 && actors.All(x=>!x.Weapon.IsValid() &&
                x.WeaponChoices.Count==0 && !x.GetComponent<Deadlock.PracticeChampion>().IsValid());
            encounters.ResetPractice();
            Step(25);
            var fresh=scene.GetAllComponents<Sandbox.Npcs.BaseCombatNpc>().ToArray();
            var reset=!ally.IsValid() && !rival.IsValid() && fresh.Length==2 &&
                fresh.Any(x=>x.Faction==Sandbox.Npcs.Factions.Enemy && x.Health==before);
            practice=new{paired,peaceful,before,after,passive,reset,ok=paired && peaceful && passive && reset};
        }
        var prop=scene.GetAllComponents<Prop>().First(p=>p.IsStatic && p.Health==1 && p.Active);
        var propPath=prop.Model.ResourcePath;
        ((Component.IDamageable)prop).OnDamage(new DamageInfo{Damage=5,Attacker=observer,Position=prop.WorldPosition});
        var target=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().First(t=>name=="dl_midtown"?t.PhaseTwoHealth>0 && t.BlockingBrush.IsValid():t.Vault && !t.GetComponent<Deadlock.DeadlockHideoutButton>().IsValid());
        var role=target.GetComponent<Deadlock.DeadlockEntity>().Classname;
        void Strike(GameObject source)=>((Component.IDamageable)target).OnDamage(new DamageInfo{Damage=target.TotalHealth,Attacker=source,Position=target.WorldPosition});
        Strike(observer);
        bool outsideRejected=false;
        if(name=="dl_midtown"){
            Step(2);
            var visitor=new GameObject(true,"Shield visitor");
            visitor.WorldPosition=Vector3.Up*24000;
            Strike(visitor);
            outsideRejected=target.ShieldActive && target.DamageTaken==target.Capacity && target.Body.Enabled && !target.BlockingBrush.Enabled;
            visitor.WorldPosition=target.Shield.WorldTransform.PointToWorld(target.Shield.Model.PhysicsBounds.Center);
            Strike(visitor);
        }
        Step(4);
        var removed=!prop.IsValid();
        var disabled=!target.Body.Enabled && !target.Hull.Enabled && (!target.BlockingBrush.IsValid() || !target.BlockingBrush.Enabled);
        var expectedResponse=name=="dl_midtown"?disabled:target.Sacrifice.IsValid() && target.DamageTaken==0
            && target.Body.Enabled && target.Hull.Enabled && target.Body is SkinnedModelRenderer skin
            && skin.Sequence.Name=="idle" && !skin.Sequence.Looping;
        var handles=scene.GetAllComponents<Deadlock.DeadlockMapAudio>().FirstOrDefault()?.PlayingCount;
        var fx=scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().Count(f=>f.Active);
        var lights=scene.GetAllComponents<Deadlock.DeadlockMapLighting>().FirstOrDefault();
        var applied=lights?.GetType().GetField("_applied",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.GetValue(lights);
        var version=mount.GetType().Assembly.GetName().Version?.ToString();
        int machines=scene.GetAllComponents<Deadlock.DeadlockSacrifice>().Count();
        int giftsWithEffects=scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().Count(b=>b.Present.IsValid()
            && !string.IsNullOrEmpty(b.ClaimParticle) && Deadlock.DeadlockParticleSystem.Load(b.ClaimParticle)!=null);
        var views=scene.GetAllComponents<Deadlock.DeadlockPointCamera>().ToArray();
        int verticalCount=views.Count(v=>v.Vertical);
        bool lazy=views.All(v=>!v.GetComponentInChildren<CameraComponent>(true).IsValid());
        var lenses=views.Select(v=>v.GetLens()).ToArray();
        bool optics=views.All(v=>{
            var lens=v.GetLens();
            var ent=v.GetComponent<Deadlock.DeadlockEntity>();
            bool vertical=ent.Classname=="point_camera_vertical_fov";
            bool hearth=ent.TargetName.EndsWith("hideout_camera_fireplace");
            return lens.IsValid() && !lens.Enabled && !lens.IsMainCamera && lens.GameObject.NetworkMode==NetworkMode.Never &&
                lens.WorldPosition.Distance(v.WorldPosition)<.01f && Vector3.Dot(lens.WorldRotation.Forward,v.WorldRotation.Forward)>.999f &&
                lens.FovAxis==(vertical?CameraComponent.Axis.Vertical:CameraComponent.Axis.Horizontal) &&
                Math.Abs(v.Aspect-(vertical?1.97406f:1))<.0001f && lens.ZNear==4 && lens.ZFar==(hearth?600:10000) &&
                lens.FieldOfView==(hearth?29.75f:name=="dl_hideout"?75:90);
        }) && views.Select(v=>v.GetLens()).SequenceEqual(lenses);
        var sample=views.First(v=>name=="dl_hideout"?v.Far==600:v.Vertical);
        var feed=sample.GetLens();
        feed.Enabled=true;
        using var capture=new Sandbox.Bitmap((int)Math.Round(160*sample.Aspect),160);
        for(int f=0;f<5;f++){Step(1);feed.RenderToBitmap(capture,false);}
        var low=1f;var high=0f;
        for(int y=0;y<capture.Height;y+=2)for(int x=0;x<capture.Width;x+=2){
            var p=capture.GetPixel(x,y);
            low=Math.Min(low,p.g);high=Math.Max(high,p.g);
        }
        bool isolated=scene.Camera==camera && feed.Active;
        sample.Enabled=false;
        Step(2);
        bool released=!feed.IsValid() && scene.Camera==camera;
        mapRoot.DestroyImmediate();
        Step(3);
        var viewpoints=new{count=views.Length,vertical=verticalCount,lazy,optics,low,high,isolated,released,clean=lenses.All(l=>!l.IsValid())};
        results.Add(new{name,version,scene.IsEditor,active,spawned,practice,propPath,removed,role,outsideRejected,disabled,expectedResponse,handles,fx,applied,machines,giftsWithEffects,
            viewpoints,remainingActors=scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Count(),remainingAudio=scene.GetAllComponents<Deadlock.DeadlockMapAudio>().Count()});
    }
    catch(Exception ex){results.Add(new{name,error=ex.ToString()});}
    finally{scene.Destroy();}
}
return new{Ready=true,Results=results};

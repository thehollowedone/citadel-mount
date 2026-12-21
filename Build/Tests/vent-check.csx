var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true) return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    var map=new GameObject(true,"Vent check").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    Tick(2);
    var v=scene.GetAllComponents<Deadlock.DeadlockVents>().SingleOrDefault();
    if(v==null)return new{Ready=false,reason="missing manager"};
    var cover=v.Cover.Count;
    var steam=v.Steam.Count;
    bool CheckSteam()
    {
        var material=Material.Load("mount://citadel/materials/effects/vent_steam_01.vmat");
        if(!material.IsValid() || material.GetFeature("F_TRANSLUCENT")!=1 ||
            material.GetFeature("F_JITTER_VERTICES")!=2 || material.GetFeature("F_WRITE_DEPTH_BEFORE_ALPHA_BLENDING")!=0 ||
            material.GetVector4("g_flOpacityScale").x is not (>0 and <.4f) || material.GetVector4("g_flAlphaAnglePower").x<=0) return false;
        var probe=new GameObject(true,"Vent camera fade");
        try
        {
            var fx=probe.Components.Create<Deadlock.DeadlockParticleEffect>();
            fx.Particle=Deadlock.DeadlockParticleSystem.Load("particles/environment/street_steam_02.vpcf");
            var access=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
            var effectType=fx.GetType();
            effectType.GetMethod("Create",access).Invoke(fx,null);
            var simulation=(Deadlock.Particles.ParticleSystemSimulation)effectType.GetField("simulation",access).GetValue(fx);
            var renderer=effectType.GetField("renderer",access).GetValue(fx);
            var layers=(System.Collections.IEnumerable)renderer.GetType().GetField("renderers",access).GetValue(renderer);
            var models=layers.Cast<object>().Single(r=>r.GetType().Name=="RenderSceneModels");
            var act=renderer.GetType().GetMethod("Act",access);
            void View(System.Numerics.Vector3 position)
            {
                simulation.SetCameraPosition(position);
                act.Invoke(renderer,new object[]{position,true});
            }
            for(int i=1;i<=180;i++) simulation.Update(1f/60,i/60f);
            View(new System.Numerics.Vector3(350,0,0));
            var pools=(System.Collections.IEnumerable)models.GetType().GetField("_instances",access).GetValue(models);
            var shell=pools.Cast<List<SceneModel>>().SelectMany(x=>x).FirstOrDefault(x=>x.RenderingEnabled && x.ColorTint.a>.1f);
            if(!shell.IsValid())return false;
            float far=shell.ColorTint.a;
            View((System.Numerics.Vector3)shell.Transform.Position);
            return shell.RenderingEnabled && shell.ColorTint.a>0 && shell.ColorTint.a<far*.2f;
        }
        finally { probe.DestroyImmediate(); }
    }
    bool softSteam=CheckSteam();
    var sound=v.Enter?.Tracks.Length==3 && v.Exit?.Tracks.Length==3;
    var wired=cover==46 && steam==1 && v.HideTime==.75f && v.Linger==.75f && v.RevealTime==.75f &&
        v.Regen==3 && v.RegenPercent==.25f && v.StaminaPercent==150 && v.GravityFactor==1.15f && v.PauseRecovery &&
        v.Cover.All(x=>x.Active && x.IsTrigger) && v.Steam.All(x=>x.Active && x.IsTrigger);
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    var center=Vector3.Up*24000;
    floor.Static=true;
    floor.Scale=new Vector3(3000,3000,32);
    floor.Center=center-Vector3.Up*16;
    BoxCollider Volume(float x)
    {
        var box=new GameObject(true,"Test steam").Components.Create<BoxCollider>();
        box.Static=true;box.IsTrigger=true;
        box.Center=center+Vector3.Forward*x+Vector3.Up*60;
        box.Scale=new Vector3(140,140,160);
        return box;
    }
    var a=Volume(-20);
    var b=Volume(20);
    var c=Volume(500);

    var type = Game.TypeLibrary.GetType<Component>( "Player" );
    var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
        new CloneConfig { StartEnabled = false, Transform = new Transform( center + Vector3.Up ) } );
    var pawn = type is null ? null : player.Components.Get( type.TargetType, FindMode.Enabled | FindMode.Disabled | FindMode.InSelf );
    if ( !pawn.IsValid() ) return new { Ready = false, cover, wired, reason = "Sandbox Player unavailable" };
    foreach ( var part in player.GetComponentsInChildren<Component>( true ) )
        if ( part != pawn && part is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
            part.Enabled = false;
    player.Enabled = true;
    Tick( 4 );
    var brush=(ModelCollider)v.Cover[0];
    var location=brush.WorldTransform.PointToWorld(brush.Model.PhysicsBounds.Center)-Vector3.Up*32;
    for(int i=0;i<30;i++){player.WorldPosition=location;Tick(1);}
    bool onMap=v.Concealed(player,null);
    var regions=scene.GetAllComponents<Deadlock.DeadlockRegions>().Single();
    var shop=regions.Volumes.First(r=>r.Type==Deadlock.DeadlockRegions.Kind.Shop);
    var area=shop.Volume.WorldTransform.PointToWorld(shop.Volume.Model.PhysicsBounds.Center)-Vector3.Up*32;
    for(int i=0;i<6;i++){player.WorldPosition=area;Tick(1);}
    var visits=new List<Deadlock.DeadlockRegions.Region>();
    regions.GetContacts(player,visits);
    bool inShop=visits.Count(r=>r==shop)==1;
    player.WorldPosition=center+Vector3.Up;
    Tick(30);
    regions.GetContacts(player,visits);
    bool leftShop=!visits.Contains(shop);
    v.Cover=[a,b];
    v.Steam=[c];
    var hp = type.GetProperty( "Health" );
    float Health() => (float)hp.GetValue( pawn );
    type.GetProperty( "MaxHealth" ).SetValue( pawn, 100f );
    hp.SetValue( pawn, 50f );

    var pc=player.GetComponent<PlayerController>();
    var outside=new GameObject(true,"Observer");
    outside.WorldPosition=center+Vector3.Right*210;
    bool early=!v.Concealed(player,outside);
    Tick(31);
    var healed=Health();
    bool single=healed>53 && healed<54;
    bool hidden=v.Concealed(player,outside) && v.Status(player)=="Concealed in steam";
    var prefab=PrefabFile.Load("mount://citadel/entities/npcs/neutral_plant_weak.prefab");
    var unit=GameObject.Clone(prefab,new CloneConfig{Transform=new Transform(outside.WorldPosition+Vector3.Up),StartEnabled=false});
    unit.NetworkSpawn(true,null);
    Tick(2);
    var npc=unit.GetComponent<Deadlock.MountedPlantNpc>();
    var visible=npc.GetType().GetMethod("Visible",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    bool Sight()=>(bool)visible.Invoke(npc,new object[]{player});
    bool lost=!Sight();
    outside.WorldPosition=center+Vector3.Right*45;
    bool shared=!v.Concealed(player,outside);
    outside.WorldPosition=center+Vector3.Right*210;
    void Report(GameObject victim,float amount,bool cancelled){
        var hit=new Component.IDamageable.DamageEvent{Victim=victim,Instigator=player,AcceptedDamage=amount,
            DamageInfo=new DamageInfo{Attacker=player,Damage=amount},Cancelled=cancelled};
        scene.RunEvent<Component.IDamageable.IEvents>(x=>x.OnDamaged(hit));
    }
    Report(player,1,false);
    Report(unit,0,false);
    Report(unit,1,true);
    bool rejected=v.Concealed(player,outside);
    var original=npc.Health;
    ((Component.IDamageable)npc).OnDamage(new DamageInfo{Attacker=player,Damage=1,Position=unit.WorldPosition});
    bool damaged=npc.Health<original;
    bool revealed=!v.Concealed(player,outside) && Sight() && v.Status(player)=="Revealed";
    var held=new GameObject(player,true,"Held tool");
    Tick(15);
    Deadlock.DeadlockVents.Reveal(held);
    Tick(15);
    revealed &= v.Status(player)=="Revealed";
    unit.DestroyImmediate();
    Tick(27);
    a.Enabled=false;
    Tick(4);
    bool overlap=v.Concealed(player,outside);
    player.WorldPosition=center+Vector3.Forward*230+Vector3.Up;
    Tick(5);
    bool linger=v.Concealed(player,outside);
    var after=Health();
    Tick(25);
    bool clear=!v.Concealed(player,outside)&&Health()==after&&v.Status(player)==null;
    player.WorldPosition=center+Vector3.Forward*500+Vector3.Up;
    pc.Body.GravityScale=.8f;
    Tick(35);
    bool neutral=pc.Body.GravityScale==.8f&&!v.Concealed(player,outside);
    v.IsEnemy=(go,brush)=>go==player && brush==c;
    Tick(35);
    bool applied=Math.Abs(pc.Body.GravityScale-.92f)<.001 && v.Concealed(player,outside);
    v.IsEnemy=null;
    Tick(4);
    bool restored=pc.Body.GravityScale==.8f&&!v.Concealed(player,outside);
    v.IsEnemy=(go,brush)=>true;
    Tick(5);
    pc.Body.GravityScale=.6f;
    v.Enabled=false;
    Tick(2);
    bool clean=pc.Body.GravityScale==.6f&&!v.Concealed(player,outside);
    player.Enabled=false;
    var actor=new GameObject(false,"Test hero");
    actor.WorldPosition=center+Vector3.Forward*500+Vector3.Up;
    var hero=actor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.InfiniteStamina=false;
    actor.Enabled=true;
    v.Enabled=true;
    Tick(8);
    var gravity=hero.EffectiveGravity;
    float RegenStep(){
        hero.GetType().GetProperty("Stamina").SetValue(hero,0f);
        hero.Simulate(default,1f/30);
        return hero.Stamina;
    }
    var paused=RegenStep();
    bool heroSteam=paused==0&&Math.Abs(gravity-hero.Gravity*1.15f)<.01;
    actor.WorldPosition=center+Vector3.Up;
    ((Component.IDamageable)hero).OnDamage(new DamageInfo{Damage=50,Attacker=outside});
    Tick(28);
    var boosted=RegenStep();
    bool heroCover=hero.Health>hero.MaxHealth-50+hero.Data.HealthRegen*28/30f+1 &&
        boosted>0&&Math.Abs(boosted-hero.Data.StaminaRegenPerSecond*2.5f/30)<.0001&&v.Concealed(actor,outside)&&hero.EffectiveGravity==hero.Gravity;
    var exit=scene.GetAllComponents<Deadlock.DeadlockMapTrigger>().First(t=>t.Destination.IsValid() && t.LaunchSpeed==0);
    var entry=new GameObject(false,"Hero entrance");
    var volume=entry.Components.Create<ModelCollider>();
    volume.Model=exit.Volume.Model;
    volume.Static=true;
    volume.IsTrigger=true;
    var gate=entry.Components.Create<Deadlock.DeadlockMapTrigger>();
    gate.Volume=volume;
    gate.Delay=.2f;
    gate.Destination=outside;
    outside.WorldRotation=Rotation.FromYaw(65);
    entry.WorldPosition=center+Vector3.Up*32-volume.Model.PhysicsBounds.Center;
    entry.Enabled=true;
    Tick(3);
    var started=gate.Inside;
    Tick(6);
    var transported=actor.WorldPosition.Distance(outside.WorldPosition)<16&&Math.Abs(hero.EyeAngles.yaw-65)<1;
    entry.Enabled=false;
    v.Enabled=false;
    var guard=GameObject.Clone(prefab,new CloneConfig{Transform=new Transform(actor.WorldPosition+Vector3.Forward*125+Vector3.Up),StartEnabled=false});
    guard.NetworkSpawn(true,null);
    Tick(12);
    var defender=guard.GetComponent<Deadlock.MountedPlantNpc>();
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    GameObject Focus()=>(GameObject)defender.GetType().GetProperty("Focus",flags).GetValue(defender);
    bool calm=!Focus().IsValid();
    ((Component.IDamageable)defender).OnDamage(new DamageInfo{Attacker=actor,Damage=1,Position=guard.WorldPosition});
    Tick(12);
    bool provoked=Focus()==actor;
    ((Component.IDamageable)hero).OnDamage(new DamageInfo{Attacker=guard,Damage=hero.MaxHealth});
    Tick(12);
    bool disengaged=hero.KnockedOut&&!Focus().IsValid();
    guard.DestroyImmediate();
    actor.WorldPosition=center+Vector3.Up;
    entry.Enabled=true;
    Tick(12);
    bool inactive=!gate.Inside && actor.WorldPosition.Distance(center)<5;
    entry.Enabled=false;
    Tick(110);
    actor.WorldPosition=center+Vector3.Up;
    gate.LaunchSpeed=500;
    outside.WorldPosition=center;
    entry.Enabled=true;
    Tick(10);
    bool invalidLaunch=gate.Inside && actor.WorldPosition.Distance(center)<5;
    outside.WorldPosition=center+Vector3.Forward*400;
    Tick(4);
    bool retried=hero.Controller.Velocity.z>50 || actor.WorldPosition.z>center.z+5;
    return new {Ready=true,Passed=softSteam&&inactive&&invalidLaunch&&retried&&calm&&provoked&&disengaged&&onMap&&inShop&&leftShop&&wired&&sound&&early&&single&&hidden&&lost&&shared&&rejected&&damaged&&revealed&&overlap&&linger&&clear&&neutral&&applied&&restored&&clean&&heroSteam&&heroCover&&started&&transported,
        softSteam,
        inactive,invalidLaunch,retried,
        calm,provoked,disengaged,
        cover,steam,sound,wired,early,healed,single,hidden,lost,shared,rejected,damaged,revealed,overlap,linger,clear,neutral,applied,restored,clean,heroSteam,heroCover,gravity,onMap,inShop,leftShop,paused,boosted,started,transported};
}
finally{scene.Destroy();}

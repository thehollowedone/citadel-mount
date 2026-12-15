var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    void Tick(int count){for(int i=0;i<count;i++)scene.GameTick(1f/30);}
    var map=new GameObject(true,"Practice teams").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    Tick(4);
    var station=scene.GetAllComponents<Deadlock.DeadlockTeamStation>().SingleOrDefault();
    var bonk=scene.GetAllComponents<Deadlock.DeadlockBonk>().SingleOrDefault();
    if(station==null || bonk==null)return new {Ready=true,Passed=false,station=station!=null,bonk=bonk!=null};
    bool wired=station.Sheet==11 && station.Tint==new Vector3(195,82,26) &&
        station.Radius==40 && station.Reach==150 && station.Respawn==1 && station.Expiration==300 &&
        new[]{station.Spawn,station.Claim,station.Punch,station.Hum,bonk.Cue}.All(x=>x?.Tracks?.Length>0) &&
        bonk.Range==32 && bonk.Volume.IsTrigger && station.Practice.Training;
    var floor=new GameObject(false,"Floor");
    floor.WorldPosition=Vector3.Up*24000;
    var shape=floor.Components.Create<BoxCollider>();
    shape.Static=true;
    shape.Scale=new Vector3(1400,1400,32);
    floor.Enabled=true;
    var feet=floor.WorldPosition+Vector3.Up*17;
    PlayerController Add(Vector3 position)
    {
        var go=new GameObject(false,"Visitor");
        go.WorldPosition=position;
        go.Tags.Add("player");
        var pc=go.Components.Create<PlayerController>();
        go.Enabled=true;
        return pc;
    }
    Deadlock.DeadlockTeamPickup Token()=>scene.GetAllComponents<Deadlock.DeadlockTeamPickup>().SingleOrDefault(t=>t.Active);
    var a=Add(feet);
    Tick(5);
    station.WorldPosition=a.EyePosition+Vector3.Forward*84;
    Tick(160);
    bool solo=Token()==null;
    var b=Add(feet+Vector3.Left*260);
    Tick(126);
    bool delayed=Token()==null;
    Tick(48);
    var token=Token();
    if(token==null)return new {Ready=true,Passed=false,solo,delayed,wired,reason="no pickup"};
    var enemy=scene.GetAllComponents<Deadlock.DeadlockTrainee>().Single(x=>x.Faction==Sandbox.Npcs.Factions.Enemy);
    var ally=scene.GetAllComponents<Deadlock.DeadlockTrainee>().Single(x=>x.Faction==Sandbox.Npcs.Factions.Ally);
    var poseField=typeof(Deadlock.DeadlockAnimator).GetField("modelSpace",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    Transform[] Pose(Deadlock.DeadlockTrainee actor)
    {
        var driver=actor.Renderer.GetComponent<Deadlock.DeadlockAnimator>();
        return driver is {Active:true,IsPlaying:true} && driver.Renderer==actor.Renderer &&
            driver.GetId("aim_set")=="idle" && driver.Graph?.Root!=null
            ? ((Transform[])poseField.GetValue(driver)).ToArray() : Array.Empty<Transform>();
    }
    var rivalPose=Pose(enemy);
    var allyPose=Pose(ally);
    var original=enemy.GetDisposition(a.GameObject);
    var other=enemy.GetDisposition(b.GameObject);
    void Hit(Deadlock.DeadlockTeamPickup item,PlayerController pc,bool melee)
    {
        var hit=new DamageInfo{Attacker=pc.GameObject,Damage=10,Position=station.WorldPosition};
        if(melee) hit.Tags.Add("melee");
        ((Component.IDamageable)item).OnDamage(hit);
    }
    Hit(token,a,false);
    Hit(token,b,true);
    bool denied=!station.Switched(a.GameObject) && !station.Switched(b.GameObject);
    Hit(token,a,true);
    Hit(token,a,true);
    Tick(5);
    bool changed=station.Switched(a.GameObject) && Token()==null &&
        enemy.GetDisposition(a.GameObject)==Sandbox.Npcs.Disposition.Friendly &&
        ally.GetDisposition(a.GameObject)==Sandbox.Npcs.Disposition.Hostile && enemy.GetDisposition(b.GameObject)==other;
    var details=new { swapped=station.Switched(a.GameObject),empty=Token()==null,
        original=original.ToString(),beforeOther=other.ToString(),second=enemy.GetDisposition(b.GameObject).ToString(),
        first=enemy.GetDisposition(a.GameObject).ToString(),friend=ally.GetDisposition(a.GameObject).ToString() };
    Tick(33);
    bool Animated(Deadlock.DeadlockTrainee actor,Transform[] first)
    {
        var next=Pose(actor);
        return first.Length>0 && first.Length==next.Length && !first.SequenceEqual(next) &&
            actor.Renderer.Active && actor.Renderer.Model.BoneCount==first.Length;
    }
    var trainees=new{rival=enemy.DisplayName,friend=ally.DisplayName,rivalBones=rivalPose.Length,allyBones=allyPose.Length,
        rivalMoves=Animated(enemy,rivalPose),allyMoves=Animated(ally,allyPose)};
    bool Facing(Deadlock.DeadlockTrainee npc)=>npc.Renderer.WorldRotation.Forward.Dot(Vector3.Backward)>.999f;
    bool posed=trainees.rival=="Abrams" && trainees.friend=="Infernus" && trainees.rivalMoves && trainees.allyMoves &&
        Facing(enemy) && Facing(ally);
    bool respawn=Token()!=null && Token()!=token;
    if(respawn)Hit(Token(),a,true);
    Tick(4);
    bool restored=!station.Switched(a.GameObject) && enemy.GetDisposition(a.GameObject)==original;
    var visitor=new GameObject(false,"Practice hero");
    visitor.WorldPosition=station.WorldPosition+Vector3.Left*90+Vector3.Down*48;
    var hero=visitor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    visitor.Enabled=true;
    Tick(40);
    var held=Token();
    var privateInstance=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var punch=hero.GetType().GetMethod("TryPracticeButton",privateInstance);
    hero.GetType().GetField("meleeDirection",privateInstance).SetValue(hero,(station.WorldPosition-visitor.WorldPosition).WithZ(0).Normal);
    punch.Invoke(hero,new object[]{true});
    bool useIgnored=held.IsValid() && Token()==held && !station.Switched(visitor);
    punch.Invoke(hero,new object[]{false});
    bool meleeAccepted=station.Switched(visitor);
    visitor.Destroy();
    b.GameObject.Destroy();
    Tick(40);
    bool gone=Token()==null;
    var field=bonk.GetType().GetField("sound",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    bonk.WorldPosition=a.WorldPosition+Vector3.Up*12;
    Tick(8);
    bool low=field.GetValue(bonk)==null;
    bonk.WorldPosition=a.EyePosition;
    Tick(8);
    var sound=field.GetValue(bonk);
    Tick(18);
    bool once=sound!=null && object.ReferenceEquals(field.GetValue(bonk),sound);
    bonk.Enabled=false;
    bool stopped=field.GetValue(bonk)==null;
    bool Target(Deadlock.DeadlockTrainee npc){
        var at=npc.WorldPosition+Vector3.Up*40;
        var tr=scene.Trace.Ray(at+npc.WorldRotation.Forward*64,at).WithoutTags("trigger","playerclip","playercontroller").UseHitboxes().Run();
        return tr.Hit && tr.GameObject==npc.GameObject && tr.GameObject.GetComponent<Component.IDamageable>()==npc;
    }
    bool friendly=Target(ally)&&ally.GetDisposition(a.GameObject)==Sandbox.Npcs.Disposition.Friendly;
    bool hostile=Target(enemy)&&enemy.GetDisposition(a.GameObject)==Sandbox.Npcs.Disposition.Hostile;
    float initial=enemy.Health;
    var chest=enemy.WorldPosition+Vector3.Up*40;
    var contact=scene.Trace.Ray(chest+Vector3.Backward*220,chest).WithCollisionRules("bullet").WithoutTags("trigger","playerclip","playercontroller").UseHitboxes().Run();
    if(contact.Hit && contact.GameObject.IsValid())
        contact.GameObject.GetComponent<Component.IDamageable>()?.OnDamage(new DamageInfo{Attacker=a.GameObject,Damage=10,Position=contact.EndPosition});
    bool hurt=enemy.Health<initial && enemy.Health>0;
    var oldRoot=enemy.GameObject;
    var entity=new GameObject(true,"Test entity");
    ((Component.IDamageable)enemy).OnDamage(new DamageInfo{Attacker=entity,Damage=initial*2,Position=enemy.WorldPosition});
    Tick(10);
    bool died=!enemy.IsValid()||enemy.Health<=0;
    Tick(200);
    bool returned=scene.GetAllComponents<Deadlock.DeadlockTrainee>().Any(t=>t!=enemy&&t.Active&&t.Faction==Sandbox.Npcs.Factions.Enemy&&t.Health==t.MaxHealth&&Facing(t));
    returned &= !oldRoot.IsValid();
    var poses=scene.GetAllComponents<Deadlock.DeadlockTrainee>().Select(t=>new{t.DisplayName,t.Health,t.MaxHealth,t.Active,root=t.WorldRotation.Yaw(),body=t.Renderer.WorldRotation.Yaw()}).ToArray();
    return new {Ready=true,Passed=useIgnored&&meleeAccepted&&friendly&&hostile&&hurt&&died&&returned&&posed&&wired&&solo&&delayed&&denied&&changed&&respawn&&restored&&gone&&low&&once&&stopped,useIgnored,meleeAccepted,trainees,poses,posed,friendly,hostile,hurt,died,returned,
        wired,solo,delayed,denied,changed,details,respawn,restored,gone,low,once,stopped,dist=a.EyePosition.Distance(station.WorldPosition)};
}
finally{scene.Destroy();}

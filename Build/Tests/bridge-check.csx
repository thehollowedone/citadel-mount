var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var source = new Scene();
List<Deadlock.DeadlockBridge.Item> pool;
string ambient, inactive;
bool wired;
object[] bindings;
var locations = new List<object>();
int count;
try
{
    using var scope = source.Push();
    var map = new GameObject( true, "Bridge spawners" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var bridges = source.GetAllComponents<Deadlock.DeadlockBridge>().ToArray();
    count = bridges.Length;
    if (count != 2) return new { Ready = false, count };
    pool = bridges[0].Items;
    ambient = bridges[0].Ambient;
    inactive = bridges[0].Inactive;
    bindings = bridges.Select(b => (object)new { b.WorldPosition, skin=b.Skin?.Model?.Name, size=b.WorldScale.ToString(),
        specs=b.Items.Select(i=> new {i.Name,i.Duration,i.Weight,i.Reach,i.Scale,stats=i.Values.Count,
            spawn=i.Spawn!=null, claim=i.Claim!=null, hum=i.Hum!=null, punch=i.Punch!=null}).ToArray() }).ToArray();
    wired = bridges.All(b => b.Delay == 300 && b.Interval == 300 && b.Items.Count == 4 && b.Skin.IsValid() &&
        b.WorldScale.x == 1.5f && b.Items.All(i=>i.Duration==160 && i.Expiration==300 && i.Reach==85 &&
        i.Weight==1 && i.Values.Count>=2 && i.Spawn!=null && i.Claim!=null && i.Punch!=null && i.Hum!=null));
    foreach(var b in bridges) { b.Enabled=false; b.Delay=.1f; b.Enabled=true; }
    for(int i=0;i<9;i++)source.GameTick(1f/30);
    foreach(var b in bridges)
    {
        var pos=b.WorldPosition;
        var token=source.GetAllComponents<Deadlock.DeadlockTeamPickup>().SingleOrDefault(t=>t.Active && t.WorldPosition.Distance(pos)<1);
        var clip=b.Skin?.Sequence.Name;
        var rays=0;
        var samples=new List<string>();
        foreach(var dir in new[]{Vector3.Forward,Vector3.Backward,Vector3.Left,Vector3.Right})
        {
            var point=pos+dir*84;
            var floor=source.Trace.Ray(point+Vector3.Up*128,point+Vector3.Down*200).WithoutTags("trigger").Run();
            var eye=floor.EndPosition+Vector3.Up*60;
            var hit=source.Trace.Ray(eye,pos).WithoutTags("trigger").Run();
            samples.Add($"{floor.EndPosition.z-pos.z} {hit.GameObject?.Name}");
            if(floor.Hit && eye.Distance(pos)<=125 && token!=null && hit.GameObject==token.GameObject) rays++;
        }
        locations.Add(new {pos=pos.ToString(),clip,rays,samples});
        wired &= rays>0 && clip is "sewer_emerge" or "sewer_idle_open";
    }
}
finally { source.Destroy(); }

var scene = new Scene();
try
{
    using var scope = scene.Push();
    void Tick( int frames ) { for ( int i = 0; i < frames; i++ ) scene.GameTick( 1f / 30 ); }
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 2048, 2048, 32 );
    floor.Center = Vector3.Down * 16;
    var type = Game.TypeLibrary.GetType<Component>( "Player" );
    var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
        new CloneConfig { StartEnabled = false, Transform = new Transform( Vector3.Up ) } );
    var pawn = type is null ? null : player.Components.Get( type.TargetType, FindMode.Enabled | FindMode.Disabled | FindMode.InSelf );
    if ( !pawn.IsValid() ) return new { Ready = false, count, wired, reason = "Sandbox Player unavailable" };
    foreach ( var c in player.GetComponentsInChildren<Component>( true ) )
        if ( c != pawn && c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
            c.Enabled = false;
    player.Enabled = true;
    Tick( 4 );
    var hp = type.GetProperty( "Health" );
    float Health() => (float)hp.GetValue( pawn );
    type.GetProperty( "MaxHealth" ).SetValue( pawn, 100f );
    hp.SetValue( pawn, 50f );

    var pc = player.GetComponent<PlayerController>();
    var speed = pc.RunSpeed;
    var rows = new List<object>();
    var ok = wired;
    foreach (var item in pool)
    {
        var anchor = new GameObject(false,"Bridge test");
        var b = anchor.Components.Create<Deadlock.DeadlockBridge>();
        b.Items = [item];
        b.Delay = .25f;
        b.Interval = 1;
        b.Ambient = ambient;
        b.Inactive = inactive;
        item.Duration = .4f;
        item.Expiration = .7f;
        anchor.WorldPosition = pc.EyePosition + Vector3.Forward * 80;
        anchor.Enabled = true;
        Tick(3);
        var delayed = b.Current == null;
        Tick(7);
        var token = scene.GetAllComponents<Deadlock.DeadlockTeamPickup>().SingleOrDefault(t=>t.Active);
        if (token==null) return new {Ready=true,Passed=false,wired,bindings,reason="missing token",rows};
        var visible = token.GetComponent<Deadlock.DeadlockParticleEffect>()?.Particle != null;
        var hit = new DamageInfo { Attacker=player, Damage=5, Position=anchor.WorldPosition };
        ((Component.IDamageable)token).OnDamage(hit);
        var rejected = b.Current == item;
        hit.Tags.Add("melee");
        var blocker = new GameObject(true,"Blocked approach").Components.Create<BoxCollider>();
        blocker.Static = true;
        blocker.Scale = new Vector3(4,160,180);
        blocker.Center = anchor.WorldPosition - Vector3.Forward*50;
        Tick(3);
        var sight=scene.Trace.Ray(pc.EyePosition,anchor.WorldPosition).IgnoreGameObjectHierarchy(player).Run();
        var barrier=sight.GameObject==blocker.GameObject;
        ((Component.IDamageable)token).OnDamage(hit);
        var obstructed = b.Current == item;
        blocker.GameObject.DestroyImmediate();
        Tick(1);
        ((Component.IDamageable)token).OnDamage(hit);
        ((Component.IDamageable)token).OnDamage(hit);
        Tick(3);
        var award = scene.GetAllComponents<Deadlock.DeadlockBridgeBonus>().SingleOrDefault(x=>x.Active);
        var beam=scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().FirstOrDefault(f=>
            f.ControlPoints.Count==2 && f.ControlPoints[1]?.Name=="Bridge reward anchor");
        var bound=award!=null && beam!=null && beam.ControlPoints[1].Parent==player && beam.ControlPoints[0].WorldPosition.Distance(anchor.WorldPosition)<1 &&
            !beam.ControlPointValues.Any(v=>v.ControlPoint==1);
        ok &= bound;
        var paid = b.Current==null && award!=null && award.Pawn==player &&
            item.Values.All(v=>award.Value(v.Name)==v.Minimum && item.Value(v.Name,40)==v.Maximum);
        var applied = item.Name switch {
            "survival_powerup_pickup" => Health()>250 && (float)type.GetProperty("MaxHealth").GetValue(pawn)==300,
            "movement_powerup_pickup" => pc.RunSpeed>speed,
            _ => paid
        };
        Tick(14);
        var expired = !award.IsValid() && b.Current==null && pc.RunSpeed==speed && (float)type.GetProperty("MaxHealth").GetValue(pawn)==100;
        Tick(18);
        var respawned = b.Current==item;
        Tick(17);
        var cleared = b.Current==null;
        anchor.DestroyImmediate();
        Tick(2);
        rows.Add(new {item.Name,bound,item.Gained,delayed,visible,rejected,barrier,first=sight.GameObject?.Name,obstructed,paid,applied,expired,respawned,cleared});
        ok &= delayed && visible && rejected && barrier && obstructed && paid && applied && expired && respawned && cleared;
    }
    player.Enabled=false;
    var actor=new GameObject(false,"Bonus actor");
    var hero=actor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.InfiniteStamina=true;
    actor.Enabled=true;
    Tick(2);
    var baseline=hero.LoadedCapacity;
    var checks=new List<object>();
    foreach(var spec in pool)
    {
        var go=new GameObject(false,"Timed effect");
        var effect=go.Components.Create<Deadlock.DeadlockBridgeBonus>();
        effect.Pawn=actor;
        effect.Spec=spec;
        go.Enabled=true;
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput(),1f/30);
        bool changed=spec.Name switch {
            "gun_powerup_pickup"=>baseline>0 && hero.LoadedCapacity==(int)MathF.Ceiling(baseline*1.35f),
            "movement_powerup_pickup"=>hero.Stamina==hero.Data.Stamina+2,
            "casting_powerup_pickup"=>hero.BridgeStat("MODIFIER_VALUE_TECH_POWER")==15,
            "survival_powerup_pickup"=>hero.BridgeStat("MODIFIER_VALUE_HEALTH_MAX")==200 &&
                hero.MaxHealth==hero.Data.MaxHealth+200 && hero.Health==hero.MaxHealth,
            _=>false
        };
        Tick(14);
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput(),1f/30);
        bool restored=hero.LoadedCapacity==baseline && hero.Stamina==hero.Data.Stamina &&
            hero.MaxHealth==hero.Data.MaxHealth && hero.Health==hero.MaxHealth && spec.Values.All(v=>hero.BridgeStat(v.Name)==0);
        checks.Add(new {spec.Name,changed,restored,baseline});
        ok &= changed && restored;
    }
    return new {Ready=true,Passed=ok,wired,bindings,rows,locations,checks};
}
finally { scene.Destroy(); }

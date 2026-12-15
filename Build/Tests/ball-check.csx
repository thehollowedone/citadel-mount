var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject(true,"Practice test").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    var ball = scene.GetAllComponents<Deadlock.DeadlockPracticeBall>().Single();
    for (int i=0;i<12;i++) scene.GameTick(1f/60);
    var home = ball.Home.WorldPosition;
    var ground=scene.Trace.Ray(home,home+Vector3.Down*40).IgnoreGameObjectHierarchy(ball.GameObject).WithoutTags("trigger").Run();
    bool grounded=ground.Hit && MathF.Abs(ground.Distance-ball.Radius)<1 && ball.WorldPosition.Distance(home)<2;
    var log=new List<object>();
    void Probe(){
        var pos=ball.WorldPosition;
        var tr=scene.Trace.Sphere(ball.Radius,pos,pos+Vector3.Up*5).IgnoreGameObjectHierarchy(ball.GameObject).WithoutTags("trigger").Run();
        var down=scene.Trace.Ray(pos,pos+Vector3.Down*800).IgnoreGameObjectHierarchy(ball.GameObject).WithoutTags("trigger").Run();
        log.Add(new{pos=pos.ToString(),speed=ball.Speed.ToString(),tr.StartedSolid,objectName=tr.GameObject?.Name,below=down.GameObject?.Name,distance=down.Distance,ball.Streak});
    }
    var actor = new GameObject(true,"Test source");
    actor.WorldPosition=home-Vector3.Forward*100;
    void Step(int n) { for(int i=0;i<n;i++) scene.GameTick(1f/60); }
    void Tap(float value) => ((Component.IDamageable)ball).OnDamage(new DamageInfo { Attacker=actor, Damage=value, Position=ball.WorldPosition });
    Step(5);
    var falling=ball.Speed;
    Tap(float.NaN);
    bool ignored=ball.Speed==falling;
    var hit=scene.Trace.Ray(home-Vector3.Forward*55,home).Run();
    Tap(12);
    var speed=ball.Speed;
    Tap(90);
    bool once=ball.Speed==speed;
    Probe();
    Step(4);
    Probe();
    var delta=ball.WorldPosition-home;
    var before=ball.Streak;
    Step(240);
    var firstBest=ball.Best;
    var travel=(ball.WorldPosition-home).WithZ(0).Length;
    var persisted=travel>30 && ball.Streak==0;
    var rb=ball.GetComponent<Rigidbody>();
    bool grabbable=rb.IsValid() && hit.Component==rb && rb.MotionEnabled && rb.Gravity && grounded;
    bool bounds=ball.CollisionRoot.IsValid() && ball.PlayBounds.Size.LengthSquared>0;
    if(!bounds) return new{Ready=true,Passed=false,bounds};
    ball.WorldPosition=ball.CollisionRoot.WorldTransform.PointToWorld(ball.PlayBounds.Mins-Vector3.One*256);
    rb.Velocity=Vector3.Down*200;
    Step(5);
    bool recovered=ball.WorldPosition.Distance(home)<3 && rb.AngularVelocity.Length<1;
    // Exercise the apex counter separately from obstacles in this particular room.
    var arena=new GameObject(true,"Clear space");
    arena.WorldPosition=new Vector3(0,0,30000);
    ball.CollisionRoot=arena;
    ball.PlayBounds=new BBox(-Vector3.One*4000,Vector3.One*4000);
    ball.Home=arena;
    ball.ReturnHome();
    Step(12);
    bool gravity=ball.Speed.z<0;
    var melee = new DamageInfo { Attacker=actor, Damage=10 };
    melee.Tags.Add("melee");
    ((Component.IDamageable)ball).OnDamage(melee);
    bool pop=ball.Speed.z>450 && ball.Speed.WithZ(0).Length<100;
    ball.ReturnHome();
    Step(12);
    for(var i=0;i<3;i++){
        actor.WorldPosition=ball.WorldPosition-Vector3.Forward*70;
        Tap(12);
        Probe();
        Step(29);
        Probe();
    }
    var run=ball.InRun;
    var count=ball.Streak;
    // Place a floor under the descending third arc. Let the host detect the
    // landing rather than calling ReturnHome or setting the replicated score.
    var impact=ball.WorldPosition;
    var floor=new GameObject(false,"Streak landing").Components.Create<BoxCollider>();
    floor.WorldPosition=impact-Vector3.Up*(ball.Radius+8.25f);
    floor.Scale=new Vector3(128,128,16);
    floor.Static=true;
    rb.Gravity=false;
    rb.Velocity=Vector3.Down;
    floor.GameObject.Enabled=true;
    Step(6);
    var reset=ball.Streak==0 && ball.Best==3 && impact.Distance(arena.WorldPosition)>30 &&
        ball.WorldPosition.Distance(arena.WorldPosition)<1 && rb.Velocity.Length<1;
    // A pending physics step can advance the ball from the sampled position.
    // Both effects must originate on the ball at impact, away from its reset point.
    var effects=arena.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true)
        .Select(p=>new{path=p.Particle?.ResourcePath,p.Active,loaded=p.Particle?.Definition!=null,
            distance=p.WorldPosition.Distance(impact),at=p.WorldPosition.ToString()}).ToArray();
    bool AtImpact(string path)=>Deadlock.DeadlockParticleSystem.Load(path) is {} particle &&
        effects.Any(e=>e.Active && e.loaded && e.path==particle.ResourcePath && e.distance<ball.Radius);
    bool shattered=AtImpact(ball.Explosion) && AtImpact(ball.Landing);
    floor.GameObject.DestroyImmediate();
    rb.Gravity=true;
    bool sounds=ball.Arc!=null && ball.Kick!=null && ball.Shatter?.Tracks is {Length:>0} &&
        ball.Shatter.Tracks.Any(path=>SoundFile.Load(path) is { IsValid:true });
    var ok=gravity && grabbable && pop && hit.GameObject==ball.GameObject && ignored && once && delta.z>0 && before==0 && firstBest==1 && persisted && recovered && count==3 && run && reset && sounds && shattered;
    Step(3);
    var initial = ball.Skin.MaterialOverride;
    var light=ball.GameObject.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>()
        .Single(p=>p.Particle?.ResourcePath?.EndsWith(ball.Ambient)==true);
    bool LightMatches(Vector3 expected)=>light.ControlPointValues.Any(v=>v.ControlPoint==3&&v.Value.Distance(expected)<.001f);
    ok &= LightMatches(new Vector3(1,0,0));
    var stages = new List<object>();
    var streakProperty = ball.GetType().GetProperty("Streak");
    ok &= ball.Stages.Select(s=>s.Count).SequenceEqual(new[]{0,3,6,10,14,18,22,26,28,32,34,38});
    foreach(var stage in ball.Stages)
    {
        // Inject each replicated score to check visual state independently of the room.
        streakProperty.SetValue(ball,stage.Count);
        Step(2);
        int rays=ball.GameObject.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>()
            .Count(p=>p.GameObject.Name=="Streak rays" && p.Particle!=null && p.Active);
        var skin=ball.Skin.MaterialOverride;
        bool bound=skin!=null && skin.IsValid && stage.Tint?.Length==3 && ball.Skin.MaterialGroup==stage.Group &&
            stage.ParticleColor is { } rgb && LightMatches(rgb) &&
            rays==(string.IsNullOrEmpty(stage.Rays)?0:1);
        ok &= bound;
        stages.Add(new{stage.Count,stage.Group,rays,bound,tint=stage.Tint?.FirstOrDefault().ToString(),stage.Exponent});
    }
    ball.ReturnHome();
    Step(3);
    bool restored=ball.Skin.MaterialOverride==initial && LightMatches(new Vector3(1,0,0)) && !ball.GameObject.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>()
        .Any(p=>p.GameObject.Name=="Streak rays" && p.Active);
    Step(12);
    rb.Gravity=false;
    Tap(12);
    bool launched=ball.Speed.z>100;
    rb.Velocity=Vector3.Forward*180;
    Step(550);
    bool continuous=launched && ball.WorldPosition.Distance(arena.WorldPosition)>1450 && rb.Velocity.x>100;
    return new {Ready=true, Passed=ok && restored && continuous, bounds,persisted,travel,recovered,continuous,launched,grounded,gravity,grabbable,pop,ignored,once,home=home.ToString(),ball.Radius,hit=hit.GameObject?.Name,speed=speed.ToString(),delta=delta.ToString(),before,firstBest,run,count,reset,sounds,shattered,effects,ball.Explosion,ball.Landing,log,stages,restored};
}
finally{scene.Destroy();}

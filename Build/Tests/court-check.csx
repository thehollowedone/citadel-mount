var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var observer = new GameObject( true, "Court observer" );
    observer.Components.Create<CameraComponent>();
    observer.Components.Create<AudioListener>();
    var map = new GameObject( true, "Court test" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var balls = scene.GetAllComponents<Deadlock.DeadlockCourtBall>().ToArray();
    if ( balls.Length != 1 ) return new { Ready = false, count = balls.Length };
    var ball = balls[0];
    var home = ball.Home.WorldPosition;
    observer.WorldPosition = home - Vector3.Forward * 65;
    void Tick( int n ) { for ( int i = 0; i < n; i++ ) scene.GameTick( 1f / 60 ); }
    void Move( Vector3 at )
    {
        ball.WorldPosition = at;
        ball.Transform.ClearInterpolation();
        ball.Body.Velocity = ball.Body.AngularVelocity = Vector3.Zero;
    }
    void Hit( float amount ) => ((Component.IDamageable)ball).OnDamage( new DamageInfo
        { Damage = amount, Attacker = observer, Position = ball.WorldPosition } );
    Tick( 3 );
    var origin = ball.WorldPosition;
    Hit( float.NaN );
    bool ignored = ball.Body.Velocity.z <= 0;
    Hit( 12 );
    var initialVelocity=ball.Body.Velocity.ToString();
    Tick( 6 );
    var offset=(ball.WorldPosition-origin).ToString();
    bool tossed = ball.WorldPosition.z > origin.z && ball.WorldPosition.x > origin.x;
    var cues = new[] { ball.Bank, ball.Score, ball.Bounce, ball.Heavy };
    bool audio = cues.All( s => s != null && s.Tracks.Length > 0 && s.Tracks.All( p => SoundFile.Load( p ) is { IsValid: true } ) );
    bool wired = ball.Baskets.Count == 2 && ball.Baskets.All( b => b.Boards.Length == 3 && b.Goal.IsTrigger &&
        b.Boards.All( x => x.IsTrigger ) && b.Template.IsValid() && b.Effect.IsValid() );
    var templates = scene.GetAllComponents<Deadlock.DeadlockEntity>().Where( e =>
        e.Classname == "citadel_hideout_ball" && e.TargetName.EndsWith( "_basketball" ) ).ToArray();
    bool hidden = templates.Length == 2 && templates.All( e => !e.GetComponent<ModelRenderer>().IsValid() && !e.GetComponent<Collider>().IsValid() );
    bool passed = ignored && tossed && audio && wired && hidden;
    var rows = new List<object>();
    ball.Body.Gravity = false;
    foreach ( var hoop in ball.Baskets )
    {
        var initial = ball.Goals;
        var banks = ball.Banks;
        var board = hoop.Boards.First();
        Move( board.WorldTransform.PointToWorld( board.LocalBounds.Center ) );
        Tick( 5 );
        var banked = ball.Banks == banks + 1 && ball.Goals == initial;
        Move( hoop.Goal.WorldTransform.PointToWorld( hoop.Goal.LocalBounds.Center ) );
        Tick( 4 );
        bool Live() => ball.Visual.Enabled && ball.Shape.Enabled && ball.Body.MotionEnabled;
        bool scored = ball.Goals == initial + 1 && Live();
        bool effect = hoop.Effect.IsValid() && hoop.Effect.IsPlaying;
        Tick( 75 );
        bool held = Live() && ball.Goals == initial + 1 && !hoop.Effect.IsPlaying;
        Move( home );
        Tick( 5 );
        Move( hoop.Goal.WorldTransform.PointToWorld( hoop.Goal.LocalBounds.Center ) );
        ball.Body.Velocity = Vector3.Down * 40;
        Tick( 4 );
        bool continued = Live() && ball.Goals == initial + 2 && ball.Body.Velocity.z < -10;
        rows.Add( new { banked, scored, effect, held, continued, ball.Goals, ball.Banks } );
        passed &= banked && scored && effect && held && continued;
    }
    var bounds=ball.PlayBounds;
    var far=ball.CollisionRoot.WorldTransform.PointToWorld(bounds.Center.WithZ(bounds.Maxs.z - 128));
    Move( far );
    Tick( 5 );
    bool distant = far.Distance(home)>1500 && ball.WorldPosition.Distance(far)<5;
    var stage=far.WithZ(bounds.Maxs.z-500);
    observer.WorldPosition=stage-Vector3.Forward*70;
    void Strike(string tag,bool heavy=false)
    {
        var hit=new DamageInfo{Damage=45,Attacker=observer,Position=ball.WorldPosition};
        hit.Tags.Add(tag);
        if(heavy)hit.Tags.Add("heavy");
        ((Component.IDamageable)ball).OnDamage(hit);
    }
    Move(stage);
    Strike("crush");Strike("fall");
    bool filtered=ball.Body.Velocity.Length<.1f;
    ball.Body.Velocity=Vector3.Right*80;
    Strike("bullet");
    var tap=ball.Body.Velocity;
    bool ranged=tap.x>0 && Math.Abs(tap.z-90)<.1f && Math.Abs(tap.Dot(Vector3.Right)-80)<.1f;
    Tick(12);Move(stage);
    Strike("melee");
    var chip=ball.Body.Velocity;
    bool light=Math.Abs(chip.Length-800)<1 && Math.Abs(chip.z-800*Math.Sin(65*Math.PI/180))<1;
    Tick(12);Move(stage);
    Strike("melee",true);
    bool heavyChip=ball.Body.Velocity.z>chip.z && ball.Body.Velocity.Length<=1201;
    Tick(12);Move(stage);
    var aim=new Transform(observer.WorldPosition,Rotation.Identity);
    var tool=GameObject.Clone(PrefabFile.Load("weapons/physgun/physgun.prefab"),new CloneConfig{Transform=aim,StartEnabled=true});
    tool.GetComponent<Rigidbody>().MotionEnabled=false;
    var gun=tool.GetComponentsInChildren<Component>(true).Single(c=>c.GetType().Name=="Physgun");
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var type=gun.GetType();
    type.GetProperty("MountedAim",flags).SetValue(gun,aim);
    var state=type.GetMethod("FindGrabbedBody",flags).Invoke(gun,new object[]{aim,false});
    type.GetProperty("_stateHovered").SetValue(gun,state);
    type.GetMethod("GrabHovered",flags).Invoke(gun,null);
    var grab=type.GetProperty("_state").GetValue(gun);
    bool grabbed=grab.GetType().GetProperty("GameObject").GetValue(grab) as GameObject==ball.GameObject &&
        (bool)grab.GetType().GetProperty("Active").GetValue(grab);
    var prior=ball.Body.Velocity;
    Strike("melee");
    bool guarded=grabbed && ball.Body.Velocity.Distance(prior)<.01f;
    tool.Enabled=false;
    tool.DestroyImmediate();
    Tick(12);Move(stage);
    var actor=new GameObject(false,"Court visitor");
    var floor=new GameObject(true,"Test floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(512,512,16);
    floor.WorldPosition=stage-Vector3.Up*94;
    actor.WorldPosition=stage-Vector3.Forward*100-Vector3.Up*86;
    var hero=actor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    actor.Enabled=true;
    Tick(2);
    var traces=new List<object>();
    void Swing(){
        actor.WorldPosition=stage-Vector3.Forward*100-Vector3.Up*hero.CameraHeight;
        hero.EyeAngles=new Angles(0,0,0);
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleePressed=true},1f/60);
        var eye=actor.WorldPosition+Vector3.Up*hero.CameraHeight;
        var trace=scene.Trace.Ray(eye,eye+hero.EyeAngles.ToRotation().Forward*hero.Data.MeleeReach)
            .Radius(8).IgnoreGameObjectHierarchy(actor).WithoutTags("deadlock_passable","trigger").Run();
        traces.Add(new {trace.Hit,trace.StartedSolid,name=trace.GameObject?.Name,eye=(eye-stage).ToString(),
            hero.Data.MeleeReach,hero.IsProxy,phase=hero.GetType().GetField("meleePhase",flags).GetValue(hero).ToString(),
            proxy=ball.Body.IsProxy,motion=ball.Body.MotionEnabled});
        hero.Simulate(default,1f/60);
    }
    var wall=new GameObject(true,"Blocked shot").Components.Create<BoxCollider>();
    wall.Scale=new Vector3(5,100,100);
    wall.Static=true;
    wall.WorldPosition=stage-Vector3.Forward*45;
    Tick(2);
    Swing();
    bool blocked=ball.Body.Velocity.Length<.1f;
    wall.GameObject.DestroyImmediate();
    Tick(70);
    Move(stage);
    Swing();
    bool launched=ball.Body.Velocity.z>650;
    Tick(72);
    Move(stage-Vector3.Up*65);
    actor.WorldPosition=stage-Vector3.Forward*100-Vector3.Up*hero.CameraHeight;
    hero.EyeAngles=new Angles(33,0,0);
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{MeleePressed=true},1f/60);
    hero.Simulate(default,1f/60);
    bool floorChip=ball.Body.Velocity.z>650;
    actor.DestroyImmediate();
    passed &= filtered && ranged && light && heavyChip && guarded && blocked && launched && floorChip;
    Move( ball.CollisionRoot.WorldTransform.PointToWorld(bounds.Center.WithZ(bounds.Mins.z - 512)) );
    Tick( 3 );
    bool recovered = ball.WorldPosition.Distance( home ) < 5;
    return new { Ready = true, Passed = passed && distant && recovered, ignored, tossed, audio, wired, hidden, recovered, distant, bounds=bounds.ToString(),
        filtered,ranged,light,heavyChip,grabbed,guarded,blocked,launched,floorChip,initialVelocity,offset,traces,
        templates = templates.Length, baskets = ball.Baskets.Count, ball.Shape.Radius, rows };
}
finally { scene.Destroy(); }

var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var results = new List<object>();
var ready = true;
var sweeps=new List<object>();
foreach(var phase in new[]{"start","end"})
{
    var asset=Deadlock.DeadlockParticleSystem.Load($"particles/environment/teleporter_pad_{phase}_windsweep.vpcf");
    var sim=new Deadlock.Particles.ParticleSystemSimulation(asset.Definition,null);
    var center=new System.Numerics.Vector3(381,-720,91);
    sim.MainControlPoint.Position=center;
    sim.Update(1f/60,1f/60);
    float maxError=0;
    for(int i=0;i<sim.Particles.Count;i++)
    {
        var p=sim.Particles.Initial[i].Position-center;
        float t=i/31f;
        float expected=1+(phase=="start"?119:174)*(1-t);
        maxError=Math.Max(maxError,Math.Abs(p.Z-expected));
        maxError=Math.Max(maxError,Math.Abs(MathF.Sqrt(p.X*p.X+p.Y*p.Y)-(30+15*t)));
    }
    ready &= sim.Particles.Count==32 && maxError<.05f;
    sweeps.Add(new{phase,count=sim.Particles.Count,maxError,first=sim.Particles.Initial[0].Position.ToString(),
        last=sim.Particles.Initial[31].Position.ToString()});
}
foreach ( var name in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var root = new GameObject( true, "Interaction check" );
        var map = root.Components.Create<Deadlock.DeadlockMap>();
        map.MapName = name;
        map.SpawnHero = "";
        map.LoadMap();
        var ropes=scene.GetAllComponents<Deadlock.DeadlockEntity>().Where(x=>x.Classname=="citadel_trigger_climb_rope" && x.Get("StartDisabled")!="1").ToArray();
        var ladders=ropes.Count(x=>x.GameObject.Tags.Has("ladder") && x.GetComponent<ModelCollider>() is {IsTrigger:true});
        var rotor=scene.GetAllComponents<Deadlock.DeadlockRotor>().SingleOrDefault();
        var initial=rotor?.LocalRotation.Forward ?? Vector3.Zero;
        var triggers = scene.GetAllComponents<Deadlock.DeadlockMapTrigger>().ToArray();
        var shops = triggers.Where( x => x.IsShop ).ToArray();
        var pads = triggers.Where( x => x.LaunchSpeed > 0 ).ToArray();
        var exits = triggers.Where( x => x.Delay == 4 ).ToArray();
        var music = shops.Count( x => x.ShopAudio.IsValid() );
        var expected = name == "dl_hideout" ? (1, 1, 0, 1) : (9, 17, 4, 8);
        var wired = (shops.Length, pads.Length, exits.Length, music) == expected
            && triggers.Count( x => x.Talker.IsValid() ) == (name == "dl_midtown" ? 1 : 0)
            && triggers.Length == shops.Length + pads.Length + exits.Length + (name == "dl_midtown" ? 1 : 0)
            && triggers.All( x => x.Volume is { IsTrigger: true } && (x.IsShop || x.Destination.IsValid() || x.Talker.IsValid()) );
        if ( !wired ) return new { Ready = false, name, Shops = shops.Length, Pads = pads.Length, Exits = exits.Length, music };

        float error = 0;
        foreach ( var pad in pads )
        {
            var delta = pad.Destination.WorldPosition - pad.Volume.WorldPosition;
            if ( !Deadlock.DeadlockMapTrigger.TryLaunch( delta, pad.LaunchSpeed, 800, out var velocity ) )
                return new { Ready = false, name, Pad = pad.GameObject.Name };
            var flight = delta.WithZ( 0 ).Length / pad.LaunchSpeed;
            error = MathF.Max( error, delta.Distance( velocity * flight - Vector3.Up * 400 * flight * flight ) );
        }
        void Tick( int count ) { for ( int i = 0; i < count; i++ ) scene.GameTick( 1f / 60 ); }
        Tick( 2 );
        var climb=scene.GetAllComponents<Deadlock.DeadlockClimbRopes>().Single();
        bool ropeSpans=climb.Volumes.Count==(name=="dl_midtown"?17:1) && climb.Volumes.Count==ropes.Length &&
            climb.Volumes.All(volume=>{
                var line=volume.GetComponentsInChildren<LineRenderer>(true).SingleOrDefault(l=>l.GameObject.Name=="Climb rope");
                if(!line.IsValid() || !line.Active || !line.UseVectorPoints || line.VectorPoints.Count!=2)return false;
                var box=volume.Model.PhysicsBounds;
                var a=volume.WorldTransform.PointToWorld(box.Center.WithZ(box.Mins.z));
                var b=volume.WorldTransform.PointToWorld(box.Center.WithZ(box.Maxs.z));
                return a.Distance(line.VectorPoints[0])<.01f && b.Distance(line.VectorPoints[1])<.01f && b.z-a.z>600;
            });
        bool ropeSpeeds=Math.Abs(climb.ClimbSpeed(1,1)-14*39.37f)<.01f &&
            Math.Abs(climb.ClimbSpeed(-1,0)+15*39.37f)<.01f &&
            Math.Abs(climb.ClimbSpeed(-1,.5f)+22.5f*39.37f)<.01f &&
            Math.Abs(climb.ClimbSpeed(-1,2)+30*39.37f)<.01f &&
            climb.ClimbSpeed(0,1)==0 && climb.ClimbSpeed(float.NaN,0)==0;
        ready &= ropeSpans && ropeSpeeds;
        bool entered = true, left = true, played = true;
        foreach ( var shop in shops.GroupBy( x => x.GetComponent<Deadlock.DeadlockEntity>().Get( "SoundName" ) ).Select( group => group.First() ) )
        {
            var player = new GameObject( false, "Shop visitor" );
            player.Tags.Add( "player" );
            player.WorldPosition = shop.WorldTransform.PointToWorld( shop.Volume.LocalBounds.Center );
            player.Components.Create<BoxCollider>().Scale = new Vector3( 18, 18, 36 );
            player.Components.Create<Rigidbody>().Gravity = false;
            player.Enabled = true;
            Tick( 6 );
            entered &= shop.Inside;
            if(shop.ShopAudio.IsValid())
                entered &= shop.ShopAudio.CanGreet && shop.ShopAudio.TryGreet() && !shop.ShopAudio.CanGreet;
            played &= !shop.ShopAudio.IsValid() || shop.ShopAudio.IsPlaying == (shop.ShopAudio.Source != null);
            player.DestroyImmediate();
            Tick( 6 );
            left &= !shop.Inside && shop.ShopAudio?.IsPlaying != true;
            left &= shop.ShopAudio?.CanGreet != true;
        }

        // Exercise a real Sandbox player hull and the mounted brush in free space.
        // Keep one full four-second charge and replay. Shorten the other three routes.
        var journeys = new List<object>();
        bool CheckMovement( Deadlock.DeadlockMapTrigger source )
        {
            var origin = Vector3.Up * 24000;
            var brush = new GameObject( false, "Isolated movement test" );
            brush.WorldPosition = origin;
            var collider = brush.Components.Create<ModelCollider>();
            collider.Model = source.Volume.Model;
            collider.Static = true;
            collider.IsTrigger = true;
            var trigger = brush.Components.Create<Deadlock.DeadlockMapTrigger>();
            trigger.Volume = collider;
            trigger.ChargeParticle = source.ChargeParticle;
            trigger.ArrivalParticle = source.ArrivalParticle;
            Deadlock.DeadlockParticleEffect[] Effects() => brush.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true).ToArray();
            int ActiveParticles(Deadlock.DeadlockParticleEffect fx)
            {
                if(!fx.IsValid() || !fx.IsPlaying) return 0;
                var sim=(Deadlock.Particles.ParticleSystemSimulation)fx.GetType().GetField("simulation",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(fx);
                return sim.Children.Sum(c=>c.Particles.Count);
            }
            trigger.Destination = new GameObject( true, "Test destination" );
            trigger.Destination.WorldPosition = origin + (source.Destination.WorldPosition - source.WorldPosition);
            trigger.Destination.WorldRotation = source.Destination.WorldRotation;
            trigger.LaunchSpeed = source.LaunchSpeed;
            trigger.Delay = exits.FirstOrDefault()==source ? source.Delay : source.Delay / 16;
            var data = source.GetComponent<Deadlock.DeadlockEntity>();
            brush.Components.Create<Deadlock.DeadlockEntity>().Outputs = data.Outputs;
            if ( source.TeleportAudio.IsValid() )
            {
                var audio = trigger.TeleportAudio = brush.Components.Create<Deadlock.DeadlockTeleportAudio>();
                audio.Enter = source.TeleportAudio.Enter;
                audio.Buildup = source.TeleportAudio.Buildup;
                audio.Appear = source.TeleportAudio.Appear;
                audio.Offset = source.TeleportAudio.Offset;
            }
            brush.Enabled = true;
            Tick( 2 );
            var feet = origin + collider.LocalBounds.Center - Vector3.Up * 36;
            var floor = new GameObject( false, "Test floor" );
            floor.WorldPosition = feet - Vector3.Up * 16;
            var support = floor.Components.Create<BoxCollider>();
            support.Scale = new Vector3( 1024, 1024, 32 );
            support.Static = true;
            floor.Enabled = true;
            var visitor = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
                new CloneConfig { StartEnabled = false, Transform = new Transform( feet, Rotation.Identity, 1 ) } );
            var pc = visitor.GetComponent<PlayerController>( true );
            var arrivals = new List<string>();
            bool delivered = true;
            trigger.OnTeleport += (actor, target) =>
            {
                arrivals.Add(target);
                delivered &= actor == visitor && visitor.WorldPosition.Distance( trigger.Destination.WorldPosition ) < 0.1f &&
                    pc.Body.Velocity.Length < 0.1f && Rotation.FromYaw( pc.EyeAngles.yaw ).Forward.Distance( trigger.Destination.WorldRotation.Forward ) < 0.01f;
            };
            foreach ( var c in visitor.GetComponentsInChildren<Component>( true ) )
                if ( c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider ) c.Enabled = false;
            visitor.Enabled = true;
            Tick( 6 );
            bool ok;
            if ( trigger.LaunchSpeed > 0 )
            {
                ok = Effects().Length == 0 && arrivals.Count == 0 && pc.Body.Velocity.z > 100 && pc.Body.Velocity.WithZ( 0 ).Length > 0.7f * trigger.LaunchSpeed;
            }
            else
            {
                var cues = trigger.TeleportAudio;
                var charge=Effects().SingleOrDefault();
                var chargingParticles=ActiveParticles(charge);
                bool anchored=charge.IsValid() && charge.WorldPosition.Distance(feet)<10;
                SoundHandle Voice( string key ) => cues?.GetType().GetField( key,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic ).GetValue( cues ) as SoundHandle;
                var started = cues.IsValid() && cues.Offset == new Vector3(0,10,100) && cues.Buildup?.FadeOut == 1 &&
                    Voice("enter") != null && Voice("buildup") != null && Voice("appear") == null;
                ok = trigger.Inside && visitor.WorldPosition.Distance( feet ) < 10;
                visitor.WorldPosition = feet + Vector3.Right * 450;
                Tick( 4 );
                ok &= !trigger.Inside;
                var cancelled = Voice("enter") == null && Voice("buildup") == null && Voice("appear") == null;
                bool cleared=charge.IsValid() && !charge.IsPlaying && Effects().Length==1;
                visitor.WorldPosition = feet;
                Tick( 11 );
                bool replayed=Effects().SingleOrDefault()==charge && ActiveParticles(charge)>0;
                if(trigger.Delay==4) Tick(225);
                bool held=trigger.Inside && Voice("buildup")!=null && Effects().Length==1 && arrivals.Count==0;
                ok &= trigger.Inside && visitor.WorldPosition.Distance( feet ) < 10 && arrivals.Count == 0;
                Tick( 9 );
                var arrival=Effects().SingleOrDefault(fx=>fx!=charge);
                var arrivalParticles=ActiveParticles(arrival);
                bool atExit=arrival.IsValid() && arrival.WorldPosition.Distance(trigger.Destination.WorldPosition)<.1f;
                var target = data.TargetName.Replace( "_teleport_trigger", "_teleporter_relay" );
                var appeared = Voice("buildup") == null && Voice("appear") is { } sound &&
                    sound.Position.Distance( trigger.Destination.WorldPosition + cues.Offset ) < 0.01f;
                ok &= visitor.WorldPosition.Distance( trigger.Destination.WorldPosition ) < 32 && delivered &&
                    arrivals.SequenceEqual( new[] { target } );
                visitor.WorldPosition = feet;
                pc.Body.Velocity = Vector3.Zero;
                Tick( trigger.Delay==4 ? 247 : 22 );
                bool reused=Effects().Length==2 && ActiveParticles(arrival)>0;
                ok &= delivered && arrivals.SequenceEqual( new[] { target, target } );
                trigger.Enabled = false;
                var stopped = Voice("appear") == null;
                Tick(2);
                bool released=Effects().Length==0;
                ok &= held && started && cancelled && appeared && stopped && anchored && chargingParticles>0 && cleared &&
                    replayed && atExit && arrivalParticles>0 && reused && released;
                journeys.Add( new { target, started, cancelled, appeared, stopped, delivered, arrivals, ok,
                    delay=trigger.Delay,held,anchored,chargingParticles,cleared,replayed,atExit,arrivalParticles,reused,released } );
            }
            visitor.DestroyImmediate();
            trigger.Destination.DestroyImmediate();
            brush.DestroyImmediate();
            floor.DestroyImmediate();
            return ok;
        }
        var launch = CheckMovement( pads[0] );
        var teleport = exits.Count( exit => exit.Destination.GetComponent<Deadlock.DeadlockEntity>().TargetName ==
            exit.GetComponent<Deadlock.DeadlockEntity>().Get( "ExitPoint" ) && CheckMovement( exit ) ) == exits.Length;
        var rotating=name!="dl_hideout" || (rotor.IsValid() && rotor.DegreesPerSecond==100 && rotor.LocalRotation.Forward.Distance(initial)>.01f);
        ready &= error < 0.01f && entered && left && played && launch && teleport && rotating && ladders==ropes.Length && ladders>0;
        results.Add( new { name, Shops = shops.Length, Pads = pads.Length, Exits = exits.Length, music, error, entered, left, played, launch, teleport, journeys, rotating, ladders, ropes=ropes.Length, ropeSpans, ropeSpeeds } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = ready, results, sweeps };

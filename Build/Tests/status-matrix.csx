// Every status the mount can apply, on a hero and on a lane trooper: the effect the host enforces, the refusal it
// produces, and the pill the HUD strip draws from. Run in the s&box console (no scene setup beyond the mount).
var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };

const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
const System.Reflection.BindingFlags Statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
const float Dt = 1f / 60f;

var errors = new List<string>();
var rows = new List<object>();

// DeadlockStatusStrip.Read turns a spec into the plate the HUD draws, so every kind in this matrix has to land
// on its own plate, and the plate read from the wire has to be the one the host draws.
var stripType = typeof( Deadlock.DeadlockHero ).Assembly.GetTypes().FirstOrDefault( t => t.Name == "DeadlockStatusStrip" );
var read = stripType?.GetMethod( "Read", Statics );
if ( read is null ) errors.Add( "the HUD strip has no Read to check against" );
string Plate( Deadlock.DeadlockStatusSpec spec ) => read is null || spec is null ? "?" : read.Invoke( null, [spec] )?.ToString() ?? "?";

// The wire the proxies draw from.
var encode = typeof( Deadlock.DeadlockStatusHost ).GetMethod( "Encode", Statics );
var decode = typeof( Deadlock.DeadlockStatusHost ).GetMethod( "TryRead", Statics );
if ( encode is null || decode is null ) errors.Add( "DeadlockStatusHost lost its wire format" );

var barrierProp = typeof( Deadlock.DeadlockHero ).GetProperty( "Barrier", Instance );
var groundSpeed = typeof( Deadlock.DeadlockHero ).GetMethod( "GroundSpeed", Instance );

void Floor( Scene scene )
{
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Center = Vector3.Down * 16;
    floor.Scale = new Vector3( 4000, 4000, 32 );
    scene.GameTick( Dt );
}

GameObject MakeHero( Scene scene, string name )
{
    var pawn = new GameObject( false, name ) { WorldPosition = new Vector3( 0, 0, 2 ) };
    var hero = pawn.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    hero.Hero = "hero_atlas";
    pawn.Enabled = true;
    for ( int i = 0; i < 3; ++i ) scene.GameTick( Dt );
    return hero.Data is null ? null : pawn;
}

Deadlock.MountedLaneTrooper MakeTrooper( Scene scene, Vector3 at )
{
    var prefab = PrefabFile.Load( "mount://citadel/entities/npcs/trooper.prefab" );
    if ( prefab is null ) return null;
    var go = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( at, Rotation.FromYaw( 180 ) ), StartEnabled = false } );
    var trooper = go?.GetComponent<Deadlock.MountedLaneTrooper>( true );
    if ( !trooper.IsValid() ) return null;
    trooper.WeaponChoices = [];
    go.NetworkSpawn( true, null );
    for ( int i = 0; i < 2; ++i ) scene.GameTick( Dt );
    return trooper;
}

// One hit through the target's own damageable, the way a bullet lands. Returns what its health actually lost.
float Hit( GameObject target, float amount, GameObject attacker, System.Func<float> health )
{
    var body = target.GetComponentInParent<Component.IDamageable>();
    if ( body is null ) return 0f;
    float before = health();
    body.OnDamage( new DamageInfo { Attacker = attacker, Position = target.WorldPosition, Damage = amount } );
    return before - health();
}

Deadlock.DeadlockStatusSpec Spec( string name, float duration, Action<Deadlock.DeadlockStatusSpec> setup = null )
{
    var spec = new Deadlock.DeadlockStatusSpec { Name = name, Duration = duration };
    setup?.Invoke( spec );
    return spec;
}

var kinds = new (string Kind, Deadlock.DeadlockStatusSpec Spec, string Plate)[]
{
    ("slow", Spec( "matrix_slow", 3f, s => s.SlowPercent = 50f ), "Slowed"),
    ("stun", Spec( "matrix_stun", 1.5f, s => s.Stunned = true ), "Stunned"),
    ("root", Spec( "matrix_root", 1.5f, s => s.Root = true ), "Rooted"),
    ("silence", Spec( "matrix_silence", 2f, s => s.Silenced = true ), "Silenced"),
    ("disarm", Spec( "matrix_disarm", 2f, s => s.Disarmed = true ), "Disarmed"),
    ("amp", Spec( "matrix_amp", 3f, s => s.DamageTakenPercent = 25f ), "Vulnerable"),
    ("dot", Spec( "matrix_dot", 1.5f, s => { s.DamagePerSecond = 20f; s.TickInterval = .5f; } ), "Burning"),
    ("barrier", Spec( "matrix_barrier", 3f, s => { s.Barrier = 125f; s.WeaponDamagePercent = 25f; s.FireRatePercent = 14f; } ), "Barrier"),
    ("fear", Spec( "matrix_fear", 2f, s => { s.Flee = true; s.FleeFrom = Vector3.Zero; s.SteerTurnRate = 180f; } ), "Feared")
};
if ( kinds.Select( k => k.Plate ).Distinct().Count() != kinds.Length )
    errors.Add( "two statuses share one HUD plate" );

foreach ( var (kind, spec, plate) in kinds )
{
    if ( Plate( spec ) != plate ) errors.Add( $"{kind}: the strip draws {Plate( spec )}, not {plate}" );

    foreach ( var side in new[] { "hero", "trooper" } )
    {
        var scene = new Scene();
        try
        {
            using var scope = scene.Push();
            Floor( scene );
            var shooter = MakeHero( scene, "Shooter" );
            var trooper = MakeTrooper( scene, new Vector3( 200, 0, 2 ) );
            var target = side == "hero" ? MakeHero( scene, "Dummy" ) : trooper?.GameObject;
            if ( !target.IsValid() )
            {
                errors.Add( $"{kind}/{side}: nothing to apply to" );
                continue;
            }

            var hero = target.GetComponentInParent<Deadlock.DeadlockHero>();
            var npc = target.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
            System.Func<float> health = hero.IsValid() ? () => hero.Health : () => npc.Health;
            float startHealth = health();
            float walk = npc.IsValid() && npc.Movement.IsValid() ? npc.Movement.WalkSpeed : 0f;

            if ( !Deadlock.DeadlockStatus.Apply( target, spec ) )
            {
                errors.Add( $"{kind}/{side}: Apply refused the status" );
                continue;
            }
            scene.GameTick( Dt );

            var host = target.GetComponentInParent<Deadlock.DeadlockStatusHost>();
            if ( !host.IsValid() ) { errors.Add( $"{kind}/{side}: no status host on the target" ); continue; }

            var checks = new List<(string What, bool Ok)>();
            void Expect( string what, bool ok ) => checks.Add( (what, ok) );
            var fearStart = target.WorldPosition;

            switch ( kind )
            {
                case "slow":
                    Expect( $"MovementScale {host.MovementScale}", Math.Abs( host.MovementScale - .5f ) < .001f );
                    Expect( $"SyncedSlowPercent {host.SyncedSlowPercent}", Math.Abs( host.SyncedSlowPercent - 50f ) < .01f );
                    if ( npc.IsValid() && npc.Movement.IsValid() )
                        Expect( $"movement layer walks {npc.Movement.WalkSpeed} of {walk}", Math.Abs( npc.Movement.WalkSpeed - walk * .5f ) < .01f );
                    break;

                case "stun":
                    Expect( "IsStunned", Deadlock.DeadlockStatus.IsStunned( target ) );
                    Expect( $"SyncedHolds {host.SyncedHolds}", (host.SyncedHolds & Deadlock.DeadlockStatusHost.StunHold) != 0 );
                    if ( npc.IsValid() )
                    {
                        Expect( "movement held", !npc.Movement.IsValid() || !npc.Movement.Enabled );
                        Expect( "senses held", !npc.Senses.IsValid() || !npc.Senses.Enabled );
                    }
                    if ( hero.IsValid() )
                        Expect( $"GroundSpeed {groundSpeed.Invoke( hero, null )}", (float)groundSpeed.Invoke( hero, null ) == 0f );
                    break;

                case "root":
                    Expect( "IsHeld", Deadlock.DeadlockStatus.IsHeld( target ) );
                    Expect( "not stunned", !Deadlock.DeadlockStatus.IsStunned( target ) );
                    if ( npc.IsValid() )
                    {
                        Expect( "movement held", !npc.Movement.IsValid() || !npc.Movement.Enabled );
                        Expect( "senses kept", !npc.Senses.IsValid() || npc.Senses.Enabled );
                    }
                    if ( hero.IsValid() )
                        Expect( $"GroundSpeed {groundSpeed.Invoke( hero, null )}", (float)groundSpeed.Invoke( hero, null ) == 0f );
                    break;

                case "silence":
                    Expect( "IsSilenced", Deadlock.DeadlockStatus.IsSilenced( target ) );
                    Expect( "not stunned", !Deadlock.DeadlockStatus.IsStunned( target ) );
                    break;

                case "disarm":
                    Expect( "IsDisarmed", Deadlock.DeadlockStatus.IsDisarmed( target ) );
                    Expect( "not stunned", !Deadlock.DeadlockStatus.IsStunned( target ) );
                    break;

                case "fear":
                    Expect( "IsFeared", Deadlock.DeadlockStatus.IsFeared( target ) );
                    Expect( $"SyncedFlee {host.SyncedFlee} at {host.SyncedSteerTurnRate}", host.SyncedFlee && Math.Abs( host.SyncedSteerTurnRate - 180f ) < .01f );
                    Expect( "not held", !Deadlock.DeadlockStatus.IsHeld( target ) );
                    if ( hero.IsValid() )
                        Expect( $"GroundSpeed {groundSpeed.Invoke( hero, null )}", (float)groundSpeed.Invoke( hero, null ) > 0f );
                    break;

                case "amp":
                    Expect( $"DamageTakenScale {host.DamageTakenScale}", Math.Abs( host.DamageTakenScale - 1.25f ) < .001f );
                    // A hero's intake scales the hit itself; a pawn's amp rides its own damage event. Either way 100
                    // of incoming damage costs 125.
                    float lost = Hit( target, 100f, shooter, health );
                    Expect( $"health loss {lost} for a 100 hit", Math.Abs( lost - 125f ) < 1f );
                    break;

                case "dot":
                    float lowest = startHealth;
                    for ( int i = 0; i < 108; ++i ) { scene.GameTick( Dt ); lowest = Math.Min( lowest, health() ); }
                    float burnt = startHealth - lowest;
                    Expect( $"burned {burnt} over 1.5 s at 20/s", burnt is > 24f and < 40f );
                    break;

                default:
                    Expect( $"BarrierPool {host.BarrierPool}", Math.Abs( host.BarrierPool - 125f ) < .01f );
                    Expect( $"WeaponDamageScale {host.WeaponDamageScale}", Math.Abs( host.WeaponDamageScale - 1.25f ) < .001f );
                    Expect( $"FireRateScale {host.FireRateScale}", Math.Abs( host.FireRateScale - 1.14f ) < .001f );
                    if ( hero.IsValid() )
                    {
                        float pool = (float)barrierProp.GetValue( hero );
                        Expect( $"hero barrier {pool}", pool is > 124f and < 126f );
                        Expect( $"weapon buff {hero.BuffWeaponDamage}", Math.Abs( hero.BuffWeaponDamage - 25f ) < .01f );
                        float kept = Hit( target, 100f, shooter, health );
                        Expect( $"barrier took the 100 hit ({kept} lost)", kept < .01f );
                    }
                    else
                    {
                        float kept = Hit( target, 100f, shooter, health );
                        Expect( $"barrier took the 100 hit ({kept} lost)", kept < .01f );
                        Expect( $"pool left {host.BarrierPool}", Math.Abs( host.BarrierPool - 25f ) < .5f );
                    }
                    break;
            }

            // A pawn's rifle answers a stun and a disarm by refusing to fire, and a root leaves the trigger alone.
            if ( !hero.IsValid() && trooper.IsValid() )
            {
                var playerShot = trooper.GetType().GetMethod( "PlayerShot", Instance );
                bool fired = (bool)playerShot.Invoke( trooper, [shooter] );
                if ( kind is "stun" or "disarm" ) Expect( "fire refused", !fired );
                else if ( kind == "root" ) Expect( "fire kept under a root", fired );
            }

            // The strip's input on every machine: the pills, then the wire a proxy draws from.
            var pills = host.Snapshot().ToArray();
            Expect( $"HUD pills ({pills.Length})", pills.Length == 1 && Math.Abs( pills[0].TimeLeft - spec.Duration ) < .15f );
            Expect( $"HUD plate {Plate( pills.Length == 1 ? pills[0].Spec : null )}", Plate( pills.Length == 1 ? pills[0].Spec : null ) == plate );
            if ( encode is not null && decode is not null )
            {
                var wire = (string)encode.Invoke( null, [spec, spec.Duration] );
                var args = new object[] { wire, null, 0f };
                bool parsed = (bool)decode.Invoke( null, args );
                var back = args[1] as Deadlock.DeadlockStatusSpec;
                Expect( "wire round trip", parsed && back is not null && Plate( back ) == plate &&
                    Math.Abs( back.SlowPercent - spec.SlowPercent ) < .01f && Math.Abs( back.Barrier - spec.Barrier ) < .01f &&
                    back.Stunned == spec.Stunned && back.Root == spec.Root && back.Silenced == spec.Silenced &&
                    back.Disarmed == spec.Disarmed );
            }
            Expect( $"host published the strip ({host.StripSeq}/{host.Strip.Count})", host.StripSeq > 0 && host.Strip.Count == 1 );

            int failed = checks.Count( c => !c.Ok );
            foreach ( var (what, ok) in checks )
                if ( !ok ) errors.Add( $"{kind}/{side}: {what}" );
            rows.Add( new { kind, side, plate, checks = checks.Count, failed } );

            // Past the duration, everything the status took comes back.
            float drove = 0f;
            for ( int i = 0; i < 300; ++i )
            {
                scene.GameTick( Dt );
                drove = Math.Max( drove, (target.WorldPosition - fearStart).WithZ( 0f ).Length );
            }
            bool clean = !host.Snapshot().Any() && Math.Abs( host.MovementScale - 1f ) < .001f && host.SyncedHolds == 0 &&
                !host.SyncedFlee;
            if ( npc.IsValid() )
            {
                clean &= !npc.Movement.IsValid() || (Math.Abs( npc.Movement.WalkSpeed - walk ) < .01f && npc.Movement.Enabled);
                clean &= !npc.Senses.IsValid() || npc.Senses.Enabled;
            }
            if ( hero.IsValid() ) clean &= (float)groundSpeed.Invoke( hero, null ) > 0f;
            if ( !clean )
                errors.Add( $"{kind}/{side}: the status did not come back off (slow {host.SyncedSlowPercent}, holds {host.SyncedHolds})" );

            // Under the fear the body walks away from the point: the drive is the status, not the brain beside it.
            if ( kind == "fear" && drove < 8f )
                errors.Add( $"{kind}/{side}: the fear moved the body {drove:F1} units" );
        }
        catch ( Exception ex ) { errors.Add( $"{kind}/{side}: {ex.GetType().Name}: {ex.Message}" ); }
        finally { scene.Destroy(); }
    }
}

return new { Ready = true, Passed = errors.Count == 0, errors, Rows = rows };

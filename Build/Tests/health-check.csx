var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var source = new Scene();
bool wired;
int count;
try
{
    using var scope = source.Push();
    var map = new GameObject( true, "Health spawners" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var packs = source.GetAllComponents<Deadlock.DeadlockFloatingHealth>().ToArray();
    count = packs.Length;
    wired = count == 36 && packs.All( x => !x.Available && x.Delay == 180 && x.Respawn == 120 && x.Radius == 138 &&
        x.Percent == 14 && x.Duration == 4 && x.CheckSight &&
        x.GetComponent<Deadlock.DeadlockEntity>()?.Get( "subclass_name" ) == "citadel_pickup_floating_health" &&
        x.Ambient == "particles/environment/health_pack_floating_world.vpcf" && !string.IsNullOrEmpty( x.Claim ) &&
        !string.IsNullOrEmpty( x.Gained ) );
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
    var point = new GameObject( false, "Short test cycle" );
    point.WorldPosition = new Vector3( 256, 0, 36 );
    var pack = point.Components.Create<Deadlock.DeadlockFloatingHealth>();
    if ( !typeof(Sandbox.Internal.IUpdateSubscriber).IsAssignableFrom( pack.GetType() ) )
        return new { Ready = false, count, wired, reason = "Floating health is not scheduled for updates" };
    pack.Delay = 1;
    pack.Respawn = 6;
    pack.Percent = 14;
    pack.Duration = 4;
    pack.Radius = 138;
    pack.CheckSight = true;
    point.Enabled = true;
    Tick( 15 );
    bool delayed = !pack.Available;
    Tick( 22 );
    bool range = pack.Available && !pack.Recipient.IsValid() && Health() == 50;
    var wall = new GameObject( true, "Barrier" ).Components.Create<BoxCollider>();
    wall.Static = true;
    wall.Scale = new Vector3( 6, 200, 200 );
    wall.Center = new Vector3( 52, 0, 100 );
    point.WorldPosition = new Vector3( 104, 0, 36 );
    Tick( 21 );
    bool occluded = pack.Available && !pack.Recipient.IsValid() && Health() == 50;
    hp.SetValue( pawn, 100f );
    wall.GameObject.DestroyImmediate();
    Tick( 21 );
    bool skippedFull = pack.Available && !pack.Recipient.IsValid();
    hp.SetValue( pawn, 50f );
    Tick( 75 );
    var halfway = Health();
    bool gradual = !pack.Available && halfway > 55 && halfway < 59;
    Tick( 75 );
    var final = Health();
    bool exact = !pack.Available && Math.Abs( final - 64f ) < .01f;
    hp.SetValue( pawn, 100f );
    Tick( 60 );
    bool returned = pack.Available;
    hp.SetValue( pawn, 98f );
    Tick( 60 );
    bool capped = Health() == 100 && !pack.Available;
    player.Enabled = false;
    Tick( 190 );
    var actor = new GameObject( false, "Practice patient" );
    actor.WorldPosition = Vector3.Up;
    var hero = actor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    actor.Enabled = true;
    Tick( 8 );
    void Damage( float amount ) => ((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = amount, Attacker = point } );
    Damage( float.NaN );
    Damage( -50 );
    bool healthy = pack.Available && hero.Health == hero.MaxHealth && hero.MaxHealth > 0;
    Damage( hero.MaxHealth / 2 );
    bool switched = hero.SelectHero( Deadlock.DeadlockHero.AvailableHeroes().First( h => h.Name != hero.Hero ).Name )
        && Math.Abs( hero.Health / hero.MaxHealth - .5f ) < .001f;
    Tick( 155 );
    float fraction = hero.Health / hero.MaxHealth;
    bool treated = !pack.Available && fraction >= .639f && fraction < .8f;
    Damage( hero.MaxHealth );
    actor.WorldPosition += Vector3.Right * 80;
    Tick( 75 );
    bool down = hero.KnockedOut && pack.Available && !pack.Recipient.IsValid();
    Tick( 55 );
    bool recovered = hero.Health == hero.MaxHealth && actor.WorldPosition.Distance( Vector3.Up ) < 4;
    var passed = wired && delayed && range && occluded && skippedFull && gradual && exact && returned && capped &&
        healthy && switched && treated && down && recovered;
    return new { Ready = true, Passed = passed, count, wired, delayed, range, occluded, skippedFull, gradual, halfway, exact, final, returned, capped,
        healthy, switched, treated, fraction, down, recovered, hero.MaxHealth };
}
finally { scene.Destroy(); }

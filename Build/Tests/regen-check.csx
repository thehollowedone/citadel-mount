var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true || Game.TypeLibrary.GetType<Component>( "Player" ) is not { } type )
    return new { Ready = false };
var rows = new List<object>();
bool passed = true;
foreach ( var name in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        void Tick( int n ) { for ( int i = 0; i < n; i++ ) scene.GameTick( 1f / 30 ); }
        var map = new GameObject( true, "Spawn room" ).Components.Create<Deadlock.DeadlockMap>();
        map.MapName = name;
        map.SpawnHero = "";
        map.LoadMap();
        var zones = scene.GetAllComponents<Deadlock.DeadlockRegenerationZone>().ToArray();
        var teams = zones.Select( z => z.GetComponent<Deadlock.DeadlockEntity>()?.Get( "teamnumber" ) ).OrderBy( s => s ).ToArray();
        var wired = teams.SequenceEqual( name == "dl_midtown" ? new[] { "2", "3" } : new[] { "2" } ) &&
            zones.All( z => z.Active && z.Volume is { Active: true, IsTrigger: true } &&
                z.Volume.GameObject == z.GameObject && z.GetComponent<Deadlock.DeadlockEntity>().Classname == "func_regenerate" );
        passed &= wired;
        rows.Add( new { name, teams, wired } );
        if ( !wired ) continue;
        foreach ( var source in zones )
        {
            // Copy the authored brush into free space so base geometry and NPCs
            // cannot affect the result. Keep its source orientation and collision model.
            var brush = new GameObject( false, "Isolated regeneration" );
            brush.WorldPosition = Vector3.Up * 24000;
            brush.WorldRotation = source.WorldRotation;
            var volume = brush.Components.Create<ModelCollider>();
            volume.Model = source.Volume.Model;
            volume.Static = true;
            volume.IsTrigger = true;
            var zone = brush.Components.Create<Deadlock.DeadlockRegenerationZone>();
            zone.Volume = volume;
            brush.Enabled = true;
            Tick( 3 );
            var feet = zone.WorldTransform.PointToWorld( zone.Volume.LocalBounds.Center ) - Vector3.Up * 36;
            var ground = new GameObject( false, "Test floor" );
            ground.WorldPosition = feet - Vector3.Up * 16;
            var floor = ground.Components.Create<BoxCollider>();
            floor.Scale = new Vector3( 1024, 1024, 32 );
            floor.Static = true;
            ground.Enabled = true;
            var player = GameObject.Clone( PrefabFile.Load( "prefabs/engine/player.prefab" ),
                new CloneConfig { StartEnabled = false, Transform = new Transform( feet ) } );
            var pawn = player.Components.Get( type.TargetType, FindMode.Enabled | FindMode.Disabled | FindMode.InSelf );
            if ( !pawn.IsValid() ) return new { Ready = false, name, reason = "No Sandbox player" };
            foreach ( var c in player.GetComponentsInChildren<Component>( true ) )
                if ( c != pawn && c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk )
                    c.Enabled = false;
            player.Enabled = true;
            Tick( 6 );
            var hp = type.GetProperty( "Health" );
            float Health() => (float)hp.GetValue( pawn );
            type.GetProperty( "MaxHealth" ).SetValue( pawn, 120f );
            hp.SetValue( pawn, 40f );
            Tick( 15 );
            float partialHealth = Health();
            bool rate = Math.Abs( partialHealth - 46 ) < .05f;
            zone.Enabled = false;
            Tick( 5 );
            bool stopped = Health() == partialHealth;
            zone.Enabled = true;
            hp.SetValue( pawn, 119f );
            Tick( 6 );
            bool capped = Health() == 120;
            hp.SetValue( pawn, 0f );
            Tick( 4 );
            bool dead = Health() == 0;
            player.WorldPosition = feet + Vector3.Forward * 6000;
            player.Transform.ClearInterpolation();
            Tick( 4 );
            hp.SetValue( pawn, 40f );
            Tick( 6 );
            bool left = Health() == 40;
            passed &= rate && stopped && capped && dead && left;
            player.DestroyImmediate();
            var actor = new GameObject( false, "Mounted patient" );
            actor.WorldPosition = feet + Vector3.Up;
            var hero = actor.Components.Create<Deadlock.DeadlockHero>();
            hero.StartAtSpawnPoint = false;
            actor.Enabled = true;
            Tick( 6 );
            void Damage( float value ) => ((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = value, Attacker = ground } );
            Damage( hero.MaxHealth / 2 );
            float Gain()
            {
                var before = hero.Health;
                Tick( 15 );
                return hero.Health - before;
            }
            float inside = Gain();
            zone.Enabled = false;
            float passive = Gain();
            zone.Enabled = true;
            actor.WorldPosition = feet + Vector3.Forward * 6000;
            actor.Transform.ClearInterpolation();
            float outside = Gain();
            bool mountedRate = Math.Abs( inside - passive - hero.MaxHealth * .05f ) < .05f &&
                Math.Abs( passive - outside ) < .05f;
            actor.WorldPosition = feet + Vector3.Up;
            Damage( hero.MaxHealth );
            Tick( 8 );
            bool mountedDead = hero.KnockedOut && hero.Health == 0;
            passed &= mountedRate && mountedDead;
            rows.Add( new { name, partialHealth, rate, stopped, capped, dead, left, mountedRate, mountedDead,
                inside, passive, outside, hero.MaxHealth, bounds = zone.Volume.LocalBounds.ToString() } );
            actor.DestroyImmediate();
            ground.DestroyImmediate();
            brush.DestroyImmediate();
        }
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

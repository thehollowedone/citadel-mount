var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    void Tick( int frames ) { for ( int i = 0; i < frames; i++ ) scene.GameTick( 1f / 30 ); }
    var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 4096, 4096, 32 );
    floor.Center = Vector3.Down * 16;
    var attacker = new GameObject( true, "Attacker" ) { WorldPosition = new Vector3( 96, 0, 2 ) };

    // A layer another addon owns stops drawing and nothing else moves: the gate is per layer, and a component that
    // is disabled hands its layers back.
    bool open = Deadlock.DeadlockPresentation.AllowsBlood( scene ) && Deadlock.DeadlockPresentation.AllowsHitEffects( scene ) &&
        Deadlock.DeadlockPresentation.AllowsRemains( scene ) && Deadlock.DeadlockPresentation.AllowsHud( scene );
    var other = new GameObject( true, "Another addon" ).Components.Create<Deadlock.DeadlockPresentation>();
    other.Blood = false;
    other.Remains = false;
    other.Hud = false;
    bool closed = !Deadlock.DeadlockPresentation.AllowsBlood( scene ) && Deadlock.DeadlockPresentation.AllowsHitEffects( scene ) &&
        !Deadlock.DeadlockPresentation.AllowsRemains( scene ) && !Deadlock.DeadlockPresentation.AllowsHud( scene );
    other.Enabled = false;
    bool handedBack = Deadlock.DeadlockPresentation.AllowsBlood( scene ) && Deadlock.DeadlockPresentation.AllowsHud( scene );

    // The blood the game's flesh surfaces name is the Blood decal group: cleared, a stamp of it leaves nothing, and
    // with the layer back the same stamp marks the floor.
    var catalog = Deadlock.DeadlockDecalCatalog.Load();
    bool shipsBlood = catalog?.Get( Deadlock.DeadlockDecals.BloodGroup ) != null;
    int Marks() => scene.GetAllComponents<Decal>().Count();
    other.Enabled = true;
    Deadlock.DeadlockDecals.Stamp( Deadlock.DeadlockDecals.BloodGroup, new Vector3( 0, 0, 2 ), Vector3.Up );
    int suppressed = Marks();
    other.Blood = true;
    Deadlock.DeadlockDecals.Stamp( Deadlock.DeadlockDecals.BloodGroup, new Vector3( 0, 0, 2 ), Vector3.Up );
    int allowedMarks = Marks();
    bool bloodGate = !shipsBlood || (suppressed == 0 && allowedMarks == 1);

    // A hero takes a hit through the engine's own road, and its death leaves the body where it stood.
    var heroGo = new GameObject( false, "Hero" ) { WorldPosition = new Vector3( 0, 0, 40 ) };
    var hero = heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    heroGo.Enabled = true;
    Tick( 4 );
    float before = hero.Health;
    ((Component.IDamageable)hero).OnDamage( new DamageInfo { Attacker = attacker, Damage = 10 } );
    Tick( 2 );
    bool hurt = hero.Health < before;
    ((Component.IDamageable)hero).OnDamage( new DamageInfo { Attacker = attacker, Damage = 100000 } );
    Tick( 4 );
    bool knocked = hero.KnockedOut;
    var corpse = scene.GetAllComponents<ModelPhysics>().FirstOrDefault( x => x.GameObject.Name == "Corpse" );
    bool corpseKept = corpse.IsValid() && corpse.GameObject.Tags.Has( "ragdoll" );
    bool bodyHidden = hero.Body.IsValid() && !hero.Body.GameObject.Enabled;
    int ragdollParts = hero.Body.IsValid() && hero.Body.Model is { } heroModel ? (heroModel.Physics?.Parts?.Count ?? 0) : 0;

    // A structure takes the same road: its pool moves, and the last hit takes it down.
    var targetGo = new GameObject( false, "Structure" );
    var target = targetGo.Components.Create<Deadlock.DeadlockPracticeTarget>();
    target.Body = targetGo.Components.Create<ModelRenderer>();
    target.Body.Model = Model.Cube;
    target.Hull = targetGo.Components.Create<BoxCollider>();
    target.Capacity = 40;
    targetGo.Enabled = true;
    Tick( 2 );
    ((Component.IDamageable)target).OnDamage( new DamageInfo { Attacker = attacker, Damage = 10 } );
    bool structureHurt = target.DamageTaken > 0;
    ((Component.IDamageable)target).OnDamage( new DamageInfo { Attacker = attacker, Damage = 1000 } );
    bool structureDown = target.DamageTaken >= target.TotalHealth;

    // A camp critter carries the pool its entry gives it, which is what a listener sizes the body by.
    var critterGo = new GameObject( false, "Critter" ) { WorldPosition = new Vector3( 0, 96, 2 ) };
    var critter = critterGo.Components.Create<Deadlock.DeadlockCritter>();
    critter.Data = new Deadlock.DeadlockCritter.Settings { Model = Model.Cube, Health = 20, Respawn = 60 };
    critterGo.Enabled = true;
    Tick( 3 );
    bool critterSized = critter.MaxHealth == 20 && critter.Health > 0;
    ((Component.IDamageable)critter).OnDamage( new DamageInfo { Attacker = attacker, Damage = 5 } );
    bool critterHurt = critter.Health < critter.MaxHealth;
    ((Component.IDamageable)critter).OnDamage( new DamageInfo { Attacker = attacker, Damage = 100 } );
    bool critterDown = critter.Health <= 0;

    bool passed = open && closed && handedBack && bloodGate && hurt && knocked && corpseKept && bodyHidden &&
        structureHurt && structureDown && critterSized && critterHurt && critterDown;
    return new { Ready = true, Passed = passed, open, closed, handedBack, shipsBlood, suppressed, allowedMarks, bloodGate,
        hurt, knocked, corpseKept, bodyHidden, ragdollParts, structureHurt, structureDown, critterSized, critterHurt, critterDown };
}
finally { scene.Destroy(); }

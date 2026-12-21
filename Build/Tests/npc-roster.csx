var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var units = Deadlock.DeadlockVData.Find( "scripts/npc_units.vdata" );
var abilities = Deadlock.DeadlockVData.Find( "scripts/abilities.vdata" );
if ( units == null ) return new { Ready = false, error = "no scripts/npc_units.vdata" };
var rows = new List<object>();
var errors = new List<string>();
// The KV getters are the mount's own extensions, which a script can't import: called as statics, with the null
// nodes they return on a miss handled here.
float Field( Deadlock.KVObject node, string field, float fallback = 0f ) =>
    node is null ? fallback : Deadlock.KVObjectExtensions.GetFloatProperty( node, field, fallback );
Deadlock.KVObject Table( Deadlock.KVObject node, string name ) =>
    node is null ? null : Deadlock.KVObjectExtensions.GetSubCollection( node, name );
string Text( Deadlock.KVObject node, string field ) =>
    node is null ? null : Deadlock.KVObjectExtensions.GetStringProperty( node, field );
float Data( string entry, string field, float fallback = 0f ) => Field( units.Get( entry ), field, fallback );
// Scaled the way the mount's own reader scales it: a length the game writes in metres ("30.5m") is that many
// metres of game units, and a plain parse of it reads zero, which would leave the structure with no reach at all.
float AbilityProperty( string entry, string property )
{
    var raw = Text( Table( Table( abilities?.Get( entry ), "m_mapAbilityProperties" ), property ), "m_strValue" )?.Trim();
    if ( raw is null ) return 0f;
    bool meters = raw.EndsWith( 'm' );
    if ( meters ) raw = raw[..^1];
    return float.TryParse( raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value )
        ? value * (meters ? Deadlock.DeadlockHeroData.UnitsPerMeter : 1f) : 0f;
}
GameObject Prefab( string slug, Transform at )
{
    var path = "mount://citadel/entities/npcs/" + slug + ".prefab";
    if ( PrefabFile.Load( path ) is not { } prefab ) return null;
    return GameObject.Clone( prefab, new CloneConfig { Transform = at, StartEnabled = false } );
}

// A lane trooper and a medic swing at a hero standing in their close range; the camp's own data routes either a
// swipe or a shot at the body it is told to fight.
foreach ( var (unit, slug, entry) in new[]
{
    ("trooper", "trooper", "trooper_normal"),
    ("medic", "medic_trooper", "trooper_medic"),
    ("camp", "neutral_library_weak", null),
} )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
        floor.Static = true;
        floor.Center = Vector3.Down * 16;
        floor.Scale = new Vector3( 3000, 3000, 32 );
        var at = new Vector3( 0, 0, 2 );
        var pawn = new GameObject( false, unit + " dummy" ) { WorldPosition = at };
        var hero = pawn.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint = false;
        hero.Hero = "hero_atlas";
        pawn.Enabled = true;
        scene.GameTick( 1f / 60 );
        scene.GameTick( 1f / 60 );
        if ( hero.Data == null ) { errors.Add( $"{unit}: the dummy hero has no data" ); continue; }

        float expected;
        float before;
        System.Func<float> health;
        if ( unit == "camp" )
        {
            var foe = Prefab( "trooper", new Transform( new Vector3( 150, 0, 2 ), Rotation.FromYaw( 180 ) ) );
            var body = foe?.GetComponent<Sandbox.Npcs.BaseCombatNpc>( true );
            if ( !body.IsValid() ) { errors.Add( "camp: no trooper to fight" ); continue; }
            body.WeaponChoices = [];
            foe?.NetworkSpawn( true, null );
            var campGo = Prefab( slug, new Transform( new Vector3( 76, 0, 2 ), Rotation.FromYaw( 180 ) ) );
            var camp = campGo?.GetComponent<Deadlock.MountedPlantNpc>( true );
            if ( !camp.IsValid() ) { errors.Add( "camp: no MountedPlantNpc in " + slug ); continue; }
            // Specials have their own coverage; this measures the basic attack's data damage.
            camp.Profile.Chance = 0;
            if ( !Game.IsPlaying && camp.Animator.IsValid() ) camp.Animator.PlayInEditor = true;
            campGo.NetworkSpawn( true, null );
            camp.SetRelationship( foe, Sandbox.Npcs.Disposition.Hostile, 10 );
            var profile = camp.Profile;
            float reach = camp.WorldPosition.Distance( body.WorldPosition );
            expected = profile.NoMelee || reach > profile.Reach ? profile.Damage : profile.MeleeDamage;
            health = () => body.Health;
            before = body.Health;
            rows.Add( new { unit, slug, melee = !profile.NoMelee && reach <= profile.Reach, profile.Reach, expected } );
        }
        else
        {
            var npcGo = Prefab( slug, new Transform( new Vector3( 92, 0, 2 ), Rotation.FromYaw( 180 ) ) );
            var npc = npcGo?.GetComponent<Deadlock.MountedLaneTrooper>( true );
            if ( !npc.IsValid() ) { errors.Add( $"{unit}: no MountedLaneTrooper in {slug}" ); continue; }
            // The rifle is the fight at range; the swing is this check's subject. A lane trooper's stances come
            // from the round it is deployed into, so a standalone one is told which side the dummy stands on.
            npc.WeaponChoices = [];
            npcGo.NetworkSpawn( true, null );
            npc.SetRelationship( pawn, Sandbox.Npcs.Disposition.Hostile, 10 );
            expected = Data( entry, "m_flMeleeDamage", npc.ContactDamage );
            if ( Math.Abs( npc.ContactDamage - expected ) > .01f )
                errors.Add( $"{unit}: prefab swing {npc.ContactDamage} is not the data's {expected}" );
            health = () => hero.Health;
            before = hero.Health;
            rows.Add( new { unit, slug, melee = true, reach = npc.CloseDistance, expected } );
        }

        float damage = 0;
        int frames = 0;
        for ( ; frames < 600 && damage <= 0; ++frames )
        {
            scene.GameTick( 1f / 60 );
            float now = health();
            if ( now < before - .01f ) damage = before - now;
            before = now;
        }
        bool hit = damage > 0 && Math.Abs( damage - expected ) <= Math.Max( .05f, Math.Abs( expected ) * .01f );
        if ( !hit ) errors.Add( $"{unit} ({slug}): first attack was {damage} after {frames} frames, not the data's {expected}" );
        rows.Add( new { unit, slug, expected, damage, frames, Passed = hit } );
    }
    catch ( Exception ex ) { errors.Add( $"{unit} ({slug}): {ex.GetType().Name}: {ex.Message}" ); }
    finally { scene.Destroy(); }
}

// The map's own structures answer heroes on their own scan, straight from their unit entries, and the pit boss
// fires its rifle shot once a round has woken it.
var mapScene = new Scene();
try
{
    using var scope = mapScene.Push();
    var map = new GameObject( true, "Objective roster" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    void Tick( int n ) { for ( int i = 0; i < n; ++i ) mapScene.GameTick( 1f / 30 ); }
    Tick( 3 );
    string Class( Deadlock.DeadlockPracticeTarget target ) =>
        target.GetComponent<Deadlock.DeadlockEntity>() is { } entity ? entity.Classname : null;
    string Team( Deadlock.DeadlockPracticeTarget target ) =>
        target.GetComponent<Deadlock.DeadlockEntity>() is { } entity ? entity.Get( "teamnumber" ) : null;
    var targets = mapScene.GetAllComponents<Deadlock.DeadlockPracticeTarget>()
        .Where( t => Team( t ) == "3" && t.DefendsArea ).ToArray();
    var pawn = new GameObject( false, "Objective dummy" );
    var hero = pawn.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    hero.Hero = "hero_atlas";
    pawn.Enabled = true;
    Tick( 3 );
    if ( hero.Data == null ) return new { Ready = false, error = "objective dummy has no data" };
    // The patron's beam is worth a hero's whole health bar; each unit's check starts from a whole one.
    var health = hero.GetType().GetProperty( "Health",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic );
    void Restore() { if ( hero.KnockedOut ) health?.SetValue( hero, hero.MaxHealth ); }
    float BeamValue( string entry, string field ) => Field( Table( abilities?.Get( entry ), "m_BeamModifier" ), field );
    // Who the dummy's last hit came from, what the structure's own attack was built with, and what it can pick.
    var lastAttackerField = typeof( Deadlock.DeadlockHero ).GetField( "lastAttacker",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic );
    var specField = typeof( Deadlock.DeadlockPracticeTarget ).GetField( "attackSpec",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic );
    var nearestMethod = typeof( Deadlock.DeadlockPracticeTarget ).GetMethod( "NearestPawn",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [typeof( float )], null );
    // A row that lands the wrong number is either the unit's attack or the staging holding it: the phase it sat in,
    // whether it held a target, and whether the dummy was standing decide which.
    var phaseField = typeof( Deadlock.DeadlockPracticeTarget ).GetField( "pawnPhase",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic );
    var focusField = typeof( Deadlock.DeadlockPracticeTarget ).GetField( "pawnFocus",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic );
    var specDpsField = typeof( Deadlock.DeadlockPracticeTarget ).GetNestedType( "ObjectiveSpec",
        System.Reflection.BindingFlags.NonPublic )?.GetField( "Dps" );

    // The reach the structure's own spec fires over: its auto-attack range, else the weapon's, else the
    // ability's cast range. A spot is only worth staging if the structure can reach it.
    float Reach( string entry, string ability )
    {
        float range = Data( entry, "m_flPlayerAutoAttackRange" );
        if ( range is not (> 0 and <= 5000) )
            range = Field( Table( Table( units.Get( entry ), "m_mapWeaponInfos" ), "primary" ), "m_flRange" );
        if ( range is not (> 0 and <= 5000) && ability != null ) range = AbilityProperty( ability, "AbilityCastRange" );
        return range is > 0 and <= 5000 ? range : 0;
    }

    // A spot in the structure's own reach with a clear line to it, so the attack's line of sight is the structure's
    // and not the map's, standing on the floor under the spot rather than at the structure's own height. The traces
    // ignore the structure's body, which is what its own line-of-sight test does, so a spot inside that body reads
    // as clear here and the body ejects whatever stands there: the caller settles the pawn on the spot to tell.
    Vector3? Spot( Deadlock.DeadlockPracticeTarget target, float range )
    {
        var origin = target.WorldPosition + Vector3.Up * 96;
        foreach ( var radius in new[] { range, range * .6f, range * .35f } )
            for ( int i = 0; i < 16; ++i )
            {
                var at = target.WorldPosition + Rotation.FromYaw( i * 22.5f ).Forward * radius;
                // The tags and bodies the structure's own line-of-sight test ignores, its gate brush included,
                // so a spot chosen here is one it sees.
                var ray = mapScene.Trace.Ray( origin, at + Vector3.Up * hero.CameraHeight )
                    .IgnoreGameObjectHierarchy( target.GameObject );
                if ( target.BlockingBrush.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( target.BlockingBrush );
                if ( ray.WithoutTags( "trigger", "npcclip", "playerclip" ).Run().Hit ) continue;
                var ground = mapScene.Trace.Ray( at + Vector3.Up * 64, at - Vector3.Up * 4000 )
                    .IgnoreGameObjectHierarchy( target.GameObject ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
                if ( !ground.Hit ) continue;
                var stand = ground.HitPosition + Vector3.Up * 4;
                if ( target.WorldPosition.Distance( stand ) <= range ) return stand;
            }
        return null;
    }

    foreach ( var (unit, classname, entry, ability) in new[]
    {
        ("guardian", "info_super_trooper_spawn", "npc_boss_tier1", null),
        ("walker", "npc_boss_tier2", "npc_boss_tier2", "citadel_ability_tier2boss_laser_beam"),
        ("watcher", "npc_barrack_boss", "npc_barrack_boss", null),
        ("patron", "npc_boss_tier3", "npc_boss_tier3", "citadel_ability_tier3boss_laser_beam"),
    } )
    {
        var target = targets.FirstOrDefault( t => Class( t ) == classname );
        if ( target == null ) { errors.Add( $"{unit}: no {classname} on the map" ); continue; }
        Restore();
        float dps = Data( entry, "m_flPlayerDPS" );
        float maxHpDps = 0;
        if ( ability != null )
        {
            if ( dps <= 0 ) dps = AbilityProperty( ability, "DPS" );
            // A tier-three patron's damage lives on its laser, not on the unit entry.
            if ( dps <= 0 ) dps = BeamValue( ability, "m_flLaserDPSToPlayers" );
            maxHpDps = ability == "citadel_ability_tier3boss_laser_beam"
                ? BeamValue( ability, "m_flLaserDPSMaxHealth" ) : AbilityProperty( ability, "MaxHPDPS" );
        }
        float resist = Data( entry, "m_flPlayerDamageResistPct" );
        float stomp = Data( entry, "m_flStompDamage" ) + hero.MaxHealth * Data( entry, "m_flStompDamageMaxHealthPercent" ) * .01f;
        if ( dps <= 0 && stomp <= 0 ) { errors.Add( $"{unit}: no attack numbers in {entry}" ); continue; }
        const float dt = 1f / 30;
        // The beam's damage per tick: its dps, the share of the victim's health it adds, and the unit's own
        // player resist (negative amplifies), exactly as the structure reads them.
        float rate = dps + (hero.MaxHealth > 0 ? Math.Max( 0, maxHpDps ) * .01f * hero.MaxHealth : 0);
        var candidates = new List<(string Name, float Value)>();
        if ( dps > 0 ) candidates.Add( ("dps", rate * dt ) );
        if ( dps > 0 && resist != 0 ) candidates.Add( ("dps after resist", rate * dt * (1 - Math.Clamp( resist, -100, 100 ) * .01f) ) );
        if ( stomp > 0 ) candidates.Add( ("stomp", stomp ) );
        // The walker also answers with its rocket barrage (200 a grenade) and, under 25% health, its shockwave.
        if ( unit == "walker" )
        {
            candidates.Add( ("barrage", 200f ) );
            candidates.Add( ("barrage after resist", 200f * (1 - Math.Clamp( resist, -100, 100 ) * .01f) ) );
            candidates.Add( ("wave", 300f + hero.MaxHealth * .2f ) );
        }

        float reach = Reach( entry, ability );
        // A spot is staging only if it holds the pawn: the structure's own traces call a spot inside its body clear,
        // and the barrack boss and the patron have no traced spot at all, so each candidate is held for three frames
        // and the first that stays put is the one measured from. Where none stays put the least-moved one is used
        // anyway, so the row reports what the attack did instead of blaming the staging for it.
        Vector3? staged = null, closest = null;
        float drifted = float.MaxValue;
        void Hold( Vector3 spot )
        {
            pawn.WorldPosition = spot;
            Tick( 3 );
            float moved = pawn.WorldPosition.Distance( spot );
            if ( moved >= drifted ) return;
            drifted = moved;
            closest = spot;
            if ( moved < 12f ) staged = spot;
        }
        foreach ( var radius in new[] { 700f, 450f, 320f, 200f } )
        {
            if ( staged is not null ) break;
            float r = reach > 0 ? MathF.Min( radius, reach * .8f ) : radius;
            if ( Spot( target, r ) is { } candidate ) Hold( candidate );
        }
        for ( int i = 0; staged is null && i < 12; ++i )
            foreach ( var radius in new[] { .45f, .7f } )
            {
                var flat = target.WorldPosition + Rotation.FromYaw( i * 30f ).Forward * (reach * radius);
                var down = mapScene.Trace.Ray( flat + Vector3.Up * 96, flat - Vector3.Up * 3000 )
                    .IgnoreGameObjectHierarchy( target.GameObject ).WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
                Hold( down.Hit ? down.HitPosition + Vector3.Up * 4 : flat );
                if ( staged is not null ) break;
            }
        if ( (staged ?? closest) is not { } stage )
        {
            errors.Add( $"{unit}: nothing within its {reach:0}-unit reach took the pawn" );
            rows.Add( new { unit, slug = classname, reach, staging = false } );
            continue;
        }
        pawn.WorldPosition = stage;
        var facing = target.WorldPosition - stage;
        hero.EyeAngles = new Angles( 0, MathF.Atan2( facing.y, facing.x ) * (180f / MathF.PI), 0 );
        Tick( 2 );
        // Where the pawn settled is the harness's to prove: a body outside the structure's reach measures
        // nothing, and naming that beats reporting a zero-hit attack as a dps failure.
        float settled = pawn.WorldPosition.Distance( target.WorldPosition );
        if ( reach > 0 && settled > reach )
        {
            errors.Add( $"{unit}: the pawn settled {settled:0} units from it, past its {reach:0}-unit reach" );
            rows.Add( new { unit, slug = classname, reach, settled, staging = false } );
            continue;
        }
        // Time.Now reads zero between ticks: the scene sets it from the host inside one, so a rate read out here
        // divides by a span that never moves. Sample it inside the tick, which is the clock the unit attacks on.
        float clock = 0;
        using var sample = mapScene.AddHook( GameObjectSystem.Stage.StartUpdate, -100, () => clock = Time.Now, "npc roster", "Scene clock" );
        float before = hero.Health;
        float damage = 0, pushed = 0;
        int beamed = 0, held = 0, knocked = 0;
        string alike = null;
        var ownChunks = new List<float>();
        // What the structure's own attack had to work with, for a row where nothing of its own lands.
        string Why( float range )
        {
            if ( specField?.GetValue( target ) is null ) return "it built no attack spec";
            if ( nearestMethod?.Invoke( target, [range] ) is not Component near || !near.IsValid() )
                return $"nothing of its own to pick within {range:0}";
            var aim = near.GameObject.GetComponent<PlayerController>() is { } pc ? pc.EyePosition
                : near.GameObject.WorldPosition + Vector3.Up * (near.GameObject.GetComponent<Deadlock.DeadlockHero>()?.CameraHeight ?? 60);
            var ray = mapScene.Trace.Ray( target.WorldPosition + Vector3.Up * 96, aim )
                .IgnoreGameObjectHierarchy( target.GameObject ).IgnoreGameObjectHierarchy( near.GameObject );
            if ( target.BlockingBrush.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( target.BlockingBrush );
            var sight = ray.WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
            return sight.Hit ? $"picks {near.GameObject.Name} and cannot see it, {sight.GameObject?.Name ?? "?"} in the way"
                    + (ReferenceEquals( sight.GameObject, target.GameObject.Root ) ? ", which is its own body" : "")
                : sight.StartedSolid ? $"picks {near.GameObject.Name} and its sight starts inside geometry"
                : $"picks {near.GameObject.Name} and sees it";
        }
        // A structure's beam breaks and re-acquires on the frame its target leaves its line, and every re-acquire
        // restarts the channel clock, so its chunks only sum to dps x span inside one unbroken run of attacking
        // frames. A run is read from its second chunk to its last, the first paying for the frames before it, and
        // the longest run is the one with the most of the rate in it.
        float measured = 0, rateSpan = 0, runStart = 0, runEnd = 0, runTotal = 0;
        // Two structures on this map can carry one name, and the other one's beam lands on the same dummy in the same
        // frame: the dummy's last attacker is then never the unit under test, and the row measures the neighbour. Only
        // this unit's own attack is the subject, so the rest of the map's structures stand down for the row.
        var bystanders = mapScene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().Where( t => t != target && t.Active ).ToArray();
        foreach ( var t in bystanders ) t.Enabled = false;
        int hits = 0, matched = 0, runHits = 0;
        var shapes = new HashSet<string>();
        var foreign = new Dictionary<string, int>();
        var why = new List<string>();
        for ( int frame = 0; frame < 600 && rateSpan < .5f; ++frame )
        {
            if ( frame is 30 or 120 ) why.Add( Why( reach > 0 ? reach : 2000f ) );
            pawn.WorldPosition = stage;
            Tick( 1 );
            pushed = MathF.Max( pushed, pawn.WorldPosition.Distance( stage ) );
            if ( phaseField?.GetValue( target ) is int phase && phase == 2 ) beamed++;
            if ( focusField?.GetValue( target ) is Component ) held++;
            if ( hero.KnockedOut ) knocked++;
            float now = hero.Health;
            float at = clock;
            if ( now < before - .01f )
            {
                // Only this structure's own damage is its rate: the patron beside it shoots the same dummy, and a
                // row that meets its figure on another unit's bullets is not measuring the unit.
                var attacker = lastAttackerField?.GetValue( hero ) as GameObject;
                if ( !ReferenceEquals( attacker, target.GameObject ) )
                {
                    var who = attacker.IsValid() ? attacker.Name : "world";
                    foreign[who] = (foreign.TryGetValue( who, out var n ) ? n : 0) + 1;
                    if ( attacker.IsValid() && attacker.Id == target.GameObject.Id ) alike = "same id, other handle";
                }
                else
                {
                    damage = before - now;
                    hits++;
                    if ( ownChunks.Count < 5 ) ownChunks.Add( damage );
                    // Every hit is one of the unit's own attacks: its beam's tick, or the walker's stomp. A beam
                    // ticks on the frame clock, so its chunk is dps x the engine's own delta: the guardian measures
                    // 3.78 a frame against 116/30 = 3.87, about 2.4% apart.
                    var name = candidates
                        .Where( c => Math.Abs( c.Value - damage ) <= Math.Max( .05f, Math.Abs( c.Value ) * .06f ) )
                        .Select( c => c.Name ).FirstOrDefault();
                    if ( name != null ) { shapes.Add( name ); matched++; }
                    if ( runHits++ == 0 ) { runStart = at; runTotal = 0; }
                    else runTotal += damage;
                    runEnd = at;
                    if ( runHits > 1 && runEnd - runStart > rateSpan )
                    {
                        rateSpan = runEnd - runStart;
                        measured = runTotal / rateSpan;
                    }
                }
            }
            else { runHits = 0; runTotal = 0; }
            before = now;
        }
        foreach ( var t in bystanders ) t.Enabled = true;
        float ended = pawn.WorldPosition.Distance( target.WorldPosition );
        var others = string.Join( ", ", foreign.Select( f => $"{f.Value} from {f.Key}" ) );
        if ( hits == 0 )
        {
            // Nothing of the unit's own landed, so there is no rate to hold against the data: name what it was
            // doing instead, which is a unit answer or a staging one and never a dps figure.
            errors.Add( $"{unit}: never attacked the pawn {settled:0} units out in a {reach:0}-unit reach" +
                $"{(pushed > 1 ? $", pushed {pushed:0} units a frame" : "")}{(target.Transforming ? ", while it reformed" : "")}: " +
                $"{string.Join( "; ", why )}{(others.Length > 0 ? $" (only {others})" : "")}" );
            rows.Add( new { unit, slug = classname, reach, settled, ended, pushed, transforming = target.Transforming, why, foreign, staging = false } );
            continue;
        }
        bool slices = matched >= Math.Max( 1, hits - 1 );
        bool timed = measured > 0 && candidates.Any( c => Math.Abs( c.Value * 30 - measured ) <= c.Value * 30 * .06f );
        bool ok = slices || timed;
        if ( !ok ) errors.Add( $"{unit}: attacks were {hits} hits of {damage}, {measured:0.#} a second over the longest {rateSpan:0.##}s it held, not the data's {dps} dps{(stomp > 0 ? $" or {stomp:0} stomp" : "")}: {string.Join( "; ", why )}{(others.Length > 0 ? $" (also {others})" : "")}" );
        object built = specField?.GetValue( target );
        object specDps = built is null ? null : specDpsField?.GetValue( built );
        float hp = hero.Health;
        float maxHp = hero.MaxHealth;
        rows.Add( new { unit, slug = classname, reach, expected = dps, resist, stomp, hits, matched, shapes, foreign, damage, rate = measured, span = rateSpan, ended, pushed, why, Passed = ok, specDps, beamed, held, knocked, hp, maxHp, go = target.GameObject.Name, root = target.GameObject.Root.Name, ownChunks, alike,
            twin = mapScene.GetAllComponents<Deadlock.DeadlockPracticeTarget>()
                .Count( t => t != target && t.GameObject.Name == target.GameObject.Name ) } );
    }

    // The pit boss: a live round wakes it, a hit engages it, and its first shot is the unit entry's bullet damage.
    var routes = mapScene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var boss = mapScene.GetAllComponents<Deadlock.DeadlockMidboss>().Single();
    float shot = Field( Table( Table( units.Get( "npc_super_neutral" ), "m_mapWeaponInfos" ), "primary" ), "m_flBulletDamage" );
    if ( Math.Abs( boss.Damage - shot ) > .01f )
        errors.Add( $"midboss: prefab shot {boss.Damage} is not the data's {shot}" );
    // The round's own clock is what spawns it; the test opens the pit at once.
    boss.InitialDelay = 0;
    if ( !routes.StartMatch() ) errors.Add( "midtown did not start its round" );
    else
    {
        Tick( 4 );
        var shield = boss.Target.Shield;
        if ( !shield.IsValid() ) errors.Add( "midboss: no pit shield" );
        else
        {
            Restore();
            pawn.WorldPosition = shield.WorldTransform.PointToWorld( shield.Model.PhysicsBounds.Center ) - Vector3.Up * 30;
            Tick( 2 );
            ((Component.IDamageable)boss.Target).OnDamage( new DamageInfo
                { Attacker = pawn, Position = boss.Target.WorldPosition, Damage = 200 } );
            Tick( 1 );
            bool asleep = boss.Waiting;
            float before = hero.Health;
            float damage = 0;
            int frames = 0;
            for ( ; frames < 240 && damage <= 0; ++frames )
            {
                Tick( 1 );
                if ( hero.Health < before - .01f ) damage = before - hero.Health;
                before = hero.Health;
            }
            bool ok = !asleep && damage > 0 && Math.Abs( damage - shot ) <= Math.Max( .05f, shot * .01f );
            if ( !ok ) errors.Add( $"midboss: shot was {damage} after {frames} frames, not the data's {shot} (asleep={asleep})" );
            rows.Add( new { unit = "midboss", slug = "npc_super_neutral", expected = shot, damage, frames, asleep, Passed = ok } );
        }
    }
    return new { Ready = true, Passed = errors.Count == 0, errors, Rows = rows };
}
finally { mapScene.Destroy(); }

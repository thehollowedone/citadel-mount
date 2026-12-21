// Every live item active and on-hit passive, read from the game's own VData and fired at the class its
// m_nAbilityTargetTypes / m_AbilityBehaviorsBits names, then checked for where the effect actually landed: an ally
// buff on the ally hero and on a friendly pawn, a debuff on an enemy hero and on an enemy pawn, a proc that fires
// once per hit for the damage kind its own trigger names.
var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Item interactions" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    void Tick( int n ) { for ( int i = 0; i < n; ++i ) scene.GameTick( 1f / 30 ); }
    Tick( 3 );
    var store = scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
    var shop = store.Shops.FirstOrDefault( s => s.Active && s.IsShop && s.ShopAudio.IsValid() );
    if ( shop == null ) return new { Ready = true, Passed = false, reason = "no hideout shop" };
    var center = shop.WorldTransform.PointToWorld( shop.Volume.LocalBounds.Center );

    Deadlock.DeadlockHero Spawn( string name, string heroKey, Vector3 at, int team )
    {
        var go = new GameObject( false, name ) { WorldPosition = at };
        var hero = go.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint = false;
        hero.SpawnTeam = team;
        hero.Hero = heroKey;
        go.Enabled = true;
        return hero;
    }

    // The foe comes off the roster rather than a written key: heroes.vdata has no hero_abrams, and naming one
    // that is not there fails the whole case before a single item is read.
    var roster = ( Deadlock.DeadlockHero.AvailableHeroes?.Invoke() ?? [] ).Select( h => h.Name ).ToArray();
    var foeKey = roster.FirstOrDefault( n => n != "hero_atlas" && n != "hero_kelvin" ) ?? "hero_kelvin";
    var holder = Spawn( "Holder", "hero_atlas", center, 2 );
    var ally = Spawn( "Ally", "hero_kelvin", center + Vector3.Right * 600, 2 );
    var foe = Spawn( "Foe", foeKey, center + Vector3.Left * 600, 3 );
    Tick( 30 );
    if ( holder.Data == null || ally.Data == null || foe.Data == null )
        return new { Ready = true, Passed = false, reason = "hero data",
            missing = new[] { holder, ally, foe }.Where( h => h.Data == null ).Select( h => h.Hero ).ToArray(),
            loaded = new[] { holder, ally, foe }.Select( h => h.Data?.Name ).ToArray() };

    // Pawns: a trooper on either side, so a debuff's pawn half and a heal's pawn half have a body to land on. The
    // map reads a pawn's team off MountedLaneTrooper.MapTeam; wildlife carries no team and reads as an enemy of
    // both sides, which would refuse the ally half of every pawn item.
    GameObject Pawn( string name, Vector3 at, int team )
    {
        var go = GameObject.Clone( PrefabFile.Load( "mount://citadel/entities/npcs/trooper.prefab" ),
            new CloneConfig { StartEnabled = false, Transform = new Transform( at ) } );
        var npc = go.GetComponent<Deadlock.MountedLaneTrooper>( true );
        npc.WeaponChoices = [];
        npc.IdleBehaviour = Sandbox.Npcs.BaseCombatNpc.IdleBehaviours.HoldPost;
        typeof( Deadlock.MountedLaneTrooper ).GetProperty( "MapTeam" ).SetValue( npc, team );
        go.Name = name;
        go.NetworkSpawn( true, null );
        return go;
    }
    var foePawn = Pawn( "EnemyPawn", center + Vector3.Forward * 900, 3 );
    var matePawn = Pawn( "AllyPawn", center + Vector3.Backward * 900, 2 );
    Tick( 2 );

    // The ledger hands out souls on these sides, and the enemy tests above read the team each body now carries.
    var ledger = scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    var teams = new Dictionary<GameObject, int>
    {
        [holder.GameObject] = 2, [ally.GameObject] = 2, [matePawn] = 2,
        [foe.GameObject] = 3, [foePawn] = 3,
    };
    if ( ledger != null ) ledger.TeamOf = go => teams.TryGetValue( go, out var team ) ? team : 2;

    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public;
    var activesType = typeof( Deadlock.DeadlockItemActives );
    var targetsOf = activesType.GetMethod( "TargetsOf", flags );
    var vdata = Deadlock.DeadlockVData.Find( "scripts/abilities.vdata" );
    var barrierField = typeof( Deadlock.DeadlockHero ).GetProperty( "Barrier", flags );
    if ( vdata == null || targetsOf == null ) return new { Ready = true, Passed = false, reason = "no item VData" };

    // AbilityProperty is internal to the mount, so the script reaches it the way it reaches TargetsOf.
    var abilityProperty = typeof( Deadlock.DeadlockHeroData ).GetMethod( "AbilityProperty", flags );
    float Prop( object data, string name ) =>
        abilityProperty != null ? Convert.ToSingle( abilityProperty.Invoke( null, [data, name, 0f] ) ) : 0f;

    // The TargetClass bits, as the enum itself declares them.
    var classType = activesType.GetNestedType( "TargetClass", flags );
    int Bit( string name ) => Convert.ToInt32( Enum.Parse( classType, name ) );
    int Self = Bit( "Self" ), AllyHero = Bit( "AllyHero" ), AllyPawn = Bit( "AllyPawn" );
    int EnemyHero = Bit( "EnemyHero" ), EnemyPawn = Bit( "EnemyPawn" );
    int Classes( string key )
    {
        var data = vdata.Get( key );
        return data == null ? 0 : (int)targetsOf.Invoke( null, [data] );
    }
    string Label( int bits ) => string.Join( '+', new[] { (EnemyHero, "enemy-hero"), (EnemyPawn, "enemy-pawn"),
        (AllyHero, "ally-hero"), (AllyPawn, "ally-pawn"), (Self, "self") }.Where( pair => (bits & pair.Item1) != 0 ).Select( pair => pair.Item2 ) );

    var errors = new List<string>();
    var spent = new List<string>();
    var table = new List<object>();
    // The store creates the actives on the first purchase, so the component is looked up at each read rather
    // than captured before the first item: anything bought after this point would leave a null behind.
    Deadlock.DeadlockItemActives Actives() => holder.GameObject.GetComponent<Deadlock.DeadlockItemActives>();
    bool Buy( string key ) => store.TryBuy( shop, holder.GameObject, key );
    bool Sell( string key ) => store.TrySell( shop, holder.GameObject, key );
    int Index( string key )
    {
        var component = Actives();
        if ( component == null ) return -1;
        var order = activesType.GetField( "activeOrder", flags )?.GetValue( component ) as System.Collections.IList;
        for ( int i = 0; i < (order?.Count ?? 0); ++i )
            if ( string.Equals( order[i].GetType().GetField( "Key", flags )?.GetValue( order[i] ) as string, key, StringComparison.OrdinalIgnoreCase ) ) return i;
        return -1;
    }

    // What a body carries: a status under the item's own name (a buff on an ally, a debuff on an enemy).
    bool Carries( GameObject unit, string key )
    {
        if ( !unit.IsValid() ) return false;
        var host = unit.GetComponentInParent<Deadlock.DeadlockStatusHost>();
        return host.IsValid() && host.Snapshot().Any( s =>
            s.Spec.Name is { } name && name.StartsWith( key, StringComparison.OrdinalIgnoreCase ) );
    }
    float Health( GameObject unit ) => unit.GetComponentInParent<Deadlock.DeadlockHero>() is { } hero ? hero.Health
        : unit.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ? npc.Health : -1f;
    var healthField = typeof( Deadlock.DeadlockHero ).GetProperty( "Health", flags );
    float Pool( GameObject unit ) => unit.GetComponentInParent<Deadlock.DeadlockHero>() is { } hero ? hero.MaxHealth
        : unit.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ? npc.MaxHealth : 0f;
    void SetHealth( GameObject unit, float value )
    {
        if ( unit.GetComponentInParent<Deadlock.DeadlockHero>() is { } hero ) healthField?.SetValue( hero, value );
        else if ( unit.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ) npc.Health = value;
    }
    // One item's damage must not decide the next item's reading: a body killed earlier takes no later hit, and a
    // heal on a full bar moves nothing. Every press starts from full bars, with the ally short when the item heals.
    void Reset( bool woundAlly )
    {
        foreach ( var unit in new[] { holder.GameObject, ally.GameObject, foe.GameObject, matePawn, foePawn } )
            SetHealth( unit, Pool( unit ) );
        if ( woundAlly )
            foreach ( var unit in new[] { ally.GameObject, matePawn } )
                SetHealth( unit, Pool( unit ) * .5f );
    }
    // The item's own cooldown is not what the pawn half is checking: the same press is fired twice.
    void Ready( int index )
    {
        var order = activesType.GetField( "activeOrder", flags )?.GetValue( Actives() ) as System.Collections.IList;
        if ( order != null && index >= 0 && index < order.Count )
            order[index].GetType().GetField( "ReadyAt", flags )?.SetValue( order[index], 0f );
    }
    float Barrier( GameObject unit ) => unit.GetComponentInParent<Deadlock.DeadlockHero>() is { } hero && barrierField != null
        ? Convert.ToSingle( barrierField.GetValue( hero ) ) : 0f;
    void Place( GameObject keep, bool intoLine )
    {
        foreach ( var unit in new[] { ally.GameObject, foe.GameObject, matePawn, foePawn } )
            if ( unit != keep ) unit.WorldPosition = center + Vector3.Up * -4000f;
        if ( keep.IsValid() && intoLine ) keep.WorldPosition = center + Vector3.Forward * 120;
        Tick( 2 );
    }
    void Restore()
    {
        ally.GameObject.WorldPosition = center + Vector3.Right * 600;
        foe.GameObject.WorldPosition = center + Vector3.Left * 600;
        matePawn.WorldPosition = center + Vector3.Backward * 900;
        foePawn.WorldPosition = center + Vector3.Forward * 900;
        Tick( 2 );
    }

    // 1. The classification every item's own data states, active and passive alike.
    var live = store.ShopItems.Where( item => !string.IsNullOrEmpty( item.Key ) && item.Price is > 0 and <= 1000000 )
        .GroupBy( item => item.Key ).Select( group => group.First() ).ToList();
    foreach ( var item in live )
    {
        var bits = Classes( item.Key );
        if ( bits == 0 ) continue;
        table.Add( new { item = item.Key, targets = Label( bits ), active = item.Active } );
    }

    // 2. Every active fired at the class it names.
    int fired = 0;
    var silent = new List<string>();
    var selfCarried = new List<string>();
    foreach ( var item in live.Where( i => i.Active ) )
    {
        var key = item.Key;
        var bits = Classes( key );
        if ( !Buy( key ) ) { errors.Add( $"{key}: the shop refused the purchase" ); continue; }
        var index = Index( key );
        if ( index < 0 ) { errors.Add( $"{key}: active never registered" ); Sell( key ); continue; }

        var subject = (bits & EnemyHero) != 0 ? foe.GameObject
            : (bits & EnemyPawn) != 0 ? foePawn
            : (bits & AllyHero) != 0 ? ally.GameObject
            : matePawn;
        var unitCast = (bits & (EnemyHero | EnemyPawn | AllyHero | AllyPawn)) != 0;
        var intoLine = subject != matePawn || (bits & AllyPawn) != 0;
        var friendly = (bits & (AllyHero | AllyPawn)) != 0;
        Reset( friendly );
        Place( unitCast ? subject : holder.GameObject, intoLine );
        holder.EyeAngles = new Angles( 0, 0, 0 );
        float beforeHealth = Health( subject ), beforeBarrier = Barrier( subject );
        float holderHealth = Health( holder.GameObject ), holderBarrier = Barrier( holder.GameObject );
        // A wounded ally regenerates on its own, so a heal has to move more than that drift to count.
        float tol = friendly ? Pool( subject ) * .01f : .001f;
        bool used = Actives()?.Use( index ) == true;
        // Read at three points: a cast delay lands after the first beats, a short buff is gone before the last ones,
        // and a ground patch ticks on its own half-second.
        Tick( 6 );
        bool carried = Carries( subject, key );
        Tick( 6 );
        carried |= Carries( subject, key );
        Tick( 9 );
        carried |= Carries( subject, key );
        bool landed = carried || Math.Abs( Health( subject ) - beforeHealth ) > tol ||
            Barrier( subject ) > beforeBarrier + .001f;
        if ( used ) fired++;
        else if ( unitCast ) errors.Add( $"{key}: names {Label( bits )} but firing it did nothing" );
        else silent.Add( key );
        // A press that leaves the body it named dead - the sacrifice consumes the trooper it names - spends it:
        // the rows after this one get a fresh pawn rather than a corpse.
        bool devoured = used && subject != holder.GameObject && Health( subject ) <= 0f;
        if ( devoured ) spent.Add( key );
        // A class token says who the item is aimed at, not always whose body carries the payload: Rocket Booster
        // names every enemy and puts its barrier on the holder. That reading is only allowed for an item with no
        // radius of its own - one that carries a radius must reach the bodies inside it.
        var carriesData = vdata.Get( key );
        bool radius = carriesData != null && ( Prop( carriesData, "Radius" ) > 0f || Prop( carriesData, "AuraRadius" ) > 0f );
        bool selfPayload = false;
        if ( used && unitCast && !landed )
        {
            bool onHolder = Carries( holder.GameObject, key ) ||
                Math.Abs( Health( holder.GameObject ) - holderHealth ) > .001f ||
                Barrier( holder.GameObject ) > holderBarrier + .001f;
            selfPayload = !radius && onHolder;
            if ( selfPayload ) selfCarried.Add( key );
            else errors.Add( $"{key}: names {Label( bits )} but nothing landed on the {subject.Name}" );
        }

        // The pawn half of the same data: a debuff that names pawns has to reach a pawn, and a heal an ally pawn.
        var pawnHalf = (bits & EnemyHero) != 0 && (bits & EnemyPawn) != 0 ? foePawn
            : (bits & AllyHero) != 0 && (bits & AllyPawn) != 0 ? matePawn : null;
        // The pawn half is the same claim about a pawn body: an item whose payload rode the holder has no pawn
        // half to check.
        if ( used && pawnHalf != null && !selfPayload && !devoured )
        {
            Reset( friendly );
            Place( pawnHalf, true );
            float pawnBefore = Health( pawnHalf );
            holder.EyeAngles = new Angles( 0, 0, 0 );
            Ready( index );
            Actives()?.Use( index );
            Tick( 6 );
            bool pawnCarried = Carries( pawnHalf, key );
            Tick( 6 );
            float pawnTol = friendly ? Pool( pawnHalf ) * .01f : .001f;
            if ( !pawnCarried && !Carries( pawnHalf, key ) &&
                Math.Abs( Health( pawnHalf ) - pawnBefore ) < pawnTol )
                errors.Add( $"{key}: names {Label( bits )} but nothing landed on the {pawnHalf.Name}" );
        }
        Sell( key );
        Restore();
        if ( devoured && ReferenceEquals( subject, foePawn ) )
        {
            foePawn.Destroy();
            foePawn = Pawn( "EnemyPawn", center + Vector3.Forward * 900, 3 );
            teams[foePawn] = 3;
            Tick( 2 );
        }
    }

    // 3. Procs: the trigger kind the item's own data names, once per hit, on the classes it names.
    bool Procs( string key ) => (activesType.GetField( "procs", flags )?.GetValue( Actives() ) as System.Collections.IEnumerable)?
        .Cast<object>().Any( p => string.Equals( p.GetType().GetField( "Key", flags )?.GetValue( p ) as string, key, StringComparison.OrdinalIgnoreCase ) ) == true;
    var procChecks = new List<object>();
    // The actives above have been hitting these bodies for the whole loop: a knocked-out hero answers no hit.
    Reset( false );
    Restore();
    // Slow Bullets names HERO_ENEMY alone: a weapon hit slows a hero and leaves a creep alone.
    if ( Buy( "upgrade_slowing_bullets" ) )
    {
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, false );
        Tick( 1 );
        var onHero = Carries( foe.GameObject, "upgrade_slowing_bullets" );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foePawn, 100f, false );
        Tick( 1 );
        var onCreep = Carries( foePawn, "upgrade_slowing_bullets" );
        procChecks.Add( new { item = "upgrade_slowing_bullets", hero = onHero, creep = onCreep } );
        if ( !onHero ) errors.Add( "upgrade_slowing_bullets: its weapon proc never landed on the enemy hero" );
        if ( onCreep ) errors.Add( "upgrade_slowing_bullets: HERO_ENEMY only, yet its proc landed on a creep" );
        Sell( "upgrade_slowing_bullets" );
    }
    // Toxic Bullets names the creeps too: the same hit has to land on both.
    if ( Buy( "upgrade_toxic_bullets" ) )
    {
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, false );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foePawn, 100f, false );
        Tick( 4 );
        var onHero = Carries( foe.GameObject, "upgrade_toxic_bullets" );
        var onCreep = Carries( foePawn, "upgrade_toxic_bullets" );
        procChecks.Add( new { item = "upgrade_toxic_bullets", hero = onHero, creep = onCreep } );
        if ( !onHero ) errors.Add( "upgrade_toxic_bullets: its bleed never landed on the enemy hero" );
        if ( !onCreep ) errors.Add( "upgrade_toxic_bullets: names CREEP_ENEMY, yet its bleed never landed on the pawn" );
        Sell( "upgrade_toxic_bullets" );
    }
    // The Boxing Glove is a melee item: its slow answers a strike, not a shot.
    if ( Buy( "upgrade_boxing_glove" ) )
    {
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foePawn, 100f, false );
        Tick( 1 );
        var onShot = Carries( foePawn, "upgrade_boxing_glove" );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, true );
        Tick( 1 );
        var onStrike = Carries( foe.GameObject, "upgrade_boxing_glove" );
        procChecks.Add( new { item = "upgrade_boxing_glove", shot = onShot, strike = onStrike } );
        if ( onShot ) errors.Add( "upgrade_boxing_glove: a melee item procced on a bullet" );
        if ( !onStrike ) errors.Add( "upgrade_boxing_glove: its melee proc never landed on the enemy hero" );
        Sell( "upgrade_boxing_glove" );
    }
    // Acolyte's Glove deals its SpiritDamage on the strike: two reports of one hit in one frame leave one hit's worth.
    if ( Buy( "upgrade_acolytes_glove" ) && Procs( "upgrade_acolytes_glove" ) )
    {
        float first = Health( foe.GameObject );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, true );
        Tick( 1 );
        float once = first - Health( foe.GameObject );
        float second = Health( foe.GameObject );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, true );
        Deadlock.DeadlockItemActives.NotifyHit( holder.GameObject, foe.GameObject, 100f, true );
        Tick( 1 );
        float twice = second - Health( foe.GameObject );
        procChecks.Add( new { item = "upgrade_acolytes_glove", once, twice } );
        if ( once <= 0f ) errors.Add( "upgrade_acolytes_glove: its SpiritDamage never landed on a strike" );
        if ( twice > once * 1.5f ) errors.Add( $"upgrade_acolytes_glove: fired twice for one hit ({once} then {twice})" );
        Sell( "upgrade_acolytes_glove" );
    }
    // Spirit Burn answers ability damage, pawns included: its own DamagePctVsNonHeroes says a creep takes half.
    if ( Buy( "upgrade_spirit_burn" ) )
    {
        var receiver = foePawn.GetComponentInParent<Component.IDamageable>();
        if ( receiver != null )
        {
            var hit = new Sandbox.DamageInfo { Attacker = holder.GameObject, Position = foePawn.WorldPosition, Damage = 600f };
            hit.Tags.Add( "ability" );
            receiver.OnDamage( hit );
            Tick( 4 );
            var burned = Carries( foePawn, "upgrade_spirit_burn" );
            procChecks.Add( new { item = "upgrade_spirit_burn", pawn = burned } );
            if ( !burned ) errors.Add( "upgrade_spirit_burn: ability damage on a pawn never armed its burn" );
        }
        else errors.Add( "upgrade_spirit_burn: the pawn is not damageable, so the ability hook could not be checked" );
        Sell( "upgrade_spirit_burn" );
    }

    // 4. An ally buff has to exist where the ally's HUD draws it: on its status host, and in the strip the host
    // publishes to every peer that draws that HUD.
    bool allyBuff = false, published = false;
    if ( Buy( "upgrade_divine_barrier" ) )
    {
        var at = Index( "upgrade_divine_barrier" );
        Place( ally.GameObject, true );
        holder.EyeAngles = new Angles( 0, 0, 0 );
        var used = at >= 0 && Actives()?.Use( at ) == true;
        Tick( 3 );
        var host = ally.GameObject.GetComponentInParent<Deadlock.DeadlockStatusHost>();
        allyBuff = used && Carries( ally.GameObject, "upgrade_divine_barrier" );
        published = allyBuff && host.IsValid() && host.Strip.Count > 0;
        if ( !allyBuff ) errors.Add( "upgrade_divine_barrier: the ally hero carries no buff for the cast" );
        if ( !published ) errors.Add( "upgrade_divine_barrier: the ally's strip published nothing to the peer that draws it" );
        Sell( "upgrade_divine_barrier" );
        Restore();
    }

    return new { Ready = true, Passed = errors.Count == 0 && fired > 0, fired, items = live.Count,
        actives = live.Count( i => i.Active ), errors, silent, selfCarried, procs = procChecks, allyBuff, published,
        spent, Rows = table };
}
finally { scene.Destroy(); }

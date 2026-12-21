var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var errors = new List<string>();
var data = "scripts/npc_units.vdata";
// The KV getters are the mount's own extensions, which a script can't import: called as statics, with the null
// nodes they return on a miss handled here.
float Field( Deadlock.KVObject node, string field, float fallback = 0f ) =>
    node is null ? fallback : Deadlock.KVObjectExtensions.GetFloatProperty( node, field, fallback );
Deadlock.KVObject Table( Deadlock.KVObject node, string name ) =>
    node is null ? null : Deadlock.KVObjectExtensions.GetSubCollection( node, name );
float Stat( string entry, string field )
{
    var units = Deadlock.DeadlockVData.Find( data );
    return Field( units?.Get( entry ), field );
}

// Every playable hero answers all four keys.
var heroes = Deadlock.DeadlockHero.AvailableHeroes?.Invoke() ?? [];
if ( heroes.Length == 0 ) errors.Add( "no playable heroes" );
// The roster's own shape: 167 castable slots and the nine passives the mount implements.
int passives = 0;
foreach ( var option in heroes )
{
    var profile = Deadlock.DeadlockHeroData.Load( option.Name );
    if ( profile?.Signatures is not { Count: 4 } signatures ) { errors.Add( $"{option.Name}: not four signature slots" ); continue; }
    // A passive slot is never cast: the mount runs its nine passives as always-on components instead, so the
    // sweep only names a slot that should cast and has no cast.
    for ( int slot = 0; slot < 4; ++slot )
    {
        if ( signatures[slot] is { IsPassive: true } ) { passives++; continue; }
        if ( !Deadlock.DeadlockAbilities.Implements( signatures[slot] ) )
            errors.Add( $"{option.Name} slot {slot + 1} (key {signatures[slot]?.Key ?? "empty"}, class {signatures[slot]?.Kind ?? "none"}): no cast" );
    }
    if ( profile.Primary is not { Damage: > 0, Capacity: > 1 } ) errors.Add( $"{option.Name}: no firing profile" );
}

if ( passives != 9 ) errors.Add( $"{passives} passive signature slots, not the roster's nine" );

// Every unit the roster spawns ships, and the numbers its attack reads are in the data the mount reads them from.
var prefabs = global::MountedPrefabs.WithTag( "npc", "citadel" ).Select( x => x.Path ).ToHashSet();
foreach ( var slug in new[]
{
    "trooper", "medic_trooper", "neutral_library_weak", "midboss",
    "guardian_sapphire", "walker_sapphire", "base_guardian_sapphire", "patron_sapphire",
} )
{
    // Units live under entities/npcs, the map's objectives under entities/structures; either way one prefab ships.
    if ( !prefabs.Any( path => path.EndsWith( $"/{slug}.prefab", StringComparison.Ordinal ) ) )
        errors.Add( $"{slug}: no prefab among the mount's npc-tagged prefabs" );
}
if ( Stat( "trooper_normal", "m_flMeleeDamage" ) <= 0 ) errors.Add( "trooper_normal: no melee damage" );
if ( Stat( "trooper_medic", "m_flMeleeDamage" ) <= 0 ) errors.Add( "trooper_medic: no melee damage" );
foreach ( var entry in new[] { "npc_boss_tier1", "npc_barrack_boss" } )
    if ( Stat( entry, "m_flPlayerDPS" ) <= 0 ) errors.Add( $"{entry}: no player dps" );
// The walker's laser and the patron's beam keep their dps on the ability, which their unit entries do not repeat,
// so the sweep reads them through the mount's own unit reader and holds that reader to the ability's numbers.
var abilityData = Deadlock.DeadlockVData.Find( "scripts/abilities.vdata" );
float AbilityNumber( string ability, string property )
{
    var raw = Table( Table( abilityData?.Get( ability ), "m_mapAbilityProperties" ), property ) is { } node
        ? Deadlock.KVObjectExtensions.GetStringProperty( node, "m_strValue" ) : null;
    return float.TryParse( raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value )
        ? value : 0f;
}
foreach ( var (entry, ability, dpsProperty, maxHpProperty) in new[]
{
    ("npc_boss_tier2", "citadel_ability_tier2boss_laser_beam", "DPS", "MaxHPDPS"),
    ("npc_boss_tier3", "citadel_ability_tier3boss_laser_beam", null, null),
} )
{
    var (dps, maxHpDps) = Deadlock.DeadlockPracticeTarget.PlayerDps( entry );
    var beam = Table( abilityData?.Get( ability ), "m_BeamModifier" );
    float fires = dpsProperty is null ? Field( beam, "m_flLaserDPSToPlayers" ) : AbilityNumber( ability, dpsProperty );
    float firesMaxHp = dpsProperty is null ? Field( beam, "m_flLaserDPSMaxHealth" ) : AbilityNumber( ability, maxHpProperty );
    if ( dps <= 0 ) errors.Add( $"{entry}: no player dps" );
    else if ( Math.Abs( dps - fires ) > .01f || Math.Abs( maxHpDps - firesMaxHp ) > .01f )
        errors.Add( $"{entry}: the unit reader reads {dps:0.##} + {maxHpDps:0.##}% where {ability} fires {fires:0.##} + {firesMaxHp:0.##}%" );
}
var midboss = Field( Table( Table( Deadlock.DeadlockVData.Find( data )?.Get( "npc_super_neutral" ), "m_mapWeaponInfos" ),
    "primary" ), "m_flBulletDamage" );
if ( midboss <= 0 ) errors.Add( "npc_super_neutral: no shot damage" );

// The HUD's four clusters fit the viewports the mount is played on.
var assembly = typeof( Deadlock.DeadlockHudLayer ).Assembly;
var layout = assembly.GetType( "Deadlock.DeadlockHudLayout" );
var style = assembly.GetType( "Deadlock.DeadlockHudStyle" );
var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
if ( layout == null || style == null ) errors.Add( "missing DeadlockHudLayout/DeadlockHudStyle" );
else
{
    float Constant( string name ) => Convert.ToSingle( style.GetField( name, flags )?.GetValue( null ) ?? 0f );
    object Call( string name, params object[] args ) => layout.GetMethod( name, flags ).Invoke( null, args );
    var hero = Deadlock.DeadlockHeroData.Load( "hero_atlas" );
    foreach ( var viewport in new[] { new Vector2( 1280, 720 ), new Vector2( 1920, 1080 ), new Vector2( 3840, 2160 ) } )
    {
        float scale = Convert.ToSingle( Call( "Scale", viewport ) );
        var cluster = (Rect)Call( "Cluster", viewport, scale );
        var plates = new Rect[4];
        for ( int i = 0; i < 4; ++i ) plates[i] = (Rect)Call( "Plate", viewport, scale, i );
        var glyph = (Rect)Call( "SoulsGlyph", viewport );
        float reach = (Constant( "CrosshairArcGap" ) + (hero?.Primary?.Spread ?? 0f) * Constant( "CrosshairSpreadScale" ) +
            Constant( "CrosshairArcLength" ) + Constant( "CrosshairArcBorder" )) * scale;
        bool inside = cluster.Left >= 0 && cluster.Bottom <= viewport.y && cluster.Right <= viewport.x &&
            plates.All( p => p.Left >= 0 && p.Top >= 0 && p.Right <= viewport.x && p.Bottom <= viewport.y ) &&
            glyph.Left >= 0 && glyph.Bottom <= viewport.y &&
            viewport.x * .5f - reach >= 0 && viewport.y * .5f - reach >= 0;
        if ( !inside ) errors.Add( $"hud at {viewport.x:0}x{viewport.y:0} leaves the viewport" );
    }
}

// Every live listing either writes a stat the gear reads, lands an effect on the hero or the victim, fires, or is
// one of the store's own sold items, and its components are all listings the shop carries.
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Roster sweep" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    scene.GameTick( 1f / 30 );
    scene.GameTick( 1f / 30 );
    var store = scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
    var keys = store.ShopItems.Select( i => i.Key ).ToHashSet();
    int live = 0, active = 0, passive = 0, sold = 0;
    foreach ( var item in store.ShopItems )
    {
        if ( string.IsNullOrEmpty( item.Key ) || item.Price is <= 0 or > 1000000 ) continue;
        live++;
        if ( store.Catalog.Any( c => c.Key == item.Key ) ) sold++;
        else if ( item.Active ) active++;
        // A passive with no stat table still lands somewhere: the listing carries the surfaces the item's own data
        // makes the mount write (a victim's slow, a lent ability field, an echo), read by the same code that
        // registers the effect.
        else if ( item.Bonuses.Count > 0 || item.Effects is { Length: > 0 } ) passive++;
        else errors.Add( $"{item.Key}: neither a stat, an active, nor a sold item" );
        // A passive's spirit lifesteal is its holder's wherever its sections put it; Tech Defense Shredders lists
        // its 10% in the passive section, which a reader that took only the innate one dropped.
        if ( item.Key == "upgrade_tech_defense_shredders" && !(item.Effects ?? []).Contains( "hero.GearTechLifesteal" ) )
            errors.Add( "upgrade_tech_defense_shredders: its spirit lifesteal reaches no surface" );
        foreach ( var part in item.Components.Concat( item.Upgrades ) )
            if ( !keys.Contains( part ) ) errors.Add( $"{item.Key}: names {part}, which the shop does not carry" );
    }
    if ( live == 0 ) errors.Add( "the shop carries nothing" );
    return new { Ready = true, Passed = errors.Count == 0, errors, heroes = heroes.Length, passives, live, active, passive, sold,
        prefabs = prefabs.Count };
}
finally { scene.Destroy(); }

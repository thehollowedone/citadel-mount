var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Item shop" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    void Tick( int n ) { for ( int i = 0; i < n; ++i ) scene.GameTick( 1f / 30 ); }
    Tick( 3 );
    var store = scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
    var shop = store.Shops.FirstOrDefault( s => s.Active && s.IsShop && s.ShopAudio.IsValid() );
    if ( shop == null ) return new { Ready = true, Passed = false, reason = "no hideout shop" };
    var center = shop.WorldTransform.PointToWorld( shop.Volume.LocalBounds.Center );
    var go = new GameObject( false, "Buyer" ) { WorldPosition = center };
    var hero = go.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    hero.Hero = "hero_atlas";
    go.Enabled = true;
    Tick( 30 );
    if ( hero.Data == null ) return new { Ready = true, Passed = false, reason = "hero data" };
    // Something to aim at and someone to support, so every active's shape has a subject.
    var enemy = new GameObject( true, "Target" ) { WorldPosition = center + Vector3.Forward * 150 };
    enemy.Components.Create<BoxCollider>().Scale = new Vector3( 40, 40, 120 );
    var dummy = enemy.Components.Create<Deadlock.DeadlockPracticeTarget>();
    dummy.Capacity = 1000000;
    var mate = new GameObject( false, "Ally" ) { WorldPosition = center + Vector3.Right * 80 };
    var ally = mate.Components.Create<Deadlock.DeadlockHero>();
    ally.StartAtSpawnPoint = false;
    ally.Hero = "hero_kelvin";
    mate.Enabled = true;
    Tick( 3 );

    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var type = hero.GetType();
    // The stat each bonus writes, read back the way the store writes it: a hero gear field, the store's spirit
    // total, or the gear's own regen pair.
    var fields = new Dictionary<string, string>( StringComparer.Ordinal )
    {
        ["BonusHealth"] = "GearHealth", ["BonusSprintSpeed"] = "GearSprint", ["Stamina"] = "GearStamina",
        ["StaminaCooldownReduction"] = "GearRecovery", ["BonusClipSizePercent"] = "GearClipPercent",
        ["BonusClipSize"] = "GearClipBonus", ["BaseAttackDamagePercent"] = "GearDamage",
        ["BonusFireRate"] = "GearFireRate", ["BonusMoveSpeed"] = "GearMoveSpeed", ["BulletResist"] = "GearBulletResist",
        ["TechResist"] = "GearTechResist", ["CooldownReduction"] = "GearCooldownReduction",
        ["BulletLifestealPercent"] = "GearLifesteal", ["ReloadSpeedMultipler"] = "GearReloadSpeed",
        ["HealAmpRegenPercent"] = "GearRegenAmp", ["BonusAttackRangePercent"] = "GearAttackRangePercent",
        ["CloseRangeBonusWeaponPower"] = "GearCloseRange", ["CloseRangeBonusDamageRange"] = "GearCloseRangeDistance",
        ["LongRangeBonusWeaponPower"] = "GearLongRange", ["LongRangeBonusWeaponPowerMinRange"] = "GearLongRangeDistance",
        ["NonPlayerBonusWeaponPower"] = "GearNonPlayerDamage", ["NonPlayerBulletResist"] = "GearNonPlayerResist",
        ["MeleeDamagePercent"] = "GearMeleeDamage", ["MaxHealthLossPercent"] = "GearHealthPercent",
        ["BonusBaseHealth"] = "GearHealthPercent", ["MeleeResistPercent"] = "GearMeleeResist",
        ["StatusResistancePercent"] = "GearStatusResist", ["InnateStatusResistancePercent"] = "GearStatusResist",
        ["FervorStatusResistancePercent"] = "GearStatusResist", ["SlowResistancePercent"] = "GearSlowResist",
        ["BonusBulletSpeedPercent"] = "GearBulletSpeedPercent", ["HealAmpCastPercent"] = "GearHealAmpCast",
        ["UltimateCooldownReduction"] = "GearUltCooldownReduction", ["BonusDamagePercent"] = "GearAllDamagePercent",
        ["GravityScale"] = "GearGravityScale",
        ["MoveWhileShootingSpeedPenaltyReductionPercent"] = "GearMoveShootPenaltyReduction",
    };
    var surface = fields.Values.Distinct().Concat( ["TechPower", "regen", "rest"] ).ToArray();
    object Gear()
    {
        var equipped = store.GetType().GetField( "equipped", flags )?.GetValue( store ) as System.Collections.IDictionary;
        if ( equipped == null ) return null;
        foreach ( System.Collections.DictionaryEntry pair in equipped )
            if ( ReferenceEquals( pair.Key, go ) ) return pair.Value;
        return null;
    }
    float Value( string key )
    {
        if ( key == "TechPower" ) return store.TechPower( go );
        if ( key is "regen" or "rest" )
            return Gear() is { } gear && gear.GetType().GetField( key, flags ) is { } regen
                ? Convert.ToSingle( regen.GetValue( gear ) ) : 0f;
        return Convert.ToSingle( type.GetField( key, flags )?.GetValue( hero ) ?? 0f );
    }
    Dictionary<string, float> Snapshot() => surface.ToDictionary( key => key, Value );
    // The store clamps a few totals as it writes them, so the expected write is the clamped bonus.
    float Written( string key, float delta ) => key switch
    {
        "GearClipBonus" => Math.Max( 0, delta ),
        "GearDamage" => Math.Max( -100, delta ),
        "GearClipPercent" => Math.Max( -99, delta ),
        "GearFireRate" => Math.Max( -99, delta ),
        "GearAllDamagePercent" => Math.Max( -100, delta ),
        "GearHealthPercent" => Math.Clamp( delta, -90, 100 ),
        "GearMoveShootPenaltyReduction" => Math.Clamp( delta, 0, 100 ),
        "GearBulletResist" or "GearTechResist" or "GearCooldownReduction" or "GearMeleeResist"
            or "GearStatusResist" or "GearSlowResist" or "GearUltCooldownReduction" => Math.Clamp( delta, -100, 90 ),
        _ => delta,
    };

    var errors = new List<string>();
    var rows = new List<object>();
    int passives = 0, actives = 0, fired = 0;
    foreach ( var item in store.ShopItems )
    {
        if ( string.IsNullOrEmpty( item.Key ) || item.Price is <= 0 or > 1000000 ) continue;
        var expected = new Dictionary<string, float>();
        var unmapped = new List<string>();
        float spiritPercent = 0f;
        foreach ( var (bonus, value) in item.Bonuses )
        {
            // The store scales the whole spirit total by this, the item's own spirit included.
            if ( bonus is "TechPowerPercent" ) { spiritPercent += value; continue; }
            string target = fields.TryGetValue( bonus, out var field ) ? field :
                bonus is "TechPower" or "SpiritPower" or "SpiritPowerInnate" ? "TechPower" :
                bonus is "BonusHealthRegen" ? "regen" : bonus is "OutOfCombatHealthRegen" ? "rest" : null;
            if ( target == null ) { unmapped.Add( bonus ); continue; }
            expected[target] = expected.GetValueOrDefault( target ) + value;
        }
        if ( expected.TryGetValue( "TechPower", out var tech ) )
            expected["TechPower"] = tech * (1f + Math.Clamp( spiritPercent, -90, 100 ) * .01f);
        // The four items the store sells from its own catalog carry their stat in Primary/Secondary, which is the
        // column the gear recalculation reads for them.
        if ( expected.Count == 0 && store.Catalog.FirstOrDefault( c => c.Key == item.Key ) is { } shelf )
            switch ( item.Key )
            {
                case "upgrade_health": expected["GearHealth"] = shelf.Primary; break;
                case "upgrade_sprint_booster": expected["GearSprint"] = shelf.Primary; expected["rest"] = shelf.Secondary; break;
                case "upgrade_improved_stamina": expected["GearStamina"] = shelf.Primary; expected["GearRecovery"] = shelf.Secondary; break;
                case "upgrade_clip_size": expected["GearClipPercent"] = shelf.Primary; expected["GearDamage"] = shelf.Secondary; break;
            }
        var before = Snapshot();
        if ( !store.TryBuy( shop, go, item.Key ) )
        {
            errors.Add( $"{item.Key}: the shop refused the purchase" );
            rows.Add( new { item = item.Key, stage = "buy" } );
            continue;
        }
        if ( expected.Count > 0 )
        {
            passives++;
            var missed = expected.Where( pair => Math.Abs( Value( pair.Key ) - before[pair.Key] - Written( pair.Key, pair.Value ) ) > .011f ).ToArray();
            if ( missed.Length > 0 )
            {
                var detail = string.Join( ", ", missed.Select( pair => $"{pair.Key} {Value( pair.Key )} not {before[pair.Key]}+{Written( pair.Key, pair.Value )}" ) );
                errors.Add( $"{item.Key}: passive did not reach the hero: {detail}" );
            }
            rows.Add( new { item = item.Key, stage = "passive", stats = expected.Select( pair => $"{pair.Key}={Value( pair.Key )}" ).ToArray(), unmapped } );
        }
        else if ( !item.Active )
        {
            // A passive with no stat on its listing can still be an effect: a hit proc, a threshold, kill stacks or a
            // barrier. Those register on the hero's item component, and owning the effect is what the purchase did.
            var component = go.GetComponent<Deadlock.DeadlockItemActives>();
            bool effect = false;
            if ( component.IsValid() )
            {
                // The component answers for itself, from the item's own VData.
                effect = component.Owns( item.Key );
            }
            if ( !effect )
                errors.Add( $"{item.Key}: carries no stat this mount reads and registers no effect, so the purchase changes nothing ({string.Join( ", ", unmapped )}; {item.Activation})" );
            rows.Add( new { item = item.Key, stage = "passive", unmapped, effect } );
        }
        if ( item.Active )
        {
            actives++;
            var component = go.GetComponent<Deadlock.DeadlockItemActives>();
            var order = component.IsValid() ? component.GetType().GetField( "activeOrder", flags )?.GetValue( component ) as System.Collections.IList : null;
            int index = -1;
            for ( int i = 0; i < (order?.Count ?? 0); ++i )
                if ( string.Equals( order[i].GetType().GetField( "Key", flags )?.GetValue( order[i] ) as string, item.Key, StringComparison.OrdinalIgnoreCase ) ) { index = i; break; }
            if ( index < 0 )
            {
                var registered = Enumerable.Range( 0, order?.Count ?? 0 )
                    .Select( i => order[i].GetType().GetField( "Key", flags )?.GetValue( order[i] ) as string ?? "?" );
                errors.Add( $"{item.Key}: active never registered on the hero ({item.Activation}; registered: {string.Join( ", ", registered )})" );
                rows.Add( new { item = item.Key, stage = "active", blueprint = component.IsValid(), bound = order?.Count ?? 0 } );
            }
            else
            {
                hero.EyeAngles = new Angles( 0, 0, 0 );
                bool used = component.Use( index );
                var entry = order[index];
                float cooldown = Convert.ToSingle( entry.GetType().GetField( "Cooldown", flags )?.GetValue( entry ) ?? 0f );
                float readyAt = Convert.ToSingle( entry.GetType().GetField( "ReadyAt", flags )?.GetValue( entry ) ?? 0f );
                bool cooling = readyAt > Time.Now;
                if ( !used ) errors.Add( $"{item.Key}: firing the active did nothing" );
                else fired++;
                if ( used && cooldown > 0 && !cooling ) errors.Add( $"{item.Key}: the active ran without starting its cooldown" );
                rows.Add( new { item = item.Key, stage = "active", used, cooldown, cooling, toggled = cooldown <= 0 } );
            }
        }
        // The sale and the read-back run with no ticks between them, so a fired active's own timed buff is the
        // only thing that can still be moving the surface.
        bool sold = store.TrySell( shop, go, item.Key );
        var after = Snapshot();
        var left = surface.Where( key => Math.Abs( after[key] - before[key] ) > .011f ).ToArray();
        // Only a passive's totals are read back after the sale; every listing has to leave the inventory empty.
        if ( !sold || store.Items( go ).Length != 0 || (!item.Active && left.Length > 0) )
            errors.Add( $"{item.Key}: did not unwind: sold={sold} slots={store.Items( go ).Length} left={string.Join( ",", left.Select( key => $"{key}={after[key]}" ) )}" );
        Tick( 2 );
    }
    return new { Ready = true, Passed = errors.Count == 0 && passives > 0 && fired == actives, passives, actives, fired,
        listings = store.ShopItems.Count, errors, Rows = rows };
}
finally { scene.Destroy(); }

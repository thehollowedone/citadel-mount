// Upgrade roster: does a bought tier reach the number the ability uses?
//
// For every playable hero and each signature slot, builds the slot's cast (or passive) at rank 1 and rank 4
// and checks the numbers the cast reads against the ability's m_vecAbilityUpgrades. A cast reads through
// DeadlockAbility.Property/Scaled, which unfold the tiers bought up to the rank; the expectation is rebuilt
// from the VData with Slot.Upgraded/UpgradedScale. It also casts every damage ability at both ranks at a
// practice target and compares what landed, and names every ability whose tiers change none of damage,
// cooldown, radius or duration.
var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var list = Deadlock.DeadlockHero.AvailableHeroes?.Invoke();
if ( list is not { Length: > 0 } ) return new { Ready = false, error = "No playable heroes" };

var hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var buried = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;

System.Reflection.MethodInfo Method( Type type, string name, params Type[] args )
{
    var found = type.GetMethod( name, hidden, null, args, null ) ?? type.GetMethod( name, buried, null, args, null );
    if ( found is null ) throw new MissingMethodException( type.Name, name );
    return found;
}

var createCast = Method( typeof( Deadlock.DeadlockAbilities ), "Create", typeof( Deadlock.DeadlockHero ), typeof( Deadlock.DeadlockHeroData.Slot ) );
var createPassive = Method( typeof( Deadlock.DeadlockPassive ), "Create", typeof( Deadlock.DeadlockHero ), typeof( Deadlock.DeadlockHeroData.Slot ) );
var abilityProperty = Method( typeof( Deadlock.DeadlockHeroData ), "AbilityProperty", typeof( Deadlock.KVObject ), typeof( string ), typeof( float ) );
var statScale = Method( typeof( Deadlock.DeadlockHeroData ), "StatScale", typeof( Deadlock.KVObject ), typeof( string ) );
var castProperty = Method( typeof( Deadlock.DeadlockAbility ), "Property", typeof( string ), typeof( float ) );
var castScaled = Method( typeof( Deadlock.DeadlockAbility ), "Scaled", typeof( string ), typeof( float ) );
var passiveProperty = Method( typeof( Deadlock.DeadlockPassive ), "Property", typeof( string ), typeof( float ) );
var passiveScaled = Method( typeof( Deadlock.DeadlockPassive ), "Scaled", typeof( string ), typeof( float ) );
var setRank = Method( typeof( Deadlock.DeadlockHero ), "SetSignatureLevel", typeof( int ), typeof( int ) );
var setLevel = Method( typeof( Deadlock.DeadlockHero ), "SetLevel", typeof( int ) );
var abilitiesField = typeof( Deadlock.DeadlockHero ).GetField( "abilities", hidden );
var timersField = typeof( Deadlock.DeadlockHero ).GetField( "signatureTimers", hidden );
var chargesField = typeof( Deadlock.DeadlockHero ).GetField( "signatureCharges", hidden );
var shardField = typeof( Deadlock.DeadlockHero ).GetField( "signatureRecharges", hidden );
var passivesField = typeof( Deadlock.DeadlockAbilities ).GetField( "passives", hidden );
if ( abilitiesField is null || timersField is null || chargesField is null || shardField is null || passivesField is null )
    return new { Ready = false, missing = "hero ability state" };

float Raw( Deadlock.DeadlockHeroData.Slot slot, string name )
    => (float)abilityProperty.Invoke( null, new object[] { slot.Data, name, 0f } );
float Scale( Deadlock.DeadlockHeroData.Slot slot, string name )
    => (float)statScale.Invoke( null, new object[] { slot.Data, name } );
bool Near( float a, float b ) => MathF.Abs( a - b ) <= MathF.Max( 1e-3f, MathF.Abs( b ) * 1e-4f );
float Prop( object instance, bool passive, string name )
    => (float)(passive ? passiveProperty : castProperty).Invoke( instance, new object[] { name, 0f } );
float ScaledOf( object instance, bool passive, string name )
    => (float)(passive ? passiveScaled : castScaled).Invoke( instance, new object[] { name, 1f } );

var errors = new List<string>();
var unreached = new List<object>();
var inert = new List<object>();
var plain = new List<object>();
var probeSkips = new List<object>();
var chargesStuck = new List<object>();
var rows = new List<object>();
int slotsChecked = 0, tiers = 0, reachedBase = 0, reachedScale = 0, probes = 0, probesDiffer = 0;

foreach ( var option in list )
{
    var data = Deadlock.DeadlockHeroData.Load( option.Name );
    if ( data?.Signatures is not { Count: 4 } ) continue;
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
        floor.Static = true;
        floor.Center = Vector3.Down * 16;
        floor.Scale = new Vector3( 4000, 4000, 32 );
        void Tick( int frames ) { for ( int i = 0; i < frames; ++i ) scene.GameTick( 1f / 60 ); }
        var caster = new GameObject( false, "Caster" ) { WorldPosition = new Vector3( 0, 0, 2 ) };
        var hero = caster.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint = false;
        hero.Hero = option.Name;
        caster.Enabled = true;
        Tick( 3 );
        if ( hero.Data?.Name != option.Name ) { errors.Add( $"{option.Name}: hero did not load" ); continue; }

        // A level with boons on it, so the spirit a scale tier deepens is not zero.
        setLevel.Invoke( hero, new object[] { 30 } );
        Tick( 1 );

        var enemy = new GameObject( true, "Enemy" ) { WorldPosition = new Vector3( 200, 0, 2 ) };
        enemy.Components.Create<BoxCollider>().Scale = new Vector3( 60, 60, 120 );
        var dummy = enemy.Components.Create<Deadlock.DeadlockPracticeTarget>();
        dummy.Capacity = 1000000f;
        dummy.RestRegen = 0f;
        dummy.ProtectedRegen = 0f;
        Tick( 2 );

        var abilities = (Deadlock.DeadlockAbilities)abilitiesField.GetValue( hero );
        var timers = (float[])timersField.GetValue( hero );
        var charges = (int[])chargesField.GetValue( hero );
        var recharges = (float[])shardField.GetValue( hero );

        for ( int index = 0; index < 4; ++index )
        {
            var slot = hero.Data.Signatures[index];
            if ( slot is null ) continue;
            slotsChecked++;
            var kind = slot.Kind ?? slot.Key;
            var passive = slot.IsPassive;
            var names = slot.Upgrades.SelectMany( tier => tier.Upgrades ).Select( u => u.Property ).Distinct().ToArray();
            object Build( int rank )
            {
                setRank.Invoke( hero, new object[] { index, rank } );
                if ( passive )
                {
                    // The hero's own passives retune on the next update; read the one it is running.
                    abilities.Tick( 1f / 60 );
                    foreach ( var live in (System.Collections.IEnumerable)passivesField.GetValue( abilities ) )
                        if ( live is Deadlock.DeadlockPassive p && p.Slot.Key == slot.Key ) return p;
                }
                return passive ? createPassive.Invoke( null, new object[] { hero, slot } ) : createCast.Invoke( null, new object[] { hero, slot } );
            }

            object one, four;
            try
            {
                one = Build( 1 );
                four = Build( 4 );
            }
            catch ( Exception ex )
            {
                errors.Add( $"{option.Name} slot {index + 1} ({kind}) could not build a cast: {ex.GetType().Name}: {ex.Message}" );
                continue;
            }
            if ( one is null || four is null )
            {
                inert.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, kind, passive } );
                setRank.Invoke( hero, new object[] { index, 0 } );
                continue;
            }

            // The spirit the cast snapshotted, for the expected scale value.
            var spirit = hero.TechPower;
            int changed = 0;
            var dead = new List<string>();
            foreach ( var name in names )
            {
                tiers++;
                var raw = Raw( slot, name );
                var expect1 = slot.Upgraded( name, raw, 1 );
                var expect4 = slot.Upgraded( name, raw, 4 );
                var scale1 = slot.UpgradedScale( name, Scale( slot, name ), 1 );
                var scale4 = slot.UpgradedScale( name, Scale( slot, name ), 4 );
                float got1, got4;
                bool baseTier = !Near( expect1, expect4 );
                bool scaleTier = !Near( scale1, scale4 );
                try
                {
                    got1 = Prop( one, passive, name );
                    got4 = Prop( four, passive, name );
                }
                catch ( Exception ex )
                {
                    errors.Add( $"{option.Name} slot {index + 1} ({kind}) cannot read {name}: {ex.GetType().Name}" );
                    continue;
                }
                if ( !Near( got1, expect1 ) || !Near( got4, expect4 ) )
                {
                    errors.Add( $"{option.Name} {slot.Key} {name}: cast reads {got1:0.####}/{got4:0.####} at ranks 1/4, the tiers make {expect1:0.####}/{expect4:0.####}" );
                    changed++;
                    continue;
                }
                if ( baseTier )
                {
                    reachedBase++;
                    if ( !Near( got1, got4 ) ) changed++;
                    else dead.Add( name );
                }
                if ( scaleTier && spirit != 0f )
                {
                    var scaled1 = ScaledOf( one, passive, name );
                    var scaled4 = ScaledOf( four, passive, name );
                    var want1 = 1f + spirit * scale1;
                    var want4 = 1f + spirit * scale4;
                    if ( !Near( scaled1, want1 ) || !Near( scaled4, want4 ) )
                    {
                        errors.Add( $"{option.Name} {slot.Key} {name}: spirit scale reads {scaled1:0.####}/{scaled4:0.####}, the tiers make {want1:0.####}/{want4:0.####}" );
                        continue;
                    }
                    reachedScale++;
                    if ( !Near( scaled1, scaled4 ) || !Near( got1, got4 ) ) changed++;
                    else dead.Add( name );
                }
            }

            // The cooldown is the hero's own number: a tier that shortens it has to move the slot the hero times.
            var cooldownTier = names.Contains( "AbilityCooldown" ) &&
                !Near( slot.Upgraded( "AbilityCooldown", Raw( slot, "AbilityCooldown" ), 1 ),
                       slot.Upgraded( "AbilityCooldown", Raw( slot, "AbilityCooldown" ), 4 ) );
            if ( cooldownTier )
            {
                setRank.Invoke( hero, new object[] { index, 1 } );
                var slowCd = hero.SignatureCooldown( index );
                setRank.Invoke( hero, new object[] { index, 4 } );
                var fastCd = hero.SignatureCooldown( index );
                if ( Near( slowCd, fastCd ) )
                    errors.Add( $"{option.Name} {slot.Key}: the cooldown tier is bought, but the slot is {fastCd:0.##}s at rank 4 and {slowCd:0.##}s at rank 1" );
                else changed++;
            }

            // The four numbers the game shows: a tier that changes one of them has to move the ability.
            var headline = new List<string>();
            foreach ( var name in names )
            {
                var isHeadline = name == "Damage" || name.Contains( "Radius", StringComparison.Ordinal ) ||
                    name.EndsWith( "Duration", StringComparison.Ordinal ) || name.EndsWith( "DPS", StringComparison.Ordinal );
                if ( isHeadline && !Near( slot.Upgraded( name, Raw( slot, name ), 1 ), slot.Upgraded( name, Raw( slot, name ), 4 ) ) )
                    headline.Add( name );
            }
            if ( headline.Count > 0 && changed == 0 )
                unreached.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, kind, passive, changes = headline, deadNames = dead } );

            // What actually lands: the same cast at each rank against a body in front, if it deals damage at all.
            var damageTier = names.Contains( "Damage" ) &&
                !Near( slot.Upgraded( "Damage", Raw( slot, "Damage" ), 1 ), slot.Upgraded( "Damage", Raw( slot, "Damage" ), 4 ) );
            if ( damageTier && !passive )
            {
                float Land( int rank )
                {
                    setRank.Invoke( hero, new object[] { index, rank } );
                    abilities.Clear();
                    timers[index] = 0f;
                    recharges[index] = 0f;
                    charges[index] = Math.Max( 1, slot.Charges );
                    hero.EyeAngles = new Angles( -6, 0, 0 );
                    hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Signature = index + 1 }, 1f / 60 );
                    for ( int frame = 0; frame < 90; ++frame ) hero.Simulate( new Deadlock.DeadlockHero.HeroInput(), 1f / 60 );
                    return dummy.DamageTaken;
                }
                var before = dummy.DamageTaken;
                var low = Land( 1 ) - before;
                var mid = dummy.DamageTaken;
                var high = Land( 4 ) - mid;
                abilities.Clear();
                probes++;
                if ( low > .01f && high > .01f )
                {
                    if ( Near( low, high ) )
                        errors.Add( $"{option.Name} {slot.Key}: the damage tier changes the read, but rank 4 landed {high:0.##} where rank 1 landed {low:0.##}" );
                    else probesDiffer++;
                }
                else probeSkips.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, rank1 = low, rank4 = high } );
            }

            // The charge cap is the hero's, and it reads the slot at rank one: named here until the hero asks the
            // slot for its rank (DeadlockHero.Actions.cs ChargesOf).
            if ( names.Contains( "AbilityCharges" ) &&
                !Near( slot.Upgraded( "AbilityCharges", Raw( slot, "AbilityCharges" ), 1 ), slot.Upgraded( "AbilityCharges", Raw( slot, "AbilityCharges" ), 4 ) ) )
                chargesStuck.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, rank1 = slot.Upgraded( "AbilityCharges", Raw( slot, "AbilityCharges" ), 1 ), rank4 = slot.Upgraded( "AbilityCharges", Raw( slot, "AbilityCharges" ), 4 ) } );

            if ( changed == 0 && names.Length > 0 )
                plain.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, kind, names } );

            setRank.Invoke( hero, new object[] { index, 0 } );
            rows.Add( new { hero = option.Name, slot = index + 1, ability = slot.Key, kind, passive, properties = names.Length, moved = changed } );
        }
    }
    catch ( Exception ex )
    {
        errors.Add( $"{option.Name} hurt the scene: {ex.GetType().Name}: {ex.Message}" );
    }
    finally { scene.Destroy(); }
}

return new
{
    Ready = true,
    Passed = errors.Count == 0,
    heroes = list.Length,
    slots = slotsChecked,
    tierProperties = tiers,
    baseTiersReached = reachedBase,
    scaleTiersReached = reachedScale,
    damageProbes = probes,
    damageProbesDiffer = probesDiffer,
    errors,
    unreached,
    inert,
    plain,
    probeSkips,
    chargesStuck,
    Rows = rows
};

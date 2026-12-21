var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var list = Deadlock.DeadlockHero.AvailableHeroes?.Invoke();
if ( list is not { Length: > 0 } ) return new { Ready = false, error = "No playable heroes" };
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var errors = new List<string>();
var rows = new List<object>();
int casts = 0, thrown = 0;
string Origin( Exception ex )
{
    if ( ex.TargetSite?.DeclaringType?.FullName is { Length: > 0 } site ) return site;
    var trace = ex.StackTrace;
    if ( string.IsNullOrEmpty( trace ) ) return ex.GetType().Name;
    foreach ( var line in trace.Split( '\n' ) )
    {
        var at = line.IndexOf( "Deadlock.", StringComparison.Ordinal );
        if ( at >= 0 ) return line[at..].Split( '(' )[0].Trim();
    }
    return trace.Split( '\n' )[0].Trim();
}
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
        if ( hero.Data?.Name != option.Name )
        {
            errors.Add( $"{option.Name}: hero did not load" );
            continue;
        }
        var timers = hero.GetType().GetField( "signatureTimers", flags );
        var charges = hero.GetType().GetField( "signatureCharges", flags );
        var field = hero.GetType().GetField( "abilities", flags );
        if ( timers == null || charges == null || field == null )
            return new { Ready = false, missing = timers == null ? "signatureTimers" : charges == null ? "signatureCharges" : "abilities" };
        var health = hero.GetType().GetProperty( "Health", flags | System.Reflection.BindingFlags.Public );
        Deadlock.DeadlockAbilities Abilities() => (Deadlock.DeadlockAbilities)field.GetValue( hero );
        // A body in front and an ally behind give the unit-targeted, area and support casts something to find.
        var enemy = new GameObject( true, "Enemy" ) { WorldPosition = new Vector3( 220, 0, 2 ) };
        enemy.Components.Create<BoxCollider>().Scale = new Vector3( 40, 40, 120 );
        var dummy = enemy.Components.Create<Deadlock.DeadlockPracticeTarget>();
        dummy.Capacity = 1000000;
        var mate = new GameObject( false, "Ally" ) { WorldPosition = new Vector3( -70, 0, 2 ) };
        var ally = mate.Components.Create<Deadlock.DeadlockHero>();
        ally.StartAtSpawnPoint = false;
        ally.Hero = option.Name;
        mate.Enabled = true;
        Tick( 3 );
        for ( int slot = 0; slot < 4; ++slot )
        {
            var ability = hero.Data.Signatures[slot];
            string kind = ability?.Kind ?? ability?.Key ?? "empty";
            string phase = "cast";
            casts++;
            try
            {
                // A fresh key press: no cast still running, no cooldown and the slot's charges whole.
                Abilities().Clear();
                ((float[])timers.GetValue( hero ))[slot] = 0;
                ((int[])charges.GetValue( hero ))[slot] = Math.Max( 1, ability?.Charges ?? 1 );
                if ( hero.KnockedOut ) health?.SetValue( hero, hero.MaxHealth );
                if ( ally.KnockedOut ) health?.SetValue( ally, ally.MaxHealth );
                hero.EyeAngles = new Angles( -6, 0, 0 );
                hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Signature = slot + 1 }, 1f / 60 );
                // A charge, a channel and a projectile do their work in later updates.
                phase = "run";
                for ( int frame = 0; frame < 30; ++frame ) hero.Simulate( new Deadlock.DeadlockHero.HeroInput(), 1f / 60 );
            }
            catch ( Exception ex )
            {
                thrown++;
                errors.Add( $"{option.Name} slot {slot + 1} ({kind}) threw in its {phase}: {ex.GetType().Name}: {ex.Message} from {Origin( ex )}" );
                rows.Add( new { hero = option.Name, slot = slot + 1, kind, phase, error = ex.GetType().Name, from = Origin( ex ), message = ex.Message } );
            }
            finally
            {
                Abilities().Clear();
            }
        }
        rows.Add( new { hero = option.Name, slots = hero.Data.Signatures.Select( s => s?.Kind ?? s?.Key ).ToArray(), ready = true } );
    }
    catch ( Exception ex )
    {
        thrown++;
        errors.Add( $"{option.Name} hurt the scene: {ex.GetType().Name}: {ex.Message} from {Origin( ex )}" );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = errors.Count == 0 && casts >= 4, casts, thrown, errors, Rows = rows };

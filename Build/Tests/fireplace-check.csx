object CheckFireplace( Deadlock.DeadlockParticleEffect effect )
{
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var type = typeof( Deadlock.DeadlockParticleEffect );
    type.GetMethod( "Create", flags ).Invoke( effect, null );
    var sim = (Deadlock.Particles.ParticleSystemSimulation)type.GetField( "simulation", flags ).GetValue( effect );
    if ( sim is null ) return new { Ready = false, Error = "Fireplace failed to start" };
    var renderer = type.GetField( "renderer", flags ).GetValue( effect );
    var cards = (System.Collections.IList)renderer.GetType().GetField( "renderers", flags ).GetValue( renderer );
    float Scalar( object card, string name )
    {
        var provider = card.GetType().GetProperty( name, flags ).GetValue( card );
        return (float)provider.GetType().GetProperty( "Value" ).GetValue( provider );
    }
    bool emission = cards.Count == 2 && cards.Cast<object>().All( card =>
        Scalar( card, "DiffuseAmount" ) == 0 && Scalar( card, "SelfIllumAmount" ) == 1 )
        && Scalar( cards[0], "OverbrightFactor" ) == 2 && Scalar( cards[1], "OverbrightFactor" ) == 1;

    var point = sim.MainControlPoint;
    var forward = System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitX, point.GetRotation() );
    var placement = effect.ControlPoints.Count == 0 && effect.ControlPointValues.Count == 0
        && effect.WorldPosition.Distance( new Vector3( 11250.201f, -5318.25f, -319.5f ) ) < 0.01f
        && effect.WorldScale.Distance( Vector3.One ) < 0.001f
        && ((Vector3)point.Position).Distance( effect.WorldPosition ) < 0.01f
        && forward.Y < -0.9999f;
    var spawned = new HashSet<int>();
    float left = float.MaxValue, right = float.MinValue, depth = 0;
    var inside = true;
    for ( int i = 0; i < 480; i++ )
    {
        sim.Update( 1f / 60, i / 60f );
        foreach ( var particle in sim.Particles.Initial )
        {
            if ( !spawned.Add( particle.UniqueParticleId ) ) continue;
            var offset = particle.Position - point.Position;
            left = MathF.Min( left, offset.X );
            right = MathF.Max( right, offset.X );
            depth = MathF.Max( depth, MathF.Abs( offset.Y ) );
            inside &= MathF.Abs( offset.X ) <= 30.01f && MathF.Abs( offset.Y ) <= 5.01f
                && offset.Z is >= -10.01f and <= 0.01f;
        }
    }
    var children = sim.Children.Count == 2 && sim.Children.All( child => ReferenceEquals( child.MainControlPoint, point ) );
    var spread = right - left;
    var passed = emission && placement && children && inside && spawned.Count >= 20 && spread > 30;
    return new { Ready = true, Passed = passed, emission, placement, children, inside, count = spawned.Count, spread, depth };
}

var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var root = new GameObject( true, "Hideout fireplace check" );
    var map = root.Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero = "";
    map.MapName = "dl_hideout";
    map.LoadMap();
    var fireplace = scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().SingleOrDefault( effect =>
        effect.Particle?.Definition?.Name.EndsWith( "/hideout_fireplace_fire.vpcf", StringComparison.OrdinalIgnoreCase ) == true );
    if ( !fireplace.IsValid() ) return new { Ready = false, Error = "Missing fireplace" };
    return CheckFireplace( fireplace );
}
finally { scene.Destroy(); }

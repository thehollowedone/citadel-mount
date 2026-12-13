var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var fire = Deadlock.DeadlockParticleSystem.Load( "particles/hideout/hideout_fireplace_fire.vpcf" );
if ( fire?.Definition is null ) return new { Ready = false };

// Compare with the analytic midpoint using the slopes in this installation.
var passed = true;
var samples = new List<object>();
foreach ( var op in fire.Definition.Data["m_Operators"].Values )
{
    var curve = op["m_InputValue"]?["m_Curve"];
    var field = Deadlock.KVObjectExtensions.GetInt32Property( op, "m_nOutputField", 3 );
    if ( field is not (3 or 7) || curve?["m_spline"] is not { Count: >= 3 } ) continue;
    var a = curve["m_spline"][1];
    var b = curve["m_spline"][2];
    float Value( Deadlock.KVObject key, string name ) => Deadlock.KVObjectExtensions.GetFloatProperty( key, name );
    float width = Value( b, "x" ) - Value( a, "x" );
    float expected = (Value( a, "y" ) + Value( b, "y" )) * 0.5f
        + width * (Value( a, "m_flSlopeOutgoing" ) - Value( b, "m_flSlopeIncoming" )) / 8f;
    expected = Math.Clamp( expected, 0f, 1f );
    var actual = new Deadlock.Particles.Utils.PiecewiseCurve( curve, false ).Evaluate( Value( a, "x" ) + width / 2 );
    samples.Add( new { field, expected, actual } );
    passed &= MathF.Abs( actual - expected ) < .0001f;
}

var scene = new Scene();
try
{
    using var scope = scene.Push();
    var flame = new GameObject( true, "Fireplace dimmer" ).Components.Create<Deadlock.DeadlockParticleEffect>();
    flame.Particle = Deadlock.DeadlockParticleSystem.Load( "particles/hideout/hideout_fireplace_shadowedlight.vpcf" );
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    object Field( object o, string name ) => o.GetType().GetField( name, flags ).GetValue( o );
    flame.GetType().GetMethod( "Create", flags ).Invoke( flame, null );
    var sim = (Deadlock.Particles.ParticleSystemSimulation)Field( flame, "simulation" );
    var renderers = (System.Collections.IList)Field( Field( flame, "renderer" ), "renderers" );
    var lamp = renderers[0];
    var act = lamp.GetType().GetMethod( "Act" );
    float Sample( int ticks )
    {
        for ( int i=0; i<ticks; ++i ) sim.Update( 1f/60, sim.RenderState.Age + 1f/60 );
        act.Invoke( lamp, new object[] { sim.Particles, sim.RenderState } );
        var list = (System.Collections.IList)lamp.GetType().GetProperty( "Lights" ).GetValue( lamp );
        var light = list[0];
        return ((System.Numerics.Vector3)light.GetType().GetField( "Color" ).GetValue( light )).Length();
    }
    var low = Sample( 6 );  // 0.1s
    var peak = Sample( 18 ); // 0.4s
    var next = Sample( 96 ); // 2.0s, one full loop later
    passed &= samples.Count == 2 && low > 0 && MathF.Abs( peak/low - 4f/3 ) < .001f && MathF.Abs( next/peak - 1 ) < .001f;
    return new { Ready = true, Passed = passed, samples, low, peak, next };
}
finally { scene.Destroy(); }

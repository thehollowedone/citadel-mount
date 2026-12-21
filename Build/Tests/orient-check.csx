var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Stage = "mount" };
var ray = Deadlock.DeadlockParticleSystem.Load( "particles/environment/spirit_orb_dropped_claim_ray.vpcf" );
if ( ray?.Definition == null ) return new { Ready = false, Stage = "ray" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var effect = new GameObject( true, "Claim ray" ).Components.Create<Deadlock.DeadlockParticleEffect>();
    effect.Particle = ray;
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    effect.GetType().GetMethod( "Create", flags ).Invoke( effect, null );
    var sim = (Deadlock.Particles.ParticleSystemSimulation)effect.GetType().GetField( "simulation", flags ).GetValue( effect );
    var operators = (System.Collections.IList)sim.GetType().GetField( "operators", flags ).GetValue( sim );
    var orient = operators.Cast<object>().FirstOrDefault( op => op.GetType().Name == "Orient2DRelToCP" );
    if ( orient == null ) return new { Ready = true, Passed = false, Stage = "registration" };
    sim.Update( 1f / 60f, 1f / 60f );
    var count = sim.Particles.Count;
    if ( count != 3 ) return new { Ready = true, Passed = false, count };

    bool CheckEndpoints()
    {
        for ( var i = 0; i < count; ++i )
        {
            var p = sim.Particles.Current[i];
            var tail = p.PositionPrevious - p.Position;
            if ( !(MathF.Abs( tail.Z - 150f ) < .001f && MathF.Abs( tail.X ) < .001f && MathF.Abs( tail.Y ) < .001f) )
                return false;
        }
        return true;
    }

    float Roll( float x, float y, float initial, float strength )
    {
        ref var p = ref sim.Particles.Current[0];
        p.Position = sim.GetControlPoint( 0 ).Position + new System.Numerics.Vector3( x, y, 20 );
        p.Rotation = new System.Numerics.Vector3( 0, 0, initial );
        orient.GetType().GetMethod( "Operate" ).Invoke( orient, new object[] { sim.Particles, 1f / 60f, sim.RenderState, strength } );
        return p.Rotation.Z;
    }
    var endpoints = CheckEndpoints();
    var north = Roll( 0, 1, 0, 1 );
    var vertical = Roll( 0, 0, .75f, 1 );
    var acrossSeam = Roll( -1, -1, 3 * MathF.PI / 4, .5f );
    var passed = endpoints && MathF.Abs( north - MathF.PI / 2 ) < .0001f
        && vertical == .75f && MathF.Abs( acrossSeam - MathF.PI ) < .0001f;
    return new { Ready = true, Passed = passed, count, endpoints, north, vertical, acrossSeam };
}
finally { scene.Destroy(); }

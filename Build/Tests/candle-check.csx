var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var failures = new System.Collections.Generic.List<string>();
var tests = 0;
foreach ( var (path, rate, lifetime) in new[]
{
    ("particles/environment/candle_flame.vpcf", 20, 0.4f),
    ("particles/fire/simple_candle.vpcf", 12, 1f)
} )
{
    var asset = Deadlock.DeadlockParticleSystem.Load( path );
    if ( asset?.Definition is null ) return new { Ready = false, Error = $"Missing {path}" };
    foreach ( var fps in new[] { 30, 60, 144, 240 } )
    {
        var sim = new Deadlock.Particles.ParticleSystemSimulation( asset.Definition, null );
        sim.MainControlPoint.Position = new System.Numerics.Vector3( 11444.28f, -6906.516f, -248.312f );
        for ( var frame = 1; frame <= 4 * fps; frame++ )
        {
            sim.Update( 1f / fps, frame / (float)fps );
            // Compare the simulation clock on every frame, independent of each flame's random phase.
            var ticks = frame * 60 / fps;
            if ( System.MathF.Abs( sim.RenderState.Age - ticks / 60f ) > 0.00002f ||
                (ticks > 0 && sim.Particles.CurrentFrameTime != 1f / 60) )
            {
                failures.Add( $"{path} at {fps} FPS, clock diverged on frame {frame}" );
                break;
            }
        }

        var last = sim.Particles.Count > 0 ? sim.Particles.Current[sim.Particles.Count - 1] : default;
        if ( last.UniqueParticleId + 1 != rate * 4 || last.Lifetime != lifetime )
            failures.Add( $"{path} at {fps} FPS, expected {rate * 4} emissions and {lifetime}s lifetime" );

        sim.Update( 1f / 120, 4f + 1f / 120 );
        sim.Replay();
        sim.Update( 1f / 120, 1f / 120 );
        if ( sim.RenderState.Age != 0f ) failures.Add( $"{path} retained a partial step on replay" );
        tests++;
    }
}
return new { Ready = true, Passed = failures.Count == 0, Tests = tests, Failures = failures };

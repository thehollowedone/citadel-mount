var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var asset = Deadlock.DeadlockParticleSystem.Load( "particles/environment/backdrop_street_01.vpcf" );
if ( asset?.Definition is null ) return new { Ready = false, Error = "Missing street backdrop" };
var sim = new Deadlock.Particles.ParticleSystemSimulation( asset.Definition, null );
var eye = new System.Numerics.Vector3( 45, -120, 65 );
sim.SetCameraPosition( eye );
var failures = new System.Collections.Generic.List<string>();
var count = 0;
void Check( string name, float x, float y, float z, float angle, float left, float up, float facing )
{
    sim.MainControlPoint.Position = eye + new System.Numerics.Vector3( x, y, z );
    sim.GetControlPoint( 1 ).Position = new System.Numerics.Vector3( 77, 12, 35 );
    sim.GetControlPoint( 4 ).Position = new System.Numerics.Vector3( 77 );
    sim.Update( 1f / 60, ++count / 60f );
    var a = sim.GetControlPoint( 1 ).Position;
    var d = sim.GetControlPoint( 4 ).Position;
    var angleError = System.MathF.IEEERemainder( a.X - angle, 2f * System.MathF.PI );
    var error = (d - new System.Numerics.Vector3( left, up, facing )).Length();
    if ( !(System.MathF.Abs( angleError ) < 0.0001f && error < 0.0001f && a.Y == 12 && a.Z == 35) )
        failures.Add( $"{name} angle CP {a}, direction CP {d}" );
}
const float halfPi = System.MathF.PI / 2;
Check( "left", 0, 1, 0, 0, 10, 0, 0 );
Check( "up", 0, 0, 1, halfPi, 0, 10, 0 );
Check( "right", 0, -1, 0, System.MathF.PI, -10, 0, 0 );
Check( "down", 0, 0, -1, -halfPi, 0, -10, 0 );
Check( "front", 1, 0, 0, 0, 0, 0, 1 );
Check( "behind", -1, 0, 0, 0, 0, 0, -1 );
Check( "at eye", 0, 0, 0, 0, 0, 0, 0 );
Check( "diagonal", 12, 3, 4, System.MathF.Atan2( 4, 3 ), 6, 8, 12f / 13 );
sim.RenderState.CameraRotation = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitZ, halfPi );
Check( "yaw", -1, 1, 0, 0, 10, 0, System.MathF.Sqrt( 0.5f ) );
Check( "yaw on axis", 0, 1, 0, 0, 0, 0, 1 );
sim.RenderState.CameraRotation = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitX, halfPi );
Check( "roll", 0, 0, 1, 0, 10, 0, 0 );
sim.RenderState.CameraRotation = System.Numerics.Quaternion.CreateFromYawPitchRoll( 0.7f, 2.9f, -1.7f );
Check( "at eye with roll", 0, 0, 0, 0, 0, 0, 0 );
return new { Ready = true, Passed = failures.Count == 0 && sim.Particles.Count >= 2, Tests = count, Failures = failures, LiveParticles = sim.Particles.Count };

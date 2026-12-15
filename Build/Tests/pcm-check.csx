var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
var type = mount?.GetType().Assembly.GetType("Sandbox.Mounting.Deadlock.MapSoundData");
if ( type == null ) return new { Ready = false };
var method = type.GetMethod( "ResolveLoop", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic );
if ( method == null ) return new { Ready = true, Passed = false, error = "Missing PCM frame validation" };
(int, int) Resolve( string format, int channels, int length, int count, int start, int end ) =>
    ((int, int))method.Invoke( null, new object[] { format, channels, length, count, start, end } );

var incomplete = false;
try { Resolve( "PCM16", 2, 7, 100, -1, 0 ); }
catch ( System.Reflection.TargetInvocationException e ) when ( e.InnerException is System.IO.InvalidDataException )
{
    incomplete = true;
}
var clamped = Resolve( "PCM16", 2, 8, 100, 1, 100 ) == (1, 2);
var disabled = Resolve( "PCM16", 2, 8, 100, 2, 100 ) == (-1, 0);
var stereo8 = Resolve( "PCM8", 2, 8, 100, 0, 0 ) == (0, 4);
var shorter = Resolve( "PCM16", 1, 8, 3, 1, 0 ) == (1, 3);
var compressed = Resolve( "MP3", 2, 7, 100, 1, 90 ) == (1, 90);
return new { Ready = true, Passed = incomplete && clamped && disabled && stereo8 && shorter && compressed,
    incomplete, clamped, disabled, stereo8, shorter, compressed };

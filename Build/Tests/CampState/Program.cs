using Deadlock;
using System;

int checks = 0;
void Check( bool ok )
{
	if ( !ok ) throw new InvalidOperationException( $"Camp state check {checks} failed." );
	checks++;
}

var slot = new CampSlotState();
foreach ( float start in new float[] { 0, 120, 300, 480 } )
foreach ( float interval in new float[] { 85, 280, 300, 320 } )
foreach ( float maximum in new float[] { 142, 354, 1246 } )
{
	slot.Reset( 10, start );
	var now = 10 + start;
	Check( !slot.IsReady( now - .1f ) && slot.IsReady( now ) );
	Check( slot.HealthForSpawn( maximum ) == maximum );
	slot.Suspend( now, maximum / 2, interval );
	Check( slot.IsReady( now ) && slot.HealthForSpawn( maximum ) == maximum / 2 );
	slot.Retry( now );
	Check( !slot.IsReady( now + 9 ) && slot.IsReady( now + 10 ) );
	Check( slot.HealthForSpawn( maximum ) == maximum / 2 );
	slot.Suspend( now + 10, 0, interval );
	Check( !slot.IsReady( now + 9 + interval ) && slot.IsReady( now + 10 + interval ) );
	Check( slot.HealthForSpawn( maximum ) == maximum );
	slot.Died( now, interval );
	slot.Retry( now );
	Check( !slot.IsReady( now + 10 ) );
}
slot.Suspend( 0, float.NaN, float.PositiveInfinity );
Check( !slot.IsReady( 44 ) && slot.IsReady( 45 ) );
Console.WriteLine( $"{checks} camp lifecycle checks passed." );
const string crate = "models/items/item_crate";
float Mass( string path, float mass ) => Sandbox.Mounting.Deadlock.BreakablePieces.BodyMass(
	path, mass, p => p == crate + ".vmdl" );
foreach ( var original in new[] { 0f, .1f, 1f, 50f, 200f } )
{
	var mass = Mass( crate + "/piece_01.vmdl", original );
	if ( mass <= 0 || mass * 2000 >= 1000 || (original > 0 && mass > original)
		|| Mass( crate + ".vmdl", original ) != original
		|| Mass( crate + "/piece_other.vmdl", original ) != original
		|| Mass( "unrelated/piece_01.vmdl", original ) != original )
		throw new InvalidOperationException( "Debris mass regression" );
}
Console.WriteLine( "Debris impact and intact prop checks passed." );

var snow = new DeadlockSnowSurface();
int snowChecks = 0;
void Snow( bool pass )
{
	if ( !pass ) throw new InvalidOperationException( $"Snow check {snowChecks} failed." );
	snowChecks++;
}
// Adjacent negative and positive tiles share edges but not unrelated grid cells.
for ( int x = -17; x <= 17; x++ )
for ( int y = -17; y <= 17; y++ )
	snow.Remember( x, y, 2 * x + 100 * y, 130, .75f, 100 );
for ( int x = -17; x <= 17; x++ )
for ( int y = -17; y <= 17; y++ )
{
	float z = 2 * x + 100 * y;
	Snow( snow.Recall( x, y, z, 112, out var until, out var depth ) && until == 130 && depth == .75f );
	Snow( !snow.Recall( x, y, z + 32, 112, out _, out _ ) );
	Snow( !snow.Recall( x, y, z, 130, out _, out _ ) );
}
Snow( DeadlockSnowSurface.Removed( 130, .75f, 112 ) == .75f );
Snow( DeadlockSnowSurface.Removed( 130, .75f, 121 ) == .375f );
Snow( DeadlockSnowSurface.Removed( 130, .75f, 130 ) == 0 );
for ( int i = 1; i <= 500; i++ )
{
	float now = 200 + i * .1f;
	snow.Remember( i * 16, 128, 12, now + 30, 1, now );
	Snow( snow.HistoryCount <= 128 && snow.Recall( i * 16, 128, 12, now, out _, out _ ) );
	Snow( !snow.Recall( i * 16 + 1, 128, 12, now, out _, out _ ) );
}
Snow( snow.HistoryCount == 128 && !snow.Recall( 16, 128, 12, 201, out _, out _ ) );
Console.WriteLine( $"{snowChecks} snow history checks passed." );

var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Stage = "mount" };
var failures = new List<string>();
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
const string folder = "particles/hideout/hideout_ball_minigame/";
var tint = new System.Numerics.Vector3( 0.03f, 0.11f, 0.23f );
int initialized = 0, operated = 0;
void Check( string name, bool rope = false, bool sparkles = false )
{
    var asset = Deadlock.DeadlockParticleSystem.Load( folder + name + ".vpcf" );
    if ( asset?.Definition is null ) { failures.Add( name + " missing" ); return; }
    var files = Activator.CreateInstance(typeof(Deadlock.Particles.ParticleSystemSimulation).Assembly.GetType("Deadlock.Particles.ParticleResourceFiles"), true);
    var sim = new Deadlock.Particles.ParticleSystemSimulation( asset.Definition, (Deadlock.Particles.IFileLoader)files );
    sim.MainControlPoint.Position = new System.Numerics.Vector3( 42, 55, 88 );
    sim.GetControlPoint( 3 ).Position = tint;
    var items = sim.Particles;
    if ( items.Add() != 0 ) { failures.Add( name + " unexpected spawn" ); return; }
    var sample = new Deadlock.Particles.Particle { Age = 0.2f, Lifetime = 1f };
    var before = initialized;
    foreach ( var init in (System.Collections.IEnumerable)sim.GetType().GetField( "initializers", flags ).GetValue( sim ) )
    {
        if ( init.GetType().Name != "InitVectorAttributeExpression" ) continue;
        sample = (Deadlock.Particles.Particle)init.GetType().GetMethod( "Initialize" )
            .Invoke( init, new object[] { sample, items, sim.RenderState } );
        initialized++;
    }
    if ( initialized - before < (sparkles ? 1 : 2) ) failures.Add( name + " missing initializer" );
    if ( sparkles ) return;
    var expected = System.Numerics.Vector3.Lerp( tint, sample.ScratchVector, rope ? 0.9f : 0.66f );
    var actual = rope ? sample.ScratchVector2 : sample.Color;
    if ( !(sample.ScratchVector.Length() > 0 && (expected - actual).Length() < 0.0001f) )
        failures.Add( $"{name} scratch {sample.ScratchVector} expected {expected} got {actual}" );
    if ( !rope ) return;
    if ( sample.Position != System.Numerics.Vector3.Zero ) failures.Add( "preview offset leaked to live particles" );
    sample.ScratchVector2 = tint;
    items.Initial[0] = sample;
    sample.ScratchVector2 = new System.Numerics.Vector3( 88 );
    sample.Color = System.Numerics.Vector3.Zero;
    items.Current[0] = sample;
    foreach ( var op in (System.Collections.IEnumerable)sim.GetType().GetField( "operators", flags ).GetValue( sim ) )
    {
        if ( op.GetType().Name != "SetVectorAttributeExpression" ) continue;
        op.GetType().GetMethod( "Operate" ).Invoke( op, new object[] { items, 1f / 60, sim.RenderState, 0.5f } );
        operated++;
        if ( !((items.Current[0].Color - tint * 0.5f).Length() < 0.0001f) )
            failures.Add( $"snapshot or strength mismatch {items.Current[0].Color}" );
    }
}
foreach ( var tier in new[] { "soft", "shiny", "max" } ) Check( "hideout_ball_minigame_rays_" + tier + "_tier" );
Check( "hideout_ball_minigame_rays_flame_rope_soft", rope: true );
Check( "hide_ball_minigame_rays_shiny_tier_sparkles", sparkles: true );
return new { Ready = true, Passed = failures.Count == 0 && operated == 1, Initialized = initialized, Operated = operated, Failures = failures };

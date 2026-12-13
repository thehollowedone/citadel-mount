var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Error = "Mount unavailable" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var root = new GameObject( true, "Tunnel checks" );
    var map = root.Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    var networks = scene.GetAllComponents<Deadlock.DeadlockTunnel>().ToArray();
    if ( networks.Length != 1 ) return new { Ready = false, Networks = networks.Length };
    var tunnel = networks[0];
    // Midtown ID 0 has 67 resolved pairs including a self-link on south_sewer_11.
    // Neither of ID 2's camp links has a tunnel trigger.
    var scheduled = typeof(Sandbox.Internal.IUpdateSubscriber).IsAssignableFrom( tunnel.GetType() );
    var linked = tunnel.Links.Count == 66 && tunnel.Volumes.Count == 100 &&
        tunnel.Links.All( e => e.A != e.B ) &&
        tunnel.Links.Any( e => e.A.Name.EndsWith( "south_sewer_12" ) && e.B.Name.EndsWith( "south_sewer_11" ) ) &&
        tunnel.Volumes.All( v => v.IsValid() && v.IsTrigger ) &&
        tunnel.Routes.IsValid() && tunnel.Routes.Entrances.Any( e => e.AllowTiny );
    var checkedLinks = 0;
    foreach ( var edge in tunnel.Links )
    {
        var a = edge.A.WorldPosition;
        var b = edge.B.WorldPosition;
        var direction = (b - a).WithZ( 0 ).Normal;
        if ( direction.Length < 0.99f ) continue;
        var mid = (a + b) * 0.5f - Vector3.Up * 700;
        var forward = direction * 110 + Vector3.Up * 12;
        if ( !tunnel.TryGuide( mid, forward, out var guided ) || guided.Distance( forward ) > 0.05f ||
             !tunnel.TryGuide( mid, -forward, out var back ) || back.Distance( -forward ) > 0.05f ||
             tunnel.TryGuide( mid, Vector3.Zero, out _ ) ) continue;
        checkedLinks++;
    }
    bool outside = !tunnel.TryGuide( new Vector3( 90000, 90000, 0 ), Vector3.Forward * 100, out _ );
    return new { Ready = true, Passed = scheduled && linked && checkedLinks == tunnel.Links.Count && outside, scheduled, linked,
        Links = tunnel.Links.Count, Volumes = tunnel.Volumes.Count, checkedLinks, outside };
}
finally { scene.Destroy(); }

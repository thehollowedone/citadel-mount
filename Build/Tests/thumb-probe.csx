// The map picker asks Texture.Load for a shipped thumbnail by the scene's own resource path; this proves the file the
// mount ships is the one that lookup finds, through the same loader the picker uses.
var mount = await Sandbox.Mounting.Directory.Mount("citadel");
if (mount?.IsMounted != true) return new { Ready = false };

// The loader fills the placeholder asynchronously; give it a moment before reading the size.
await System.Threading.Tasks.Task.Delay( 500 );

var rows = new List<object>();
var passed = true;
foreach (var map in new[] { "dl_hideout", "dl_midtown", "hero_testing", "new_player_basics" })
{
    var path = $"mount://citadel/maps/{map}.scene";
    var thumbnail = Texture.Load( "thumb:" + path, false );
    await System.Threading.Tasks.Task.Delay( 500 );
    var ok = thumbnail is { IsValid: true, IsError: false } && thumbnail.Width > 1;
    rows.Add( new
    {
        map,
        ok,
        width = thumbnail?.Width ?? 0,
        height = thumbnail?.Height ?? 0
    } );
    passed &= ok;
}

return new { Ready = true, Passed = passed, rows };

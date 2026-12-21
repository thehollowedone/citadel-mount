// No content the mount drops goes unnamed.
//
// The project's content rule: no filters, and every file the mount cannot read is named in one log line with the
// reason - a format with no reader, a DATA block that won't parse, a payload in a codec SoundFile can't take.
// Silence about a dropped resource is the bug, so this reads the engine's own log across a Hideout load and a
// Midtown load and fails any drop line that does not name what it dropped - "skipped 3 files" included, even
// though the load succeeded. The window is the log's own bytes, sized before the loads and read after, so the
// check covers these two loads and not the session's earlier noise.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};

// The engine's log directory, as docs/performance.md §1 names it: <sbox>/logs/sbox-dev.log, with the game's own
// sbox.log beside it. Found by walking up from the running assembly, then the Steam install.
string Logs()
{
    for(var dir=new System.IO.DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
    {
        var logs=System.IO.Path.Combine(dir.FullName,"logs");
        if(System.IO.Directory.Exists(logs)&&System.IO.Directory.GetFiles(logs,"sbox*.log").Length>0)return logs;
    }
    const string fallback="C:/Program Files (x86)/Steam/steamapps/common/sbox/logs";
    return System.IO.Directory.Exists(fallback)?fallback:null;
}
var logs=Logs();
if(logs is null)return new{Ready=true,Passed=false,reason="no s&box log directory was found, so the load's own lines could not be read"};
Dictionary<string,long> Sizes()
{
    var sizes=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    foreach(var file in System.IO.Directory.GetFiles(logs,"sbox*.log"))sizes[file]=new System.IO.FileInfo(file).Length;
    return sizes;
}
List<string> Appended(Dictionary<string,long> from)
{
    var lines=new List<string>();
    foreach(var file in System.IO.Directory.GetFiles(logs,"sbox*.log"))
    {
        var length=new System.IO.FileInfo(file).Length;
        var start=from.TryGetValue(file,out var was)?was:0;
        if(length<=start)continue;
        using var stream=new System.IO.FileStream(file,System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.ReadWrite);
        stream.Seek(start,System.IO.SeekOrigin.Begin);
        var take=(int)Math.Min(length-start,8*1024*1024);
        var buffer=new byte[take];
        var read=0;
        while(read<take){var got=stream.Read(buffer,read,take-read);if(got<=0)break;read+=got;}
        lines.AddRange(System.Text.Encoding.UTF8.GetString(buffer,0,read).Split('\n'));
    }
    return lines;
}
void Load(string mapName)
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var map=new GameObject(true,"Drop "+mapName).Components.Create<Deadlock.DeadlockMap>();
        map.MapName=mapName;
        map.SpawnHero="";
        map.LoadMap();
        for(var i=0;i<10;i++)scene.GameTick(1f/60);
    }
    finally{scene.Destroy();}
}

var started=Sizes();
Load("dl_hideout");
Load("dl_midtown");
// The engine's log writer runs on its own thread, so the line a long build writes as it finishes can land a
// moment after the load returns: poll for it instead of reading once.
var lines=Appended(started);
for(var i=0;i<600&&!lines.Any(l=>l.Contains("dl_midtown")&&l.Contains("load"));i++)
{
    System.Threading.Thread.Sleep(100);
    lines=Appended(started);
}
var errors=new List<string>();
if(lines.Count==0)return new{Ready=true,Passed=false,reason="the log did not grow during the two loads, so there was nothing to read: "+logs};

// The mount's own reporting carries one of these tags. A load that wrote none of them left no evidence here at all.
var mine=lines.Where(l=>l.Contains("[citadel]")||l.Contains("[ResourceLoader]")||l.Contains("[Deadlock")).ToArray();
// What the mount says when it drops something, and what it must say beside it: the resource's own name, in quotes.
var drops=new[]{"couldn't","could not","can't","cannot","no reader","unsupported","not supported","skipped","dropped",
    "ignored","missing","unread","failed","no data block","is empty"};
var content=new[]{"file","resource","particle","sound","event","model","material","texture","vdata","vpcf","vsnd",
    "vmat","vmdl","vtex","vnmgraph","entity","sprite","graph","animation","decal","prefab"};
bool Named(string line)=>line.Contains('\'')||line.Contains('"');
var unnamed=new List<string>();
var named=new List<string>();
foreach(var line in mine)
{
    var lower=line.ToLowerInvariant();
    if(!drops.Any(verb=>lower.Contains(verb)))continue;
    if(!content.Any(noun=>lower.Contains(noun)))continue;
    (Named(line)?named:unnamed).Add(line.Trim());
}
foreach(var line in unnamed.Take(6))
    errors.Add("a drop with nothing named:"+line);
// Both loads have to have reported themselves in this window, or the silence above is the log's, not the mount's.
foreach(var mapName in new[]{"dl_hideout","dl_midtown"})
    if(!mine.Any(l=>l.Contains(mapName)&&l.Contains("load")))
        errors.Add("the "+mapName+" load left no line in the log window, so nothing above covers it");

return new{Ready=true,Passed=errors.Count==0,errors,logs,appended=lines.Count,mountLines=mine.Length,
    dropped=named.Count,unnamed=unnamed.Count,
    namedLines=named.Take(20).Select(l=>l.Trim()).ToArray(),
    maps=mine.Where(l=>l.Contains("load")).Take(4).Select(l=>l.Trim()).ToArray()};

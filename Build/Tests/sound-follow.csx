// A cue a body makes follows that body.
//
// A point play leaves the voice where it started: a two-second line or a footstep plays from the spot the
// speaker stood on, so a hero running away from its own voice sounds disembodied. The mount's follow form hands
// the handle to the engine's own follower (SoundHandle.Parent plus FollowParent), which rewrites the voice's
// world transform from the emitter every frame. This requires the followed voice to keep the emitter's position,
// to stay a 3D source at it, and a point play to stay put.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};

var stat=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Sound follow").Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero="";
    map.MapName="dl_hideout";
    map.LoadMap();

    var audio=scene.GetAllComponents<Deadlock.DeadlockMapAudio>().Single();
    // The beds manage themselves; this case plays its own voices off a source the map already carries.
    audio.Enabled=false;
    var source=audio.Sources.First(s=>!s.AmbientZone&&s.Tracks.Length>0);

    var playAt=audio.GetType().GetMethod("PlayAt",stat,null,
        new[]{typeof(Deadlock.DeadlockMapAudioSource),typeof(GameObject),typeof(Vector3),typeof(float?)},null);
    if(playAt is null)return new{Ready=true,Passed=false,errors=new[]{"DeadlockMapAudio has no PlayAt(source, emitter, at, pitch) to hold a voice on a body - the mount's follow form is gone"}};

    var emitter=new GameObject(true,"Emitter"){WorldPosition=new Vector3(0,0,0)};
    var chest=emitter.WorldPosition+Vector3.Up*48f;
    var followed=(SoundHandle)playAt.Invoke(null,new object[]{source,emitter,chest,null});
    var placed=(SoundHandle)playAt.Invoke(null,new object[]{source,null,chest,null});

    var errors=new List<string>();
    // Asked at once, before any frame runs: the point the caller gave, held in the body's own space.
    var onBody=followed is{IsPlaying:true}&&followed.FollowParent&&followed.Parent==emitter;
    var local=followed is not null&&followed.LocalTransform.Position.Distance(Vector3.Up*48f)<1f;
    var threeD=followed is not null&&followed.SpacialBlend>.5f;
    var point=placed is{IsPlaying:true}&&!placed.FollowParent&&placed.Parent is null;
    if(!onBody)
        errors.Add("a cue played with an emitter is not following it: the voice is left at the point it started from, so a hero running away from its own line sounds disembodied");
    if(!local)
        errors.Add("a followed voice did not keep the caller's point in the emitter's own space, so a muzzle or chest cue plays from the body's origin");
    if(!threeD)
        errors.Add("a followed voice is not spatially blended, so it would carry no distance or direction from the body");
    if(!point)
        errors.Add("a cue played at a world position started following something, so an impact on a wall or a pad would move with a body");

    // A body that walks away: the engine's follower moves the voice on its own, a frame at a time.
    var away=new Vector3(600,0,0);
    emitter.WorldPosition=away;
    var moved=false;
    for(int i=0;i<40&&!moved;i++)
    {
        await System.Threading.Tasks.Task.Delay(25);
        moved=followed!.Position.Distance(away+Vector3.Up*48f)<1f;
    }
    var stayed=placed!.Position.Distance(chest)<1f;
    if(!moved)
        errors.Add($"a followed voice stayed at {followed!.Position} while its emitter walked to {away}: nothing is driving the handle's position from the body");
    if(!stayed)
        errors.Add($"a voice played at a point moved to {placed.Position} when an unrelated body moved, so a static impact would drift");

    followed.Stop();
    placed.Stop();
    emitter.Destroy();
    return new{Ready=true,Passed=errors.Count==0,onBody,local,threeD,point,moved,stayed,errors};
}
finally{scene.Destroy();}

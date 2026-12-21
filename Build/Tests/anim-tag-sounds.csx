// A clip's sound event carries a tag, and the tag reaches a sound the game actually ships.
//
// A compiled clip's event of class CNmTaggedSoundEvent names an animation tag ("footstep", "jumpland",
// "reload_mid"), not a sound event: the unit's own scripts/tagged_sounds/<unit>_anim_sounds.vdata_c says which event
// that tag plays, so one clip sounds like Abrams on Abrams. The reader used to fall through to a bare Event, which
// dispatched nothing, so every footstep, land, mantle and reload in the game was silent and nothing said so. This
// reads the shipped clips and tables the way the mount does and requires the chain to be whole: the class maps to a
// TaggedSoundEvent that keeps its tag, the hero's table names an event for that tag, and the mounted sound events
// hold the event that table names.
var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var errors=new List<string>();
var stat=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
var inst=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var rows=new List<object>();

// 1. The reader's mapping, on the two classes a clip can name: the tagged one keeps its tag, the plain one does not.
{
    var tagged=new Deadlock.KVObject();
    tagged["_class"]="CNmTaggedSoundEvent";
    tagged["m_name"]="footstep";
    var plain=new Deadlock.KVObject();
    plain["_class"]="CNmSoundEvent";
    plain["m_name"]="Ambient.Hideout.Ring";
    var a=Deadlock.Animation.Event.Create(tagged,1f);
    var b=Deadlock.Animation.Event.Create(plain,1f);
    var taggedOk=a is Deadlock.Animation.TaggedSoundEvent t&&t.Tag=="footstep";
    var plainOk=b is Deadlock.Animation.SoundEvent&&b is not Deadlock.Animation.TaggedSoundEvent;
    rows.Add(new{read=taggedOk,plain=plainOk,tag=(a as Deadlock.Animation.TaggedSoundEvent)?.Tag});
    if(!taggedOk)
        errors.Add("a clip event of class CNmTaggedSoundEvent did not parse into a TaggedSoundEvent carrying its m_name: every footstep, land and reload in the game dispatches nothing - look at Deadlock.Animation.Event.Create's class table and TaggedSoundEvent's reader");
    if(!plainOk)
        errors.Add("a clip event of class CNmSoundEvent is not a plain SoundEvent any more, so the two classes cannot be told apart");
}

// 2. The shipped clips: a hero graph's own event data, parsed the way AnimationClip reads it.
Deadlock.DeadlockAnimationGraph Graph(string hero)
{
    var data=Deadlock.DeadlockHeroData.Load(hero);
    if(data?.ModelName is not { Length: > 0 } model)return null;
    var leaf=model.Replace('\\','/');
    leaf=leaf[(leaf.LastIndexOf('/')+1)..];
    if(leaf.EndsWith(".vmdl",StringComparison.OrdinalIgnoreCase))leaf=leaf[..^5];
    return Deadlock.DeadlockAnimationGraph.Find($"animgraphs/animgraph2/hero/hero.vnmgraph+{leaf}.vnmgraph");
}
string pickedHero=null;
Deadlock.DeadlockAnimationGraph graph=null;
// The first hero whose graph loads and whose clips carry events: the set is walked in the spawn menu's own order so
// a hero whose graph did not load does not decide the case.
var candidates=new List<string>{"hero_abrams","hero_kelvin","hero_infernus","hero_atlas","hero_hornet","hero_drifter"};
if(Deadlock.DeadlockHero.AvailableHeroes?.Invoke() is{ } heroes&&heroes.Length>0)
    foreach(var (name,_) in heroes)
        if(!candidates.Contains(name,StringComparer.OrdinalIgnoreCase))candidates.Add(name);
foreach(var hero in candidates.Take(8))
{
    if(Graph(hero) is not{ } candidate||candidate.Files.Count==0)continue;
    var anyEvent=candidate.Files.Values.Any(file=>Deadlock.KVObjectExtensions.GetArray(file,"m_events") is{ Count: > 0 });
    if(!anyEvent)continue;
    graph=candidate;
    pickedHero=hero;
    break;
}
if(graph is null)
    return new{Ready=true,Passed=false,reason="no hero animation graph loaded from the mount, so the shipped clips' event data could not be read"};
var taggedEvents=new List<Deadlock.Animation.TaggedSoundEvent>();
var plainEvents=0;
var clipFiles=0;
foreach(var pair in graph.Files)
{
    var events=Deadlock.KVObjectExtensions.GetArray(pair.Value,"m_events")?.ToArray();
    if(events is null||events.Length==0)continue;
    clipFiles++;
    foreach(var raw in events)
    {
        var parsed=Deadlock.Animation.Event.Create(raw,1f);
        if(parsed is Deadlock.Animation.TaggedSoundEvent taggedEvent)taggedEvents.Add(taggedEvent);
        else plainEvents++;
    }
}
var tags=taggedEvents.Select(t=>t.Tag).Where(t=>!string.IsNullOrEmpty(t)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t=>t).ToArray();
rows.Add(new{hero=pickedHero,clips=clipFiles,tagged=taggedEvents.Count,plain=plainEvents,tags});
if(taggedEvents.Count==0)
    errors.Add($"{pickedHero}'s graph holds {clipFiles} clips with events but none parsed as a TaggedSoundEvent: the clips' CNmTaggedSoundEvent entries are being read as bare Events and play nothing - look at Deadlock.Animation.Event.Create");
if(taggedEvents.Any(t=>string.IsNullOrEmpty(t.Tag)))
    errors.Add($"{taggedEvents.Count(t=>string.IsNullOrEmpty(t.Tag))} of {taggedEvents.Count} tagged sound events carry no m_name, so they cannot resolve to anything");
if(tags.Length==0&&errors.Count==0)
    errors.Add($"{pickedHero}'s clips carry tagged events but no tag survived parsing");

// 3. The tag's route to a sound: the unit's table, and the event that table names.
var taggedSounds=typeof(Deadlock.Animation.DeadlockTaggedSounds);
var tablesField=taggedSounds.GetField("tables",stat);
var loaderField=taggedSounds.GetField("Loader",stat);
if(tablesField is null)return new{Ready=true,Passed=false,reason="DeadlockTaggedSounds has no table store to read"};
var tables=(Dictionary<string,Dictionary<string,string>>)tablesField.GetValue(null);
if(tables.Count==0)
{
    var loader=loaderField?.GetValue(null) as Action;
    if(loader is null)
        return new{Ready=true,Passed=false,reason="the mount never wired DeadlockTaggedSounds' loader, so no animation tag can resolve to a sound - look at DeadlockMount.Audio.cs's RegisterTaggedSounds"};
    loader();
    tables=(Dictionary<string,Dictionary<string,string>>)tablesField.GetValue(null);
}
if(tables.Count==0)
    return new{Ready=true,Passed=false,reason="the tagged-sound tables did not load from scripts/tagged_sounds, so no tag can resolve to a sound"};

var data=Deadlock.DeadlockHeroData.Load(pickedHero);
var model=Model.Load(Deadlock.DeadlockMounts.Path(data.ModelName));
var tableFor=taggedSounds.GetMethod("TableFor",stat);
var table=tableFor?.Invoke(null,new object[]{model}) as string;
var entries=table is not null&&tables.TryGetValue(table,out var found)?found:null;
var resolveField=typeof(Deadlock.DeadlockMapAudio).GetField("ResolveEvent",stat);
var resolve=resolveField?.GetValue(null) as Delegate;
string Resolved(string tag)
{
    if(entries is null||!entries.TryGetValue(tag,out var eventName))return null;
    if(resolve is null)return eventName;
    return resolve.DynamicInvoke(eventName) is null?null:eventName;
}
var footstep=table is not null&&entries is not null&&entries.ContainsKey("footstep");
var footstepEvent=Resolved("footstep");
// The clip tags this hero's own clips carry, resolved through its own table: the first that has an event is the row.
string clipTag=null,clipEvent=null;
foreach(var tag in tags)
    if(Resolved(tag) is{ Length: > 0 } eventName){clipTag=tag;clipEvent=eventName;break;}
rows.Add(new{model=data.ModelName,table,tables=tables.Count,footstep,footstepEvent,clipTag,clipEvent});
if(table is null)
    errors.Add($"{data.ModelName} maps to no tagged-sound table: its clips' footsteps resolve to nothing - look at DeadlockTaggedSounds.TableFor's model naming");
else if(entries is null)
    errors.Add($"the model maps to table '{table}', which the mount did not load, so its tags resolve to nothing");
else
{
    if(!footstep)
        errors.Add($"'{table}' names no footstep tag, so this unit's steps resolve to nothing - look at the tagged-sound reader in DeadlockMount.Audio.cs");
    else if(footstepEvent is null)
        errors.Add($"'{table}' names a footstep event the mounted sound events do not hold: the tag resolves to a sound that is not there - look at DeadlockTaggedSounds.Play's last check and the sound registration");
    if(tags.Length>0&&clipTag is null)
        errors.Add($"none of the clip tags {string.Join(", ",tags)} resolves through '{table}' to an event the mount plays, so these clips are silent");
}

return new{Ready=true,Passed=errors.Count==0,errors,hero=pickedHero,rows};

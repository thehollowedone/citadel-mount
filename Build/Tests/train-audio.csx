var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var root = new GameObject(true, "Winter train audio test");
    var map = root.Components.Create<Deadlock.DeadlockMap>();
    map.SpawnHero = "";
    map.MapName = "dl_hideout";
    map.LoadMap();
    var train = scene.GetAllComponents<Deadlock.DeadlockTrain>().Single();
    var audio = scene.GetAllComponents<Deadlock.DeadlockTrainAudio>().Single();
    var sources = new[] { audio.Movement, audio.Brake, audio.Crossing, audio.Start, audio.Whistle };
    if (sources.Any(s => s is null)) return new { Ready = false, sourceCount = sources.Count(s => s != null) };
    var tracks = sources.SelectMany(s => s.Tracks).ToArray();
    var files = tracks.Select(SoundFile.Load).ToArray();
    var duplicate = scene.GetAllComponents<Deadlock.DeadlockMapAudio>().SelectMany(x => x.Sources).Any(s => s.Tracks.Intersect(tracks).Any());
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var method = audio.GetType().GetMethod("UpdateCues", flags);
    var voices = (Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>)audio.GetType().GetField("voices", flags).GetValue(audio);
    var fading = (Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>)audio.GetType().GetField("fading", flags).GetValue(audio);
    var origin = train.Engine.WorldPosition;
    void Step(float time, bool moving, bool blocked, Vector3 position)
        => method.Invoke(audio, new object[] { position, origin, moving, blocked, time });
    bool Playing(Deadlock.DeadlockMapAudioSource source) => voices.TryGetValue(source, out var handle) && handle.IsPlaying;
    Step(1, true, false, origin);
    var started = Playing(audio.Movement) && Playing(audio.Whistle);
    var next = origin + Vector3.Right * 80;
    var first = voices.GetValueOrDefault(audio.Movement);
    Step(1.1f, true, false, next);
    var follows = first != null && first == voices.GetValueOrDefault(audio.Movement) && first.Position.Distance(next) < 0.1f;
    Step(1.2f, true, true, next);
    var braking = Playing(audio.Brake) && Playing(audio.Movement);
    Step(1.4f, true, true, next);
    var wheelsOff = !Playing(audio.Movement);
    Step(2, false, true, next);
    var stopped = Playing(audio.Crossing) && !Playing(audio.Movement);
    Step(5, false, false, next);
    var cleared = Playing(audio.Start) && Playing(audio.Movement) && !Playing(audio.Crossing) && !Playing(audio.Brake);
    var initialWhistle = voices.GetValueOrDefault(audio.Whistle);
    Step(5.6f, true, false, next);
    var restarted = Playing(audio.Whistle) && initialWhistle != voices.GetValueOrDefault(audio.Whistle);
    Step(8, true, false, origin + Vector3.Right * 3000);
    var culled = !Playing(audio.Movement);
    Step(9, true, false, next);
    var resumed = Playing(audio.Movement);
    var queued = voices.Concat(fading).ToArray();
    var handles = queued.Select(pair=>pair.Value).ToArray();
    audio.Enabled = false;
    var emptied = voices.Count == 0 && fading.Count == 0;
    // Stop queues work for the mixer. Allow a few audio frames before checking playback.
    for (int attempt=0;attempt<20 && handles.Any(h=>h.IsPlaying && !h.IsStopped);attempt++)
        await System.Threading.Tasks.Task.Delay(100);
    var status = queued.Select(p=>new {p.Key.FadeOut, name=p.Key.Tracks.FirstOrDefault(),p.Value.IsPlaying,p.Value.IsStopped,p.Value.Volume}).ToArray();
    var clean = emptied && handles.All(h => !h.IsPlaying || h.IsStopped);
    var loaded = files.Length == 5 && files.All(x => x is { IsValid: true });
    var anchored = sources.All(s => s.Anchor == train.Engine);
    return new { Ready = true, Passed = loaded && anchored && !duplicate && started && follows && braking && wheelsOff && stopped &&
        cleared && restarted && culled && resumed && clean, loaded, anchored, duplicate, started, follows, braking, wheelsOff,
        stopped, cleared, restarted, culled, resumed, clean, handlesStillPlaying = handles.Count(h => h.IsPlaying), tracks, status };
}
finally { scene.Destroy(); }

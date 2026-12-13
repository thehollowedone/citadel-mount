object CheckEffect(Scene scene, string path)
{
    using var scope = scene.Push();
    var bindings = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var probe = new GameObject(true, "Mounted steam renderer test");
    var effect = probe.Components.Create<Deadlock.DeadlockParticleEffect>();

    effect.Particle = Deadlock.DeadlockParticleSystem.Load(path);
    var effectType = typeof(Deadlock.DeadlockParticleEffect);
    effectType.GetMethod("Create", bindings)?.Invoke(effect, Array.Empty<object>());
    var renderer = effectType.GetField("renderer", bindings)?.GetValue(effect);
    var simulation = effectType.GetField("simulation", bindings)?.GetValue(effect);
    if (renderer is null || simulation is null)
    {
        probe.DestroyImmediate();
        return new { path, Spawned = false };
    }
    var renderers = (System.Collections.IEnumerable)renderer.GetType().GetField("renderers", bindings).GetValue(renderer);
    var modelRenderer = renderers.Cast<object>().SingleOrDefault(x => x.GetType().Name == "RenderSceneModels");
    var update = simulation.GetType().GetMethod("Update", bindings);
    var act = renderer.GetType().GetMethod("Act", bindings);
    for (var i = 1; i <= 180; i++)
    {
        update.Invoke(simulation, new object[] { 1f / 60, i / 60f });
        act.Invoke(renderer, new object[] { new System.Numerics.Vector3(64, 64, 32), true });
    }
    var collection = modelRenderer?.GetType().GetField("_instances", bindings).GetValue(modelRenderer) as System.Collections.IEnumerable;
    var models = collection?.Cast<List<SceneModel>>().SelectMany(pool=>pool).ToArray() ?? Array.Empty<SceneModel>();
    var variants = models.Select(x=>x.Model.ResourcePath).Distinct().ToArray();
    var active = models.Where(x => x.RenderingEnabled).Select(x => new { x.Model.ResourcePath, Sequence = x.CurrentSequence.Name, Time = x.CurrentSequence.Time }).Take(6).ToArray();
    effect.Stop();
    var disposed = !models.Any(x => x.IsValid());
    probe.DestroyImmediate();
    return new { path, Spawned = models.Length > 0, Active = active, DisposedOnStop = disposed, variants, instances=models.Length };
}

async Task<object> CheckMap(string name) {
var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
var scene = Editor.SceneEditorSession.Active?.Scene;
if (mount?.IsMounted != true || scene is null) return new { Ready = false };
using var scope = scene.Push();
var timer = System.Diagnostics.Stopwatch.StartNew();
var root = new GameObject(true, "Deadlock fidelity audit");
var map = root.Components.Create<Deadlock.DeadlockMap>();
map.SpawnHero = "";
map.MapName = name;
map.LoadMap();
var lighting = scene.GetAllComponents<Deadlock.DeadlockMapLighting>().SingleOrDefault();
lighting?.Apply();
var particles = scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().ToArray();
var camps=scene.GetAllComponents<Deadlock.DeadlockEncounters>().SingleOrDefault();
var objectives=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
var props=scene.GetAllComponents<Prop>().Where(p=>p.IsStatic && p.Health==1).ToArray();
var respawns=scene.GetAllComponents<Deadlock.DeadlockBreakableRespawn>().ToArray();
var practice=new{
    SpawnSlots=camps?.Spots.Count, Camps=camps?.Spots.Select(s=>s.Camp).Distinct().Count(),
    ResolvedSlots=camps?.Spots.Count(s=>s.Anchor.IsValid() && s.Anchor.Active && mount.GetByPath("mount://deadlock/entities/npcs/"+s.Slug+".prefab")!=null),
    Targets=objectives.Length, Vaults=objectives.Count(t=>t.Vault && t.GetComponent<Deadlock.DeadlockHideoutButton>()==null), Linked=objectives.Count(t=>t.BlockingBrush.IsValid()),
    Defences=objectives.Count(t=>t.DefendsArea), Buttons=scene.GetAllComponents<Deadlock.DeadlockHideoutButton>().Select(b=>new{b.GameObject.Name,b.Active,collides=b.GetComponent<Collider>()!=null,gift=b.Present.IsValid(),reset=b.Practice.IsValid()}).ToArray(),
    TargetModels=objectives.Count(t=>t.Body?.Model is {IsError:false} && t.Hull.IsValid() && t.GameObject.Enabled),
    Roles=objectives.GroupBy(t=>t.GetComponent<Deadlock.DeadlockEntity>()?.Classname??"missing").Select(g=>new {role=g.Key,count=g.Count()}).ToArray(),
    Props=props.Length, Respawns=respawns.Length, Timed=respawns.Count(r=>r.Delay==4 && r.GetComponentInChildren<Prop>(true)!=null),
    Pieces=props.Count(p=>p.Model?.GetData<Sandbox.ModelEditor.Nodes.ModelBreakPiece[]>()?.Length>0)
};
var fogControllers = scene.GetAllComponents<VolumetricFogController>().ToArray();
var fogEffect = scene.GetAllComponents<Deadlock.DeadlockVolumetricFog>().SingleOrDefault();
var cameraProbe = new GameObject(true, "Fidelity camera");
var camera = cameraProbe.Components.Create<CameraComponent>();
camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
camera.EnablePostProcessing = true;
camera.PostProcessAnchor = cameraProbe;
var bindings = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var dimmerUpdate = typeof(Deadlock.DeadlockMapLighting).GetMethod("UpdateLightDimmers", bindings);
var rows = typeof(Deadlock.DeadlockMapLighting).GetField("_lightRows", bindings)?.GetValue(lighting) as System.Collections.Generic.List<Deadlock.DeadlockBarnLight>;
object ProbeDimmers(float time)
{
    dimmerUpdate?.Invoke(lighting, new object[] { time });
    return lighting?.LightDimmers.Select(dimmer => new
    {
        Keys = dimmer.Points.Length, Sample = dimmer.Sample(time),
        Native = dimmer.LightObject.Components.Get<Light>()?.LightColor.r,
        NativeExpected = dimmer.NativeColor.r * dimmer.Sample(time),
        GpuRow = rows?[dimmer.FirstFace].Color.x,
        GpuExpected = lighting.Lights[dimmer.FirstFace].Color.x * dimmer.Sample(time)
    }).ToArray();
}
var dimmerStart = ProbeDimmers(0);
var dimmerNext = ProbeDimmers(.4f);
var sceneCamera = typeof(CameraComponent).GetProperty("SceneCamera", bindings)?.GetValue(camera) as SceneCamera;
var cameraCopy = typeof(CameraComponent).GetMethod("CopyPostProcessing", bindings);
if (sceneCamera is not null && cameraCopy is not null)
{
    var cameraArgs = cameraCopy.GetParameters().Length == 1 ? new object[] { sceneCamera } : new object[] { sceneCamera, true };
    cameraCopy.Invoke(camera, cameraArgs);
}
var drawnFog = sceneCamera?.VolumetricFog;
var audioFiles = mount.GetAll(Sandbox.Mounting.ResourceType.Sound).ToArray();
const string samplePath = "mount://deadlock/sounds/ambience/beds/ambience_bed_blue.vsnd";
var audioFile = SoundFile.Load(samplePath);
if (audioFile is { IsLoaded: false })
    await audioFile.LoadAsync();
var audio = scene.GetAllComponents<Deadlock.DeadlockMapAudio>().SingleOrDefault();
var firstRoom = audio?.Sources.FirstOrDefault(x => x.Box && x.Anchor.IsValid());
var tree = audio?.Sources.FirstOrDefault(x => x.RandomLayers.Any(layer => layer.Tracks.Any(path => path.Contains("ambience_random_tree_creak_"))));
var listener = cameraProbe.Components.Create<AudioListener>();
if ((tree ?? firstRoom) is { } room)
{
    cameraProbe.WorldPosition = room.Anchor.WorldTransform.PointToWorld((room.Min + room.Max) * .5f);
    typeof(Deadlock.DeadlockMapAudio).GetMethod("OnUpdate", bindings)?.Invoke(audio, Array.Empty<object>());
}
var playingAtEmitter = audio?.PlayingCount;
var randomAtEmitter = audio?.PlayingRandomLayers;
var silentZone = audio?.Sources.FirstOrDefault(x => x.AmbientZone && x.Tracks.Length == 0 && x.RandomLayers.Length == 0 && x.Anchor.IsValid());
int? bedsAtSilentZone = null;
if (silentZone is not null)
{
    cameraProbe.WorldPosition = silentZone.Anchor.WorldPosition;
    typeof(Deadlock.DeadlockMapAudio).GetField("_timeUntilUpdate", bindings).SetValue(audio, 0f);
    typeof(Deadlock.DeadlockMapAudio).GetMethod("OnUpdate", bindings).Invoke(audio, Array.Empty<object>());
    var bedMap = typeof(Deadlock.DeadlockMapAudio).GetField("_playing", bindings).GetValue(audio)
        as System.Collections.Generic.Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>;
    bedsAtSilentZone = bedMap.Keys.Count(x => x.AmbientZone);
}
var meterEffect = scene.GetAllComponents<Deadlock.DeadlockPostProcess>().FirstOrDefault(x=>x.AdaptiveExposureMinimum<x.AdaptiveExposureMaximum);
object meterCheck = null;
if (meterEffect is not null)
{
    var volume = meterEffect.Components.Get<PostProcessVolume>();
    var box = volume.SceneVolume.Box;
    var pp = scene.GetSystem<PostProcessSystem>();
    var updateCamera = typeof(PostProcessSystem).GetMethod("UpdateCamera", bindings);
    cameraProbe.WorldPosition = meterEffect.WorldTransform.PointToWorld(box.Center);
    updateCamera?.Invoke(pp, new object[] { camera });
    var meter = camera.AutoExposure;
    var probe = cameraProbe.WorldPosition;
    var weight = typeof(PostProcessVolume).GetMethod("GetWeight", bindings)?.Invoke(volume, new object[] { probe });
    var cameraPosition = typeof(CameraComponent).GetProperty("PostProcessPosition", bindings)?.GetValue(camera);
    var testVolume = typeof(PostProcessVolume).GetMethods(bindings).FirstOrDefault(x => x.Name.EndsWith(".Test") && x.GetParameters().Length == 1);
    var overlaps = scene.GetAllComponents<PostProcessVolume>().Where(x => testVolume?.Invoke(x, new object[] { probe }) is true)
        .Select(x => new { x.GameObject.Name, x.Priority, Weight = x.GetWeight(probe) }).ToArray();
    object SnapshotNativeMeter()
    {
        if (sceneCamera is null || cameraCopy is null) return null;
        cameraCopy.Invoke(camera, cameraCopy.GetParameters().Length == 1 ? new object[] { sceneCamera } : new object[] { sceneCamera, true });
        var native = typeof(SceneCamera).GetProperty("Tonemap", bindings)?.GetValue(sceneCamera);
        object Read(string name) => native?.GetType().GetProperty(name, bindings)?.GetValue(native);
        return new { Enabled = Read("Enabled"), Minimum = Read("MinExposure"), Maximum = Read("MaxExposure"), Rate = Read("Rate") };
    }
    var inside = new { meter.Enabled, meter.MinimumExposure, meter.MaximumExposure, meter.Rate, Weight = weight, Probe = probe.ToString(), Bounds = box.ToString(), Overlaps = overlaps, Native = SnapshotNativeMeter() };
    cameraProbe.WorldPosition = new Vector3(50000, 50000, 50000);
    updateCamera?.Invoke(pp, new object[] { camera });
    meterCheck = new { inside, OutsideEnabled = camera.AutoExposure.Enabled, OutsideNative = SnapshotNativeMeter(), AuthoredMinimum = meterEffect.AdaptiveExposureMinimum, AuthoredMaximum = meterEffect.AdaptiveExposureMaximum };
}
var result = new
{
    Ready = true, Map = map.MapName, ElapsedMs = timer.ElapsedMilliseconds, Practice = practice,
    Bloom = scene.GetAllComponents<Deadlock.DeadlockPostProcess>().Select(p=>new {p.BloomStrength,p.BloomThreshold,p.BloomEffectsScale,p.Exposure}).Distinct().ToArray(),
    Version = mount.GetType().Assembly.GetName().Version?.ToString(),
    SceneRoots = root.Children.Count(),
    LightingTextures = lighting?.Textures.Count,
    ProbeVolumes = lighting?.ProbeVolumes.Count,
    ReflectionVolumes = lighting?.Volumes.Count,
    DimmerStart = dimmerStart, DimmerNext = dimmerNext,
    FogControllers = fogControllers.Length,
    AuthoredFog = fogEffect is null ? null : new { fogEffect.DrawDistance, fogEffect.FadeInStart, fogEffect.FadeInEnd, fogEffect.IndirectStrength },
    CameraFog = drawnFog is null ? null : new { drawnFog.DrawDistance, drawnFog.FadeInStart, drawnFog.FadeInEnd, drawnFog.IndirectStrength },
    BakedFog = fogControllers.Count(x => x.BakedFogTexture?.IsValid == true),
    CameraBakedFog = drawnFog?.BakedIndirectTexture?.IsValid == true,
    FogVolumes = scene.GetAllComponents<VolumetricFogVolume>().Count(),
    SkyFog = scene.GetAllComponents<CubemapFog>().Select(fog => new { Path = fog.Sky?.ResourcePath, Texture = fog.Sky?.GetTexture("g_tSkyTexture")?.IsValid }).ToArray(),
    Curves = audio?.Sources.Count(source => source.FalloffDb.Length > 1),
    MountedSounds = audioFiles.Length,
    SampleAudio = new { Path = samplePath, Playable = audioFile?.IsValidForPlayback == true, Duration = audioFile?.IsLoaded == true ? audioFile.Duration : (float?)null },
    AudioSources = audio?.Sources.Count,
    RoomSources = audio?.Sources.Count(x => x.Box),
    PlaybackHandles = playingAtEmitter,
    RandomPlaybackHandles = randomAtEmitter,
    BedsAtSilentZone = bedsAtSilentZone,
    TreeLayerSizes = tree?.RandomLayers.Select(x => x.Tracks.Length).ToArray(),
    Meter = meterCheck,
    TreeGains = tree?.RandomLayers.Select(x => new { x.GainMinDb, x.GainMaxDb }).ToArray(),
    CandleVariation = audio?.Sources.Count(x=> MathF.Abs(x.PitchMin - .95f)<.001f && MathF.Abs(x.PitchMax - 1.05f)<.001f),
    SilentZones = audio?.Sources.Count(x => x.AmbientZone && x.Tracks.Length == 0 && x.RandomLayers.Length == 0),
    Particles = particles.Length,
    StartActive = particles.Count(x => x.StartActive),
    AuthoredControlPoints = particles.Count(x => x.ControlPointValues.Count > 0)
};
map.UnloadMap();
cameraProbe.DestroyImmediate();
root.DestroyImmediate();
return new { Result = result, AudioDestroyedOnUnload = audio is not null && !audio.IsValid() };

}
var mounted = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mounted?.IsMounted != true || Editor.SceneEditorSession.Active?.Scene is not { } testScene)
    return new { Ready = false };
object CheckProp(string path)
{
    using var scope = testScene.Push();
    var model = Model.Load("mount://deadlock/models/" + path + ".vmdl");
    if (model is null || model.IsError) return new { path, Ready = false };
    var prop = new GameObject(true, "seasonal audit");
    var renderer = prop.Components.Create<ModelRenderer>();
    renderer.Model = model;
    var ready = renderer.Model == model && model.MeshCount > 0;
    prop.DestroyImmediate();
    return new { path, Ready = ready, model.MeshCount };
}
return new {
    Props = new[] { "props_gameplay/item_container_breakable/xmas_giftbox", "props_gameplay/shop/shop_xmas_01", "props_vehicles/car_01" }.Select(CheckProp).ToArray(),
    Rocks = CheckEffect(testScene, "particles/npc/patron_sapphire/patron_sapphire_rocks.vpcf"),
    Winter = CheckEffect(testScene, "particles/hideout/hideout_winter_treetopper_model.vpcf"),
    Steam = CheckEffect(testScene, "particles/environment/street_steam_02.vpcf"),
    Crows = CheckEffect(testScene, "particles/environment/crows_circling_tower.vpcf"),
    Book = CheckEffect(testScene, "particles/hideout/learn_floating_book_model.vpcf"),
    Fortune = CheckEffect(testScene, "particles/hideout/findingmatch_old_woman.vpcf"),
    Hideout = await CheckMap("dl_hideout"), Midtown = await CheckMap("dl_midtown")
};

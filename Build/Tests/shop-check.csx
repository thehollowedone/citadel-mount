var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var map = new GameObject( true, "Shop audio" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    var trigger = scene.GetAllComponents<Deadlock.DeadlockMapTrigger>().Single( x => x.IsShop );
    var audio = trigger.ShopAudio;
    if ( !audio.IsValid() ) return new { Ready = false, error = "Missing Hideout shop audio" };
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    SoundHandle Handle( string field ) => (SoundHandle)audio.GetType().GetField( field, flags ).GetValue( audio );
    var lines = audio.Calls.Concat( audio.Departures ).ToArray();
    var paths = lines.SelectMany( x => x.Tracks ).Distinct().ToArray();
    bool Bank(string category,string bank)=>audio.Purchases.TryGetValue(category,out var choices) &&
        choices.Length==15 && choices.All(s=>s.Tracks.Length==1 &&
            s.Tracks[0].StartsWith("mount://deadlock/sounds/vo/shopkeeper/shopkeeper_hotdog_seasonal_buy_"+bank+"_"));
    bool context=Bank("Weapon","gun") && Bank("Spirit","tech") && Bank("Vitality","armor");
    var metadata = audio.Calls.Length == 11 && audio.Departures.Length == 6 && paths.Length == 17 &&
        paths.All( p => p.StartsWith( "mount://deadlock/sounds/vo/shopkeeper/" ) && SoundFile.Load( p ) is { IsValid: true } ) &&
        lines.All( s => !s.Spatial && MathF.Abs( s.Volume - 0.316228f ) < 0.001f ) &&
        audio.Source == null &&
        audio.AudioOffset.Distance( new Vector3( -0.25f, 22, 50 ) ) < 0.01f;
    void Tick() { for ( var i = 0; i < 6; ++i ) scene.GameTick( 1f / 60 ); }
    Tick();
    bool gated = !audio.TryGreet() && !audio.IsPlaying;
    var visitor = new GameObject( false, "Visitor" );
    visitor.Tags.Add( "player" );
    visitor.WorldPosition = trigger.WorldTransform.PointToWorld( trigger.Volume.LocalBounds.Center );
    visitor.Components.Create<BoxCollider>().Scale = new Vector3( 18, 18, 36 );
    visitor.Components.Create<Rigidbody>().Gravity = false;
    visitor.Enabled = true;
    Tick();
    var loop = Handle( "current" );
    var anchor = new GameObject(false,"Runtime shop receiver");
    var receiver = anchor.Components.Create<Deadlock.DeadlockEntity>();
    receiver.TargetName = "wrong";
    var fx = anchor.Components.Create<Deadlock.DeadlockParticleEffect>();
    fx.StartActive = false;
    fx.Loop = true;
    fx.Particle = Deadlock.DeadlockParticleSystem.Load("particles/environment/breakable_item_drop.vpcf");
    anchor.Enabled = true;
    bool paired = trigger.ShopEffectTarget=="[PR#]shop_ambient_fx" && !trigger.BindShopEffect(receiver);
    receiver.TargetName = trigger.ShopEffectTarget;
    paired &= trigger.BindShopEffect(receiver);
    fx.StopEmission();
    Tick();
    bool cancelled = !fx.IsPlaying;
    fx.Play();
    Tick();
    bool started = fx.IsPlaying;
    var sim=(Deadlock.Particles.ParticleSystemSimulation)fx.GetType().GetField("simulation",flags).GetValue(fx);
    var burst=sim.Children.Single(c=>(bool)c.GetType().GetField("isEndCapChild",flags).GetValue(c));
    var before=burst.Particles.Count;
    bool silent = trigger.Inside && !audio.IsPlaying && !audio.Speaking && loop == null;
    var setMenu=audio.GetType().GetMethod("SetMenu",flags);
    setMenu.Invoke(audio,new object[]{true});
    bool menuAudio=audio.IsPlaying && Handle("cue") is { IsPlaying:true } &&
        audio.Cues.Count==19 && audio.Cues.Values.All(c=>!c.Spatial && c.Tracks.Length>0);
    setMenu.Invoke(audio,new object[]{false});
    menuAudio &= !audio.IsPlaying && Handle("cue") is { IsPlaying:true };
    metadata &= menuAudio && context;
    bool greeting = audio.TryGreet() && audio.Speaking;
    var line = Handle( "voice" );
    bool scheduled = typeof(Sandbox.Internal.IUpdateSubscriber).IsAssignableFrom(audio.GetType());
    bool guarded = scheduled && greeting && !audio.TryGreet() && line == Handle( "voice" ) && loop == Handle( "current" );
    line?.Stop();
    for ( int i = 0; i < 12 && audio.Speaking; ++i ) await System.Threading.Tasks.Task.Delay( 50 );
    visitor.DestroyImmediate();
    Tick();
    var emitted=burst.Particles.Count;
    bool endcap = fx.IsPlaying && before==0 && emitted==1;
    var bye = Handle( "voice" );
    bool left = !trigger.Inside && !audio.IsPlaying && !audio.TryGreet() && audio.Speaking && bye != line;
    audio.Enabled = false;
    var handles = new[] { line, bye };
    for ( int i = 0; i < 20 && handles.Any( h => h is { IsPlaying: true, IsStopped: false } ); ++i )
        await System.Threading.Tasks.Task.Delay( 100 );
    bool cleaned = !audio.Speaking && !audio.IsPlaying && !audio.TryGreet() &&
        handles.All( h => h != null && (!h.IsPlaying || h.IsStopped) );
    for(int i=0;i<60 && fx.IsPlaying;i++) Tick();
    bool drained = !fx.IsPlaying;
    fx.Play();
    Tick();
    bool replay = fx.IsPlaying;
    return new { Ready = true, Passed = paired && cancelled && started && endcap && drained && replay && metadata && gated && silent && greeting && guarded && left && cleaned,
        paired,cancelled,started,endcap,before,emitted,drained,replay,
        metadata, context, calls = audio.Calls.Length, departures = audio.Departures.Length, gated, silent, greeting, guarded, left, cleaned };
}
finally { scene.Destroy(); }

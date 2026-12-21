var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var observer = new GameObject( true, "Bell observer" );
    observer.Components.Create<CameraComponent>();
    observer.Components.Create<AudioListener>();
    var map = new GameObject( true, "Bell check" ).Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_midtown";
    map.SpawnHero = "";
    map.LoadMap();
    void Tick() { for ( int i = 0; i < 6; ++i ) scene.GameTick( 1f / 60 ); }
    var bell = scene.GetAllComponents<Deadlock.DeadlockTowerBell>().SingleOrDefault();
    if ( !bell.IsValid() ) return new { Ready = false, error = "No tower bell" };
    observer.WorldPosition = bell.WorldPosition + Vector3.Right * 100;
    Tick();
    int props = bell.Breakables.Length, vaults = bell.Vaults.Length;
    if ( props != 6 || vaults != 3 ) return new { Ready = false, props, vaults };
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    SoundHandle Voice() => (SoundHandle)bell.GetType().GetField( "voice", flags ).GetValue( bell );
    var delay = bell.GetType().GetField( "remaining", flags );
    var hit = new DamageInfo { Attacker = map.GameObject, Damage = 2 };
    bool silent = !bell.Playing;
    ((Component.IDamageable)bell.Breakables[0]).OnDamage( hit );
    Tick();
    var first = Voice();
    bool broken = bell.Playing && first.Position.Distance( bell.WorldPosition ) < 0.1f;
    bool swung = bell.Renderer.IsValid() && bell.Renderer.Sequence.Name == "chinatown_bell_large_01_swing" &&
        !bell.Renderer.Sequence.Looping;
    ((Component.IDamageable)bell.Vaults[0]).OnDamage( hit );
    bool rejected = bell.Vaults.All( v => v.Sacrifice.IsValid() && v.DamageTaken == 0 );
    // Exercise the bell listener independently of the live player health and melee transaction.
    var counter = typeof(Deadlock.DeadlockPracticeTarget).GetProperty( "DamageTaken" );
    counter.SetValue( bell.Vaults[0], 2f );
    Tick();
    float seconds = (float)delay.GetValue( bell );
    bool gated = seconds > 29 && seconds < 30 && first == Voice() && bell.Vaults[0].DamageTaken == 2;
    // Advance only the bell timer, leaving the rest of the map in its initial state.
    delay.SetValue( bell, 0f );
    Tick();
    bool quiet = first == Voice() && (float)delay.GetValue( bell ) <= 0;
    counter.SetValue( bell.Vaults[1], 2f );
    Tick();
    var second = Voice();
    var observed = (float[])bell.GetType().GetField( "lastDamage", flags ).GetValue( bell );
    float[] hits = bell.Vaults.Select( v => v.DamageTaken ).ToArray();
    float renewed = (float)delay.GetValue( bell );
    bool vault = bell.Playing && second != first && hits[1] == 2 && renewed > 29;
    bell.Enabled = false;
    delay.SetValue( bell, 0f );
    ((Component.IDamageable)bell.Breakables[1]).OnDamage( hit );
    Tick();
    bool clean = !bell.Playing && (float)delay.GetValue( bell ) == 0;
    var shops = scene.GetAllComponents<Deadlock.DeadlockDealer>().ToArray();
    bool Closed(Deadlock.DeadlockDealer d) => d.Shutter.Enabled && d.ClosedSign.Enabled && !d.Items.Enabled && !d.Glow.Enabled;
    bool placed = shops.Length == 4 && shops.All(d => Closed(d) && d.Items.Children.Count() == 2 &&
        d.ClosedSign.Children.Count() == 3 && d.Items.Children.Concat(d.ClosedSign.Children).All(p =>
            p.WorldPosition.Distance(d.WorldPosition) < 190 && p.WorldPosition.Length > 2000));
    bool isolated = false;
    if (placed)
    {
        var d = shops[0];
        d.OnItemLimitChanged();
        d.OnItemLimitChanged();
        Tick();
        isolated = d.Items.Enabled && d.Glow.Enabled && !d.Shutter.Enabled && !d.ClosedSign.Enabled &&
            d.Items.Children.Count() == 2 && shops.Skip(1).All(Closed);
    }
    var cabinet = scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().First( x => x.Sacrifice.IsValid() && x.Active && x.Hull.Active );
    var machine = cabinet.Sacrifice;
    var materials = Enumerable.Range(0,cabinet.Body.Materials.Count).Select(i=>new {
        name=cabinet.Body.Materials.GetOriginal(i)?.Name,path=cabinet.Body.Materials.GetOriginal(i)?.ResourcePath,
        current=cabinet.Body.Materials.GetOverride(i)?.Name,
        shader=cabinet.Body.Materials.GetOriginal(i)?.Shader?.ResourcePath,
        blur=cabinet.Body.Materials.GetOriginal(i)?.GetVector4("g_flGlassBlur").x,
        refract=cabinet.Body.Materials.GetOriginal(i)?.GetVector4("g_flGlassRefract").x }).ToArray();
    var litSlots = Enumerable.Range(0,materials.Length).Where(i=>materials[i].name?.Contains("sinners_sacrifice_bulbs")==true).ToArray();
    bool Lit()=>litSlots.Length==2 && litSlots.All(i=>cabinet.Body.Materials.GetOverride(i)!=null);
    bool Effect(string path)=>cabinet.GameObject.GetComponentsInChildren<Deadlock.DeadlockParticleEffect>(true)
        .Any(f=>f.GameObject.Name=="Vault feedback" && f.Particle?.Definition!=null && f.Particle==Deadlock.DeadlockParticleSystem.Load(path));
    var sounds=machine.Sounds.Select(x=>x.Tracks?.Length??0).ToArray();
    // Inspect the original placement before the melee fixture relocates it. Keep
    // camera and exposure fixed through the jackpot window and reset.
    var lens=observer.GetComponent<CameraComponent>();
    var display=cabinet.Body.WorldTransform.PointToWorld(cabinet.Body.Model.Bounds.Center);
    var axis=cabinet.Body.WorldRotation.Forward;
    float distanceToPanel=cabinet.Body.Model.Bounds.Size.z*cabinet.Body.WorldScale.z*1.12f;
    observer.WorldPosition=display+axis*distanceToPanel;
    observer.WorldRotation=Rotation.LookAt(-axis);
    lens.FieldOfView=56;
    lens.EnablePostProcessing=false;
    using var photo=new Sandbox.Bitmap(512,512);
    var strips=new List<float[]>();
    var contrast=new Dictionary<string,float[]>();
    async Task<float[]> Panel(string stage)
    {
        for(int i=0;i<6;i++){scene.GameTick(1f/60);if(cabinet.Body.SceneObject is SceneModel skinModel)skinModel.Update(0);lens.RenderToBitmap(photo,false);await Task.Delay(70);}
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,"cabinet-"+stage+".png"),photo.ToPng());
        var pixels=new List<float>();
        for(int y=329;y<349;y++)for(int x=229;x<283;x++)
        {
            var p=photo.GetPixel(x,y);
            pixels.Add(p.r*.2126f+p.g*.7152f+p.b*.0722f);
        }
        strips.Add(pixels.ToArray());
        var values=new List<float>();
        var edges=new List<float>();
        for(int y=33;y<79;y++)for(int x=152;x<360;x++)
        {
            var p=photo.GetPixel(x,y);
            // The moving red sign can pass behind a lamp. Compare both sides
            // in RGB so an equally bright red background doesn't hide a dark shell.
            float Difference(int dx)
            {
                var q=photo.GetPixel(x+dx,y);
                return Math.Max(Math.Abs(p.r-q.r),Math.Max(Math.Abs(p.g-q.g),Math.Abs(p.b-q.b)));
            }
            edges.Add(Math.Max(Difference(-10),Difference(10)));
            values.Add(p.r*.2126f+p.g*.7152f+p.b*.0722f);
        }
        contrast[stage]=edges.ToArray();
        return values.ToArray();
    }
    for(int i=0;i<16;i++)scene.GameTick(1f/60);
    var home=await Panel("home");
    var souls=(Deadlock.Particles.ParticleSystemSimulation)machine.GetType().GetField("orbs",flags).GetValue(machine);
    int renderedSouls=souls?.Particles.Count??0;
    void SetWindow(int hits,float left)
    {
        machine.GetType().GetProperty("Hits").SetValue(machine,hits);
        // The clock is a span pinned to this peer's own reading, not an absolute deadline.
        machine.GetType().GetProperty("ClockSpan").SetValue(machine,left);
        machine.GetType().GetField("armedAt",flags).SetValue(machine,Time.Now);
    }
    float[] bright,dim;
    float phase=.01f;
    using(var setup=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-100,()=>SetWindow(7,phase),"Cabinet test","Capture window"))
    {
        // Each strip sweeps (3+index) whole turns across the spin, so remainings 0.12 apart shift every strip
        // 0.36-0.60 cycles through the band; 0.30 apart lands near whole turns on strips a and b and reads as a
        // frozen reel.
        phase=machine.Window+(machine.Duration-machine.Window)*.67f;
        await Panel("spin");
        phase=machine.Window+(machine.Duration-machine.Window)*.55f;
        await Panel("slow");
        phase=.01f;
        bright=await Panel("lit");
        phase=.5f/machine.LightRate;
        dim=await Panel("dim");
    }
    SetWindow(0,0);
    // The shell's lamps fade with the window and the blurred sign behind the cabinet travels across it, so one
    // frame can land with the sign over a lamp strip: settle the lamps and take the clearest of three frames.
    for(int i=0;i<8;i++)Tick();
    var reset=await Panel("reset");
    var resetEdges=(float[])contrast["reset"].Clone();
    for(int i=0;i<2;i++)
    {
        Tick();
        await Panel("reset");
        for(int p=0;p<resetEdges.Length;p++)if(contrast["reset"][p]>resetEdges[p])resetEdges[p]=contrast["reset"][p];
    }
    contrast["reset"]=resetEdges;
    int brighter=Enumerable.Range(0,home.Length).Count(i=>bright[i]-Math.Max(home[i],reset[i])>.1f);
    var lights=new[]{156,181,205,230,256,281,306,331,355}.Select(x=>Enumerable.Range(0,home.Length)
        .Count(i=>Math.Abs(i%208+152-x)<8 && bright[i]-dim[i]>.25f)).ToArray();
    // The capture bitmap clamps at 1.0 and the glass glow pins most of the reel band there, so the scroll
    // shows only in the band's dim rows: rest (reels parked on their original UVs) against mid-spin separates
    // motion from frozen, rest-vs-rest noise measuring zero above .02 and a spinning reel 36-40 pixels at .04.
    var wheels=Enumerable.Range(0,3).Select(w=>Enumerable.Range(0,strips[0].Length)
        .Count(i=>i%54/18==w && Math.Abs(strips[0][i]-strips[1][i])>.04f)).ToArray();
    bool released=Enumerable.Range(0,materials.Length).Where(i=>materials[i].name?.Contains("sinners_sacrifice_wheel_")==true)
        .All(i=>cabinet.Body.Materials.GetOverride(i)?.Name==materials[i].current);
    // Use the lit silhouettes to locate each lamp, then sample the same pixels
    // against the adjacent background during idle and after reset.
    int[] Shell(float[] sample)=>new[]{156,181,205,230,256,281,306,331,355}.Select(x=>Enumerable.Range(0,sample.Length)
        .Count(i=>Math.Abs(i%208+152-x)<7 && bright[i]-dim[i]>.25f &&
            sample[i]>.12f)).ToArray();
    var panel=new{idleShell=Shell(contrast["home"]),resetShell=Shell(contrast["reset"]),released,wheels,lights,machine.LightRate,joints=machine.SoulJoints.Length,renderedSouls,brighter,home=home.Average(),lit=bright.Average(),reset=reset.Average(),
        view=observer.WorldPosition.ToString(),focus=display.ToString(),bounds=cabinet.Body.SceneObject?.Bounds.ToString()};
    var floor = new GameObject( true, "Practice floor" ).Components.Create<BoxCollider>();
    floor.Static = true;
    floor.Scale = new Vector3( 1024, 1024, 32 );
    floor.WorldPosition = Vector3.Up * 23984;
    cabinet.WorldPosition = Vector3.Up * 24000;
    var center = cabinet.WorldTransform.PointToWorld( cabinet.Body.Model.Bounds.Center );
    var actor = new GameObject( false, "Practice payer" );
    actor.WorldPosition = center.WithZ( 24001 ) + Vector3.Forward * 90;
    var hero = actor.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint = false;
    actor.Enabled = true;
    Tick();
    // The cabinet payout excludes the balance the wallet opens with, whatever gold the map allows.
    int opening = scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance( actor );
    Action scheduled = null;
    // The vault measures its span against Time.Now, which the scene reports inside a tick (18.7 s here
    // against the engine's own 0 between ticks), so its clock has to be read in the same tick it runs in.
    float clockLeft = 0;
    using var hook = scene.AddHook( GameObjectSystem.Stage.StartUpdate, -100, () =>
    {
        var action = scheduled;
        scheduled = null;
        action?.Invoke();
        clockLeft = machine.ClockLeft;
    }, "Cabinet test", "Timed practice input" );
    void Frame( Action action )
    {
        scheduled = action;
        scene.GameTick( 1f / 60 );
    }
    void Swing()
    {
        hero.EyeAngles = Rotation.LookAt( center - actor.WorldPosition - Vector3.Up * hero.CameraHeight ).Angles();
        // The regular update releases the button. Use the scene clock for cooldowns and deadlines.
        Frame( () => hero.Simulate( new Deadlock.DeadlockHero.HeroInput { MeleePressed = true }, 1f/60 ) );
    }
    Swing();
    Frame( () => {} );
    bool impact=Effect(machine.HitEffect);
    var paid = hero.MaxHealth - hero.Health;
    var punch = new DamageInfo { Attacker = actor, Damage = 1 };
    punch.Tags.Add( "melee" );
    Frame( () => ((Component.IDamageable)cabinet).OnDamage( punch ) );
    bool charged = paid > 0 && machine.Hits == 1 && hero.MaxHealth - hero.Health <= paid + .01f;
    for ( int i = 0; i < 15; i++ ) Tick();
    var balance = scene.GetSystem<Deadlock.DeadlockSoulLedger>().Balance( actor ) - opening;
    ((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = hero.Health - 1, Attacker = map.GameObject } );
    Frame( () => ((Component.IDamageable)cabinet).OnDamage( punch ) );
    bool safe = hero.Health >= 1 && hero.Health < 2 && machine.Hits == 1 && balance == machine.Reward / 7;
    // Recover normally and finish this same cabinet with the mounted input path.
    ((Component.IDamageable)hero).OnDamage( new DamageInfo { Damage = hero.Health, Attacker = map.GameObject } );
    for ( int i = 0; i < 42; i++ ) Tick();
    var ledger = scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    var shares = new List<int>();
    bool sequence = true;
    for ( int level = 2; level <= 7; level++ )
    {
        Swing();
        if ( machine.Hits != level ) { sequence = false; break; }
        for ( int i = 0; i < 12; i++ ) Tick();
        shares.Add( ledger.Balance( actor ) - opening );
        sequence &= shares.Last() == machine.Reward * level / 7;
    }
    for ( int i = 0; i < 100 && clockLeft > machine.Window * .7f; i++ ) Tick();
    bool window=Lit();
    float timeLeft = clockLeft;
    cabinet.ResetDelay = 1;
    var start = actor.WorldPosition;
    Swing();
    Tick();
    bool jackpot=Lit() && Effect(machine.SuccessEffect);
    bool won = machine.Won && machine.Closed && machine.Hits == 8 && cabinet.Hull.Enabled;
    Frame( () => ((Component.IDamageable)cabinet).OnDamage( punch ) );
    for ( int i = 0; i < 16; i++ ) Tick();
    int total = ledger.Balance( actor ) - opening;
    var distance = start.Distance( actor.WorldPosition );
    bool payout = total == machine.Reward + machine.Reward / 2 && distance < 96 && machine.Hidden &&
        !cabinet.Body.Enabled && !cabinet.Hull.Enabled;
    for ( int i = 0; i < 12; i++ ) Tick();
    bool reopened = !machine.Hidden && !machine.Closed && machine.Hits == 0 && cabinet.Hull.Enabled &&
        cabinet.Body.Enabled && cabinet.DamageTaken == 0 && ledger.Balance( actor ) == opening + total;
    bool cleared=litSlots.All(i=>cabinet.Body.Materials.GetOverride(i)==null) && !Effect(machine.SuccessEffect);
    // 12, not 18: with the sign travelling behind the cabinet the dimmest shell strip measures 15 to 24
    // pixels of lit contrast per shell, and 0 to 3 with the lamps off, so 12 separates the two.
    // 21 cues: the vault's vdata on dl_midtown names twenty-one sound fields, from the seven hit cues through
    // the light click. Every one has to resolve to a playable file.
    bool feedback=panel.idleShell.All(count=>count>=12) && panel.resetShell.All(count=>count>=12) &&
        released && wheels.All(count=>count>=30) && lights.All(count=>count>=18) && renderedSouls==machine.SoulJoints.Length && renderedSouls>0 &&
        window && jackpot && cleared && impact && sounds.Length>=21 && sounds.All(n=>n>0) && machine.Sounds.All(c=>c.Tracks.All(t=>SoundFile.Load(t) is {IsValid:true}));
    var binding = Deadlock.DeadlockHero.HeroInput.MeleeAction;
    var names = Input.GetActions().Select( a => a.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
    bool bound = names.Contains( binding ) && (binding == "Melee" || !names.Contains( "Melee" ));
    return new { Ready = true, Passed = feedback && bound && sequence && won && payout && reopened && charged && safe && placed && isolated && rejected && silent && broken && swung && gated && quiet && vault && clean, materials, sounds, feedback, window, impact, jackpot, cleared, rejected, binding, bound,
        sequence, shares, timeLeft, won, payout, total, reopened, distance, hero.Health, machine.DestroyDelay, panel,
        charged, safe, paid, balance, opening, cabinetHits = machine.Hits, machine.Reward,
        placed, isolated, shops = shops.Length,
        props, vaults, silent, broken, swung, gated, seconds, quiet, vault, clean, observed, hits, renewed, Networking.IsHost };
}
finally { scene.Destroy(); }

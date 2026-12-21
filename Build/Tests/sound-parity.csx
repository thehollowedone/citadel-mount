var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var rows = new List<object>();
var passed = true;
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
foreach ( var name in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var map = new GameObject( true, "Sound check" ).Components.Create<Deadlock.DeadlockMap>();
        map.SpawnHero = "";
        map.MapName = name;
        map.LoadMap();

        var hideout = name == "dl_hideout";
        var audio = scene.GetAllComponents<Deadlock.DeadlockMapAudio>().Single();
        var stems = audio.Sources.Where( s => s.Mix != null ).SelectMany( s => s.Mix.Layers ).ToArray();
        var tracks = stems.SelectMany( layer => layer.Tracks ).ToArray();
        var loaded = tracks.All( path => path.StartsWith( "mount://citadel/" ) && SoundFile.Load( path ) is { IsValid: true } );
        var layers = hideout
            ? stems.Length == 8 && tracks.Any( path => path.EndsWith( "music_hideout_rem_fx_far_70bpm.vsnd" ) )
            : stems.Length == 6 && tracks.All( path => path.EndsWith( "ambience_bed_rooftops.vsnd" ) );
        var shops = scene.GetAllComponents<Deadlock.DeadlockShopAudio>().ToArray();
        var songs = shops.Where( s => s.Source != null ).SelectMany( s => s.Source.Tracks ).Distinct().OrderBy( x => x ).ToArray();
        var music = hideout ? shops.Length == 1 && songs.Length == 0 && shops[0].Source == null
            : shops.Length == 8 && songs.Length == 2 &&
            songs.Any( x => x.EndsWith( "/curio_music.vsnd" ) ) && songs.Any( x => x.EndsWith( "/curio_music_02.vsnd" ) );

        // A cue carries only the fade-in its event authors: Abrams' footstep authors none and the game plays it at
        // full level on its first frame, while the walker's beam loop authors half a second.
        var resolve = (System.Func<string, Deadlock.DeadlockMapAudioSource>)typeof( Deadlock.DeadlockMapAudio )
            .GetField( "ResolveEvent", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic )?.GetValue( null );
        var step = resolve?.Invoke( "Abrams.Footstep" );
        var ramp = resolve?.Invoke( "Ability.Tier2Boss.LaserBeam.Loop" );
        var attack = step is { Tracks.Length: > 0, FadeIn: 0 } && ramp is { Tracks.Length: > 0, FadeIn: .5f };

        // Exercise actual mounted voices in isolation. Changing distance or height should preserve playback phase.
        var source = audio.Sources.First( s => s.Tracks.Any( p => p.EndsWith( hideout
            ? "amb_hideout_fireplace_close_lp.vsnd" : "ambience_bed_winter_yellow.vsnd" ) ) );
        var shape = hideout
            ? source.Mix is { ByHeight: false, Speed: 100 } && source.MinDistance == 1176 && source.FalloffEnd == 1800
            : source.Mix is { ByHeight: true, MinHeight: 900, MaxHeight: 1350 } &&
                source.MinDistance == 500 && source.FalloffEnd == 2500 && source.FalloffDb.Length == 4;
        var probe = new GameObject( true, "Audio probe" ).Components.Create<Deadlock.DeadlockMapAudio>();
        var type = probe.GetType();
        var update = type.GetMethod( "UpdateBed", flags );
        var beds = (Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>)type.GetField( "_playing", flags ).GetValue( probe );
        var mixes = (System.Collections.IDictionary)type.GetField( "_mixes", flags ).GetValue( probe );
        void Step( float distance, float height, float dt ) => update.Invoke( probe,
            new object[] { source, source.Anchor.WorldPosition, 0.25f, distance, height, dt } );
        Step( 0, 0, 0.15f );
        var state = mixes[source];
        var voices = (SoundHandle[])state.GetType().GetField( "Voices" ).GetValue( state );
        var handles = voices.Append( beds[source] ).ToArray();
        var active = probe.PlayingBedLayers == (hideout ? 2 : 1) && probe.PlayingCount == handles.Length;
        var near = handles.Select( h => h.Volume ).ToArray();
        Step( 800, 1500, 0.15f );
        var filtered = (float)state.GetType().GetField( "Value" ).GetValue( state );
        var smooth = filtered > 0 && filtered < (hideout ? 800 : 1);
        Step( 800, 1500, 10 );
        var far = handles.Select( h => h.Volume ).ToArray();
        var follows = far.Last() < near.Last() && far[voices.Length - 1] > near[voices.Length - 1]
            && handles.SequenceEqual( voices.Append( beds[source] ) );
        probe.Enabled = false;
        for ( int n = 0; n < 20 && handles.Any( h => h.IsPlaying && !h.IsStopped ); n++ )
            await System.Threading.Tasks.Task.Delay( 100 );
        var clean = probe.PlayingCount == 0 && mixes.Count == 0 && handles.All( h => !h.IsPlaying || h.IsStopped );
        var fields = audio.Fields;
        bool controls = hideout
            ? fields.Count == 2 && fields.Any( f => f.Name == "hideout_shop" && f.MaxDistance == 500 && f.Stack == "citadel_obb_opvars" ) &&
                fields.Any( f => f.Name == "hideout_rem_room" && f.MusicState == 1 && f.MaxDistance == 0 )
            : fields.Count == 3 && fields.Any( f => f.Name == "base_amber_proximity_fraction" && f.Team == 2 ) &&
                fields.Any( f => f.Name == "base_sapphire_proximity_fraction" && f.Team == 3 ) &&
                fields.Any( f => f.IsDsp && f.Name == "obscured" );
        foreach ( var f in fields )
        {
            var transform = f.Anchor.WorldTransform;
            var mid = (f.Min + f.Max) * .5f;
            var edge = mid.WithX( f.Max.x );
            controls &= f.WeightAt( transform.PointToWorld( mid ) ) == 1 &&
                f.WeightAt( transform.PointToWorld( edge + Vector3.Forward * (f.MaxDistance + 10) ) ) == 0;
            if ( f.MaxDistance > 0 )
                controls &= MathF.Abs( f.WeightAt( transform.PointToWorld( edge + Vector3.Forward * f.MaxDistance * .5f ) ) - .5f ) < .001f;
        }
        var listener = new GameObject( true, "Listener" ).Components.Create<AudioListener>();
        probe.Fields = fields;
        probe.Enabled = true;
        void Sample( Vector3 at )
        {
            listener.WorldPosition = at;
            type.GetField( "_timeUntilUpdate", flags ).SetValue( probe, 0f );
            type.GetMethod( "OnUpdate", flags ).Invoke( probe, null );
        }
        foreach ( var f in fields )
        {
            Sample( f.Anchor.WorldTransform.PointToWorld( (f.Min + f.Max) * .5f ) );
            controls &= f.ListenerWeight == 1;
        }
        var routing = true;
        if ( !hideout && controls )
        {
            var dsp = fields.Single( f => f.IsDsp );
            var steam = audio.Sources.Single( s => s.Tracks.Any( t => t.EndsWith( "modifier_obscured_lp.vsnd" ) ) );
            var inside = dsp.Anchor.WorldPosition;
            var outside = inside + Vector3.Up * 256;
            var test = new Deadlock.DeadlockMapAudioSource { Anchor = new GameObject( true, "Emitter" ),
                Tracks = steam.Tracks, Spatial = true, Radius = 2048, MinDistance = 1024, Volume = .1f };
            probe.Sources.Add( test );
            test.Anchor.WorldPosition = outside;
            Sample( outside );
            var handle = beds[test];
            var original = handle.TargetMixer;
            Sample( inside );
            var wet = handle.TargetMixer;
            routing = !steam.ExclusiveEffect && !steam.InclusiveEffect && wet != null && wet != original && MathF.Abs( handle.Volume - .025f ) < .001f;
            test.Anchor.WorldPosition = inside;
            Sample( inside );
            routing &= handle.TargetMixer == wet && MathF.Abs( handle.Volume - .1f ) < .001f;
            test.InclusiveEffect = false;
            Sample( inside );
            routing &= handle.TargetMixer == original;
            Sample( outside );
            routing &= handle.TargetMixer == wet;
            test.ExclusiveEffect = false;
            Sample( outside );
            routing &= handle.TargetMixer == original && beds[test] == handle;
        }
        probe.Enabled = false;
        var cleared = fields.All( f => f.ListenerWeight == 0 ) && type.GetField( "_obscured", flags ).GetValue( probe ) == null;
        passed &= loaded && layers && music && attack && shape && active && smooth && follows && clean && controls && routing && cleared;
        rows.Add( new { name, loaded, stems = stems.Length, layers, shops = shops.Length, songs, music, attack, shape, active, near, filtered, smooth, far, follows, clean, controls, routing, cleared, count = fields.Count } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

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
        var map = new GameObject( true, "Sound start" ).Components.Create<Deadlock.DeadlockMap>();
        map.SpawnHero = "";
        map.MapName = name;
        map.LoadMap();
        var hideout = name == "dl_hideout";
        var audio = scene.GetAllComponents<Deadlock.DeadlockMapAudio>().Single();
        var sources = audio.Sources.Where( s => !s.AmbientZone && s.Tracks.Length > 0 ).ToArray();
        var starts = sources.Count( s => s.StartMin == 0 && s.StartMax > 0 );
        var unoccluded = sources.Count( s => !s.OcclusionEnabled );
        var padCount = sources.Count( s => s.StartMax == 2 && s.OcclusionEnabled
            && s.Tracks.Any( t => t.EndsWith( "/windpad_lp.vsnd" ) ) );
        var source = sources.Single( s => s.Tracks.Any( p => p.EndsWith( hideout
            ? "amb_hideout_fireplace_close_lp.vsnd" : "ambience_bed_winter_yellow.vsnd" ) ) );
        bool metadata = hideout
            ? starts == 26 && unoccluded == 12 && padCount == 1 && source.StartMax == 180
                && sources.Count( s => s.StartMax == 65 && s.OcclusionEnabled ) == 6
                && sources.Any( s => s.StartMax == 0 && s.Tracks.Any( t => t.EndsWith( "/music_hideout_rem_70bpm.vsnd" ) ) )
            : starts == 30 && unoccluded == 0 && padCount == 17 && source.StartMax == 60;
        var probe = new GameObject( true, "Bed probe" ).Components.Create<Deadlock.DeadlockMapAudio>();
        var type = probe.GetType();
        var step = type.GetMethod( "UpdateBed", flags );
        var beds = (Dictionary<Deadlock.DeadlockMapAudioSource, SoundHandle>)type.GetField( "_playing", flags ).GetValue( probe );
        var mixes = (System.Collections.IDictionary)type.GetField( "_mixes", flags ).GetValue( probe );
        void Play( Deadlock.DeadlockMapAudioSource bed ) => step.Invoke( probe,
            new object[] { bed, bed.Anchor.WorldPosition, 0.1f, 0f, 0f, 0.15f } );

        // Fix the random endpoints in the test scene for reproducible seeks, including a short loop.
        audio.Enabled = false;
        source.StartMin = source.StartMax = 3;
        Play( source );
        var state = mixes[source];
        var layers = (SoundHandle[])state.GetType().GetField( "Voices" ).GetValue( state );
        var voices = layers.Append( beds[source] ).ToList();
        if ( !hideout )
        {
            var shortBed = sources.Single( s => s.Tracks.Any( p => p.EndsWith( "/ambience_bed_shipyard.vsnd" ) ) );
            shortBed.StartMin = shortBed.StartMax = SoundFile.Load( shortBed.Tracks[0] ).Duration + 3;
            Play( shortBed );
            voices.Add( beds[shortBed] );
        }
        for ( int i = 0; i < 20 && voices.Any( voice => voice.Time < 2.8f ); i++ )
            await System.Threading.Tasks.Task.Delay( 50 );
        var positions = voices.Select( v => v.Time ).ToArray();
        var occlusion = voices.Select( v => v.OcclusionEnabled ).ToArray();
        var seek = positions.All( t => t >= 2.8f && t < 6 );
        var flagsOk = occlusion.All( x => x == !hideout );
        source.StartMin = source.StartMax = 9;
        Play( source );
        var stable = beds[source] == voices[layers.Length] && beds[source].Time < 8;
        probe.Enabled = false;
        var zones = audio.Sources.Where( s => s.AmbientZone && s.Tracks.Length > 0 ).ToArray();
        bool continuity = true, recovered = true;
        if ( !hideout )
        {
            var indoor = zones.Where( s => s.Tracks[0].EndsWith( "/ambience_bed_indoors.vsnd" ) ).Take( 2 ).ToArray();
            var silence = audio.Sources.First( s => s.AmbientZone && s.Tracks.Length == 0 && s.RandomLayers.Length == 0 );
            var listener = new GameObject( true, "Zone listener" );
            listener.Components.Create<AudioListener>();
            probe.Sources = [indoor[0], indoor[1], silence];
            probe.Enabled = true;
            void Visit( Deadlock.DeadlockMapAudioSource zone )
            {
                listener.WorldPosition = zone.Anchor.WorldPosition;
                type.GetField( "_timeUntilUpdate", flags ).SetValue( probe, 0f );
                type.GetMethod( "OnUpdate", flags ).Invoke( probe, null );
            }
            Visit( indoor[0] );
            var entered = beds.TryGetValue( indoor[0], out var voice );
            Visit( indoor[1] );
            continuity = entered && beds.Count == 1 && beds.TryGetValue( indoor[1], out var next ) && next == voice && next.IsPlaying;
            // Simulate engine voice eviction without leaving the current soundscape.
            voice?.Stop();
            for ( int i = 0; i < 20 && voice is { IsPlaying: true }; i++ )
                await System.Threading.Tasks.Task.Delay( 25 );
            Visit( indoor[1] );
            recovered = beds.Count == 1 && beds.TryGetValue( indoor[1], out var replacement )
                && replacement != voice && replacement.IsPlaying;
            Visit( silence );
            continuity &= beds.Count == 0 && zones.Length == 187 && zones.All( z => z.StartMax == 70 && z.StartMin == 0 );
            probe.Enabled = false;
        }
        passed &= metadata && seek && flagsOk && stable && continuity && recovered;
        rows.Add( new { name, starts, unoccluded, padCount, metadata, positions, occlusion, seek, flagsOk, stable, zones = zones.Length, continuity, recovered } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

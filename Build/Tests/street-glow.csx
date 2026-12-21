var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Stage = "mount" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var camera = new GameObject( true, "Glow camera" ).Components.Create<CameraComponent>();
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.BackgroundColor = Color.Black;
    camera.EnablePostProcessing = false;
    var wall = new GameObject( true, "Occluder" );
    var slab = wall.Components.Create<ModelRenderer>();
    slab.Model = Model.Cube;
    slab.Tint = Color.Black;
    var size = slab.Model.Bounds.Size;
    wall.WorldScale = new Vector3( 2f / size.x, 256f / size.y, 256f / size.z );

    // Use both authored render passes on the same test quad, with red in front and green behind.
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object Field( object obj, string name ) => obj.GetType().GetField( name, flags ).GetValue( obj );
    RenderAttributes[] Passes( string variant )
    {
        var holder = new GameObject( true, "Street light" );
        var effect = holder.Components.Create<Deadlock.DeadlockParticleEffect>();
        effect.Particle = Deadlock.DeadlockParticleSystem.Load( "particles/environmental/street_light_glow_" + variant + ".vpcf" );
        typeof( Deadlock.DeadlockParticleEffect ).GetMethod( "Create", flags ).Invoke( effect, null );
        var state = ((Deadlock.Particles.ParticleSystemSimulation)Field( effect, "simulation" )).RenderState;
        var renderers = (System.Collections.IList)Field( Field( effect, "renderer" ), "renderers" );
        var result = new RenderAttributes[2];
        foreach ( var renderer in renderers )
        {
            var type = renderer.GetType().BaseType;
            bool hidden = (bool)type.GetProperty( "ReverseZBuffering", flags ).GetValue( renderer );
            type.GetMethod( "SetSharedAttributes", flags ).Invoke( renderer, new object[] {
                state, Deadlock.Particles.ParticleBlendMode.PARTICLE_OUTPUT_BLEND_MODE_ADD, false, true } );
            var attrs = (RenderAttributes)type.GetProperty( "Attributes", flags ).GetValue( renderer );
            attrs.Set( "ColorScale", hidden ? new Vector3( 0, .1f, 0 ) : new Vector3( .1f, 0, 0 ) );
            attrs.Set( "LayerCount", 0 );
            attrs.Set( "DepthBias", 0f );
            result[hidden ? 1 : 0] = attrs;
        }
        holder.DestroyImmediate();
        return result;
    }

    using var image = new Sandbox.Bitmap( 256, 256 );
    var material = Material.FromShader( "shaders/deadlock_particle.shader" );
    Deadlock.Particles.Renderers.DeadlockParticleVertex V( float y, float z ) =>
        new() { Position = new Vector3( 256, y, z ), Color = new Vector4( 1, 1, 1, 1 ) };
    using var vertices = new GpuBuffer<Deadlock.Particles.Renderers.DeadlockParticleVertex>( 6, GpuBuffer.UsageFlags.Vertex, "Glow quad" );
    vertices.SetData( new[] { V(-64,-64), V(-64,64), V(64,64), V(-64,-64), V(64,64), V(64,-64) }.AsSpan() );
    var results = new List<object>();
    var passed = true;
    foreach ( var variant in new[] { "01", "02" } )
    {
        var passes = Passes( variant );
        if ( passes.Any( a => a == null ) ) return new { Ready = false, Stage = "passes", variant };
        var quad = new SceneCustomObject( scene.SceneWorld );
        quad.Flags.IsOpaque = false;
        quad.Flags.IsTranslucent = true;
        quad.Flags.CastShadows = false;
        quad.Bounds = BBox.FromPositionAndSize( new Vector3( 256, 0, 0 ), 160f );
        quad.RenderOverride = _ =>
        {
            if ( Graphics.LayerType != SceneLayerType.Translucent ) return;
            foreach ( var pass in passes ) Graphics.Draw( vertices, material, 0, 6, pass );
        };
        Color Capture( float depthBehindWall )
        {
            wall.WorldPosition = new Vector3( 257 - depthBehindWall, 0, 0 );
            for ( int i = 0; i < 2; i++ )
            {
                scene.GameTick( 1f / 60 );
                camera.RenderToBitmap( image, false );
            }
            return image.GetPixel( 128, 128 );
        }
        var front = Capture( -12 );
        var near = Capture( 4 );
        var middle = Capture( 50 );
        var far = Capture( 120 );
        quad.Delete();
        bool valid = front.r > .2f && front.g < .05f && near.g > .2f && near.r < .05f
            && far.g < .05f && far.r < .05f && middle.r < .05f
            && (variant == "01" ? middle.g > .1f && middle.g < near.g - .03f : middle.g < .05f);
        passed &= valid;
        results.Add( new { variant, valid, front = front.ToString(), near = near.ToString(),
            middle = middle.ToString(), far = far.ToString() } );
    }
    // Render the real ribbon. The depth test above intentionally bypasses
    // its UVs and texture layers, so it cannot detect a tiled beam.
    wall.DestroyImmediate();
    camera.WorldPosition = new Vector3( -950, 0, -305 );
    camera.FieldOfView = 60;
    var beam = new GameObject( true, "Beam profile" ).Components.Create<Deadlock.DeadlockParticleEffect>();
    beam.ControlPointValues.Add( new Deadlock.DeadlockControlPointValue { ControlPoint = 1, Value = new Vector3( 28, 36, 50 ) } );
    beam.Particle = Deadlock.DeadlockParticleSystem.Load( "particles/environmental/street_light_glow_01.vpcf" );
    using var frame = new Sandbox.Bitmap( 512, 512 );
    for ( int i = 0; i < 6; i++ )
    {
        scene.GameTick( 1f / 60 );
        camera.RenderToBitmap( frame, false );
    }
    var simulation = (Deadlock.Particles.ParticleSystemSimulation)Field( beam, "simulation" );
    var nodes = simulation.Particles.Current.ToArray().Select( p => p.ScratchFloat0 ).ToArray();
    var renderPasses = (System.Collections.IList)Field( Field( beam, "renderer" ), "renderers" );
    var coordinates = new List<float[]>();
    foreach ( var pass in renderPasses )
    {
        var type = pass.GetType();
        var settings = ((float Scroll, float Offset, float Inverse))type.GetMethod( "ResolveTextureV", flags )
            .Invoke( pass, new object[]{ simulation.RenderState } );
        var map = type.GetMethod( "MapV", flags );
        var uv = nodes.Select( n => (float)map.Invoke( pass, new object[]{ n, settings.Inverse, settings.Offset } ) ).ToArray();
        coordinates.Add( uv );
        passed &= uv.Length == 3 && Math.Abs( uv[0] ) < .001f && Math.Abs( uv[1] - .5f ) < .001f && Math.Abs( uv[2] - 1 ) < .001f;
    }
    // A single smooth envelope has total variation near twice its peak.
    // Repeated bright/dark bands drive that ratio up even with a faint tint.
    float peak = 0, variation = 0, previous = 0;
    for ( int y = 0; y < frame.Height; y++ )
    {
        float value = 0;
        for ( int x = 248; x < 264; x++ ) value += frame.GetPixel( x, y ).b / 16f;
        variation += Math.Abs( value - previous );
        peak = Math.Max( peak, value );
        previous = value;
    }
    passed &= coordinates.Count == 2 && peak > .005f && variation < 6 * peak;
    return new { Ready = true, Passed = passed, results, nodes, coordinates, peak, variation };
}
finally { scene.Destroy(); }

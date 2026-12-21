var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Stage = "mount" };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var camera = new GameObject( true, "Opacity camera" ).Components.Create<CameraComponent>();
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.BackgroundColor = Color.Black;
    camera.EnablePostProcessing = false;
    using var image = new Sandbox.Bitmap( 128, 128 );
    using var gray = Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[]{ 128, 128, 128, 255 } ).Finish();
    using var mask = Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[]{ 170, 170, 170, 80 } ).Finish();
    var material = Material.FromShader( "shaders/deadlock_particle.shader" );
    Deadlock.Particles.Renderers.DeadlockParticleVertex V( float y, float z ) =>
        new() { Position = new Vector3( 256, y, z ), Color = new Vector4( 1, 1, 1, 1 ) };
    using var vertices = new GpuBuffer<Deadlock.Particles.Renderers.DeadlockParticleVertex>( 6, GpuBuffer.UsageFlags.Vertex, "Opacity quad" );
    vertices.SetData( new[] { V(-64,-64), V(-64,64), V(64,64), V(-64,-64), V(64,64), V(64,-64) }.AsSpan() );

    // Over black, a mask should match scaling the unmasked gray by its coverage before output conversion.
    float Capture( int channel, float scale = 1 )
    {
        var attrs = new RenderAttributes();
        attrs.Set( "SelfIllumAmount", scale );
        attrs.Set( "DiffuseAmount", 0f );
        attrs.Set( "LayerCount", channel == 0 ? 1 : 2 );
        attrs.Set( "Layer1Settings", new Vector4( channel, 0, 1, 0 ) );
        var quad = new SceneCustomObject( scene.SceneWorld );
        quad.Flags.IsOpaque = false;
        quad.Flags.IsTranslucent = true;
        quad.Flags.CastShadows = false;
        quad.Bounds = BBox.FromPositionAndSize( new Vector3( 256, 0, 0 ), 160f );
        quad.RenderOverride = _ =>
        {
            if ( Graphics.LayerType != SceneLayerType.Translucent ) return;
            attrs.Set( "Layer0Texture", gray.Index );
            attrs.Set( "Layer1Texture", mask.Index );
            Graphics.Draw( vertices, material, 0, 6, attrs );
        };
        for ( int i = 0; i < 2; i++ )
        {
            scene.GameTick( 1f / 60 );
            camera.RenderToBitmap( image, false );
        }
        quad.Delete();
        return image.GetPixel( 64, 64 ).r;
    }
    var full = Capture( 0 );
    var alpha = Capture( 2 ); // MIX_A
    var luminance = Capture( 7 ); // MIX_A_RGBALPHA, used by Midtown fog and street steam
    var alphaRef = Capture( 0, 80f / 255 );
    var luminanceRef = Capture( 0, 170f / 255 );
    var passed = alphaRef > .05f && luminanceRef > alphaRef + .05f && full > luminanceRef + .05f
        && MathF.Abs( alpha - alphaRef ) < .02f && MathF.Abs( luminance - luminanceRef ) < .02f;
    return new { Ready = true, Passed = passed, full, alpha, alphaRef, luminance, luminanceRef };
}
finally { scene.Destroy(); }

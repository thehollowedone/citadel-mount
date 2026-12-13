var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var camera = new GameObject( true, "Smoke sample" ).Components.Create<CameraComponent>();
    camera.FieldOfView = 45;
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.BackgroundColor = Color.Black;
    camera.EnablePostProcessing = false;
    var body = new GameObject( true, "Card" ).Components.Create<ModelRenderer>();
    body.Model = Model.Load( "mount://deadlock/models/hideout/chimney_smoke_card_a.vmdl" );
    using var image = new Sandbox.Bitmap( 192, 192 );
    using var black = Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { 0,0,0,255 } ).Finish();
    using var white = Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { 255,255,255,255 } ).Finish();
    async System.Threading.Tasks.Task<double> Draw( Material mat )
    {
        body.MaterialOverride = mat;
        // Flush the previous override before sampling a newly submitted material.
        scene.GameTick( 1f / 60 );
        camera.RenderToBitmap( image, false );
        await System.Threading.Tasks.Task.Delay( 50 );
        scene.GameTick( 1f / 60 );
        camera.RenderToBitmap( image, false );
        double energy = 0;
        for ( int y = 0; y < image.Height; y++ )
            for ( int x = 0; x < image.Width; x++ )
                energy += image.GetPixel( x, y ).g;
        return energy;
    }
    var rows = new List<object>();
    var passed = true;
    foreach ( var (name,speed) in new[] { ("chimney",0.03f), ("coffee",0.10f) } )
    {
        // The ashtray uses the original material. Three coffee placements override
        // the same model's material and shrink the vertical axis independently.
        body.WorldScale = name == "chimney" ? Vector3.One * 0.26f : new Vector3( 0.47124f, 0.47124f, 0.07855843f );
        camera.WorldPosition = name == "chimney" ? new Vector3( -235, 0, 74 ) : new Vector3( -95, 0, 22 );
        var source = Material.Load( $"mount://deadlock/models/effects/materials/{name}_smoke_card.vmat" );
        var shader = source.ShaderName;
        var scroll = source.GetVector4( "g_vSmokeScroll" );
        var mask = source.GetTexture( "g_tAltTranslucency" );
        // The ashtray uses the model's own slot. An explicit override alone
        // misses a fallback material bound during model import.
        var tint = name == "chimney" ? .8352942f : .4745098f;
        body.Tint = new Color( tint, tint, tint, 1 );
        var placed = await Draw( name == "chimney" ? null : source );
        double chroma = 0;
        for ( int y = 0; y < image.Height; y++ )
            for ( int x = 0; x < image.Width; x++ )
            {
                var c = image.GetPixel( x, y );
                chroma += Math.Abs( c.b - c.r );
            }
        body.Tint = Color.White;
        var original = await Draw( source );
        var zero = source.CreateCopy( $"smoke_{name}_opaque_black" );
        zero.Set( "g_tAltTranslucency", black );
        var hidden = await Draw( zero );
        var one = source.CreateCopy( $"smoke_{name}_opaque_white" );
        one.Set( "g_tAltTranslucency", white );
        var full = await Draw( one );
        var ok = shader.Contains( "deadlock_smoke" ) && MathF.Abs( scroll.y - speed ) < 0.0001f &&
            mask?.Width == 128 && mask.Height == 2048 && placed > 0 && chroma < .05 * placed &&
            original > 0 && hidden < 0.01 * original && full > original;
        rows.Add( new { name, shader, scroll = scroll.ToString(), width = mask?.Width, height = mask?.Height, placed, chroma, original, hidden, full, ok } );
        passed &= ok;
    }
    var feed=new GameObject(true,"Smoke feed").Components.Create<CameraComponent>();
    feed.IsMainCamera=false;
    feed.FieldOfView=camera.FieldOfView;
    feed.ClearFlags=camera.ClearFlags;
    feed.BackgroundColor=Color.Black;
    feed.EnablePostProcessing=false;
    feed.WorldTransform=camera.WorldTransform;
    var pass=body.GameObject.Components.Create<Deadlock.DeadlockSmokeCard>();
    body.GameObject.Tags.Add("sample_card");
    var primary=camera;
    var normal=await Draw(null);
    camera=feed;
    var secondary=await Draw(null);
    feed.RenderExcludeTags.Add("sample_card");
    var excluded=await Draw(null);
    feed.RenderExcludeTags.Remove("sample_card");
    feed.RenderTags.Add("other");
    var filtered=await Draw(null);
    feed.RenderTags.Add("sample_card");
    var included=await Draw(null);
    feed.GameObject.DestroyImmediate();
    camera=primary;
    var remaining=await Draw(null);
    pass.Enabled=false;
    bool cameras=normal>0 && secondary>0 && excluded==0 && filtered==0 && included>0 && remaining>0 && body.RenderOptions.Game;
    return new { Ready = true, Passed = passed && cameras, rows,cameras,normal,secondary,excluded,filtered,included,remaining };
}
finally { scene.Destroy(); }

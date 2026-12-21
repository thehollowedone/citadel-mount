var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false, Stage = "mount" };

var scene = new Scene();
try
{
    using var scope = scene.Push();
    var rows = new List<object>();
    var passed = true;
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    object Field( object obj, string name ) => obj.GetType().GetField( name, flags ).GetValue( obj );
    object Property( object obj, string name ) => obj.GetType().GetProperty( name ).GetValue( obj );

    void Check( string path, int layer, int direction )
    {
        var holder = new GameObject( true, "Particle ramp check" );
        var effect = holder.Components.Create<Deadlock.DeadlockParticleEffect>();
        effect.Particle = Deadlock.DeadlockParticleSystem.Load( path );
        typeof( Deadlock.DeadlockParticleEffect ).GetMethod( "Create", flags ).Invoke( effect, null );
        var state = ((Deadlock.Particles.ParticleSystemSimulation)Field( effect, "simulation" )).RenderState;
        var renderers = (System.Collections.IList)Field( Field( effect, "renderer" ), "renderers" );
        var layers = (Array)Field( renderers[0], "layers" );
        var ramp = layers.GetValue( layer );
        var transform = ramp.GetType().GetMethod( "ResolveUvTransform" ).Invoke( ramp, new object[]{ state } );
        var rotation = ((float Sin, float Cos))Property( transform, "RotationSinCos" );
        var aligned = MathF.Abs( rotation.Cos ) < 0.00001f && MathF.Abs( rotation.Sin - direction ) < 0.00001f;
        var srgb = (bool)Property( ramp, "Srgb" );
        var color = Color.Black;
        var fire = direction > 0;
        var valid = aligned && srgb == fire;
        if ( fire )
        {
            var lookup = layers.GetValue( layer + 1 );
            var texture = (Texture)Property( lookup, "Texture" );
            using var image = texture.GetBitmap( 0 );
            color = image.GetPixel( 192, 0 );
            valid &= (bool)Property( lookup, "Srgb" ) && texture.ImageFormat == ImageFormat.RGBA8888
                && MathF.Abs( color.r * 255 - 240 ) < 1.5f && MathF.Abs( color.g * 255 - 79 ) < 1.5f
                && MathF.Abs( color.b * 255 - 30 ) < 1.5f && color.a > 0.99f;
        }
        rows.Add( new { path, valid, srgb, rotation.Sin, rotation.Cos, stop = color.ToString() } );
        passed &= valid;
        holder.DestroyImmediate();
    }

    Check( "particles/hideout/hideout_fireplace_fire.vpcf", 1, 1 );
    Check( "particles/hideout/hideout_fireplace_fire_noshadows.vpcf", 1, 1 );
    Check( "particles/environment/street_steam_03.vpcf", 3, -1 );
    return new { Ready = true, Passed = passed, rows };
}
finally { scene.Destroy(); }

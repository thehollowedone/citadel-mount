var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready=false, stage="mount" };
var cookie = Texture.Load("textures/lightcookies/lightcookies_01.vtex", false);
var zap = ResourceLibrary.Get<DecalDefinition>("decals/graffiti/graffiti_zap.decal");
if (cookie is not { IsValid:true } || zap is null) return new { Ready=false, stage="Sandbox content" };

// Build a small wall through the installed aggregate uploader. Model.Cube uses a
// different vertex format and cannot exercise the mounted world shader correctly.
System.Type Internal(string name) => mount.GetType().Assembly.GetType("Sandbox.Mounting.Deadlock." + name, true);
var vertex = Internal("DeadlockPackedVertex");
var frame = Internal("VertexEncoding").GetMethod("PackTangentFrame").Invoke(null,
    new object[]{ -1f,0f,0f, 0f,-1f,0f, 1f });
Model Panel(string path)
{
    var type = Internal("AggregateChunk");
    var chunk = System.Activator.CreateInstance(type);
    var verts = (System.Collections.IList)type.GetField("Vertices").GetValue(chunk);
    var indices = (List<int>)type.GetField("Indices").GetValue(chunk);
    type.GetField("Material").SetValue(chunk,path);
    type.GetField("Min").SetValue(chunk,new Vector3(127,-128,-128));
    type.GetField("Max").SetValue(chunk,new Vector3(129,128,128));
    foreach (var (y,z) in new[]{(-128,-128),(-128,128),(128,128),(128,-128)})
    {
        var item = System.Activator.CreateInstance(vertex);
        vertex.GetField("Position").SetValue(item,new Vector3(128,y,z));
        vertex.GetField("TangentFrame").SetValue(item,frame);
        var uv = new Vector2(1-y/128f,1-z/128f);
        vertex.GetField("TexCoord0").SetValue(item,uv);
        vertex.GetField("TexCoord1").SetValue(item,uv);
        vertex.GetField("LightmapUV").SetValue(item,uint.MaxValue);
        vertex.GetField("Tint").SetValue(item,new Color32(255,255,255,255));
        vertex.GetField("Color").SetValue(item,new Color32(255,255,255,255));
        verts.Add(item);
    }
    indices.AddRange(new[]{0,1,2,0,2,3,2,1,0,3,2,0});
    var mesh = (Mesh)Internal("ModelImporter").GetMethod("CreateChunkMesh")
        .Invoke(null,new object[]{mount,chunk,0});
    var builder = Model.Builder.WithName("surface-test/"+path);
    builder.AddMesh(mesh);
    builder.WithViewBounds(new BBox(new Vector3(127,-128,-128),new Vector3(129,128,128)));
    return builder.Create();
}

var scene = new Scene();
try
{
    using var scope = scene.Push();
    var lighting = new GameObject(true,"Imported light path").Components.Create<Deadlock.DeadlockMapLighting>();
    // Use the same reflectance lookup as both maps. Without it the fallback
    // returns pure reflection and cannot reveal albedo changes under ambient light.
    lighting.Textures.Add("mount://deadlock/textures/dev/brdf_lut.vtex");
    lighting.BrdfLookup = 0;
    lighting.AmbientRed = lighting.AmbientGreen = lighting.AmbientBlue = new Vector4(0,0,0,.20f);
    var camera = new GameObject(true,"View").Components.Create<CameraComponent>();
    camera.FieldOfView = 90;
    camera.EnablePostProcessing = false;
    camera.ClearFlags = ClearFlags.Color | ClearFlags.Depth;
    camera.BackgroundColor = Color.Black;
    var panel = new GameObject(true,"Panel").Components.Create<ModelRenderer>();
    SpotLight MakeLamp(Texture texture, bool projector = false)
    {
        var lamp = new GameObject(false,"Sandbox flashlight").Components.Create<SpotLight>();
        // PlayerFlashlight's embedded spot in prefabs/engine/player.prefab.
        lamp.Radius = 1500;
        lamp.ConeOuter = 42;
        lamp.ConeInner = projector ? lamp.ConeOuter : 19.676113f;
        lamp.LightColor = new Color(12.68f,11.64494f,10.37991f);
        lamp.Attenuation = 1.0931175f;
        lamp.Shadows = true;
        lamp.Cookie = texture;
        lamp.Intensity = 1;
        lamp.GameObject.Enabled = true;
        return lamp;
    }
    var paint = new GameObject(false,"Zap");
    paint.WorldPosition = new Vector3(127,0,0);
    var decal = paint.Components.Create<Decal>();
    decal.Decals = [zap];
    decal.Scale = 1.5f;
    decal.Depth = 8f;
    using var image = new Sandbox.Bitmap(128,128);
    Color[] Read()
    {
        for (int j=0;j<4;j++)
        {
            scene.GameTick(1f/60);
            camera.RenderToBitmap(image,false);
        }
        return Enumerable.Range(0,128*128).Select(i=>(Color)image.GetPixel(i%128,i/128)).ToArray();
    }
    var samples = new List<object>();
    var nativeImpact = Surface.FindByName("default")?.PrefabCollection.BulletImpactDecal;
    if (nativeImpact is null) return new {Ready=false,stage="default surface prefab"};
    bool passed = true;
    foreach (var (name,path) in new[]{
        ("dl_hideout","materials/brick/brick_wall_indus_01b_layer.vmat"),
        ("dl_midtown","materials/brick/brick_wall_indus_01a_layer.vmat"),
        ("trim","materials/abstract/abstract_painted_trim_prop_02.vmat")})
    {
        panel.Model = Panel(path);
        paint.Enabled = false;
        var ambient = Read();
        var blank = MakeLamp(null);
        var plain = Read();
        blank.GameObject.DestroyImmediate();
        var point = new GameObject(true,"Dynamic light").Components.Create<PointLight>();
        point.LightColor = Color.White * 8f;
        point.Radius = 512;
        var pulse = Read();
        point.GameObject.Tags.Add("deadlock_map_light");
        var imported = Read();
        point.GameObject.DestroyImmediate();
        var hard = MakeLamp(cookie, true);
        var projector = Read();
        hard.GameObject.DestroyImmediate();
        var lamp = MakeLamp(cookie);
        await System.Threading.Tasks.Task.Delay(150);
        var lit = Read();
        lamp.Shadows=false;
        var open = Read();
        lighting.Enabled=false;
        var standard=Read();
        lamp.WorldRotation = Rotation.From(0,180,0);
        var standardOff=Read();
        lamp.GameObject.DestroyImmediate();
        lighting.Enabled=true;
        paint.Enabled = true;
        var marked = Read();
        paint.Enabled = false;
        var restored = Read();
        double L(Color c) => (c.r+c.g+c.b)/3.0;
        double Diff(Color a, Color b) => Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b);
        int center=0, outside=0, bright=0;
        double baseLevel=0, gain=0, control=0, reset=0, unshadowed=0, nativeGain=0, spotGain=0, pointGain=0;
        for (int i=0; i<ambient.Length; i++)
        {
            int x=Math.Abs(i%128-64), y=Math.Abs(i/128-64);
            if (x<24 && y<24)
            {
                baseLevel += L(ambient[i]);
                gain += L(lit[i])-L(ambient[i]);
                unshadowed += L(open[i])-L(ambient[i]);
                nativeGain += L(standard[i])-L(standardOff[i]);
                spotGain += L(plain[i])-L(ambient[i]);
                pointGain += L(pulse[i])-L(ambient[i]);
                control += Diff(imported[i],ambient[i]);
                control += Diff(projector[i],ambient[i]);
                reset += Diff(restored[i],ambient[i]);
                if (L(lit[i])-L(ambient[i])>.01) bright++;
                if (Diff(marked[i],ambient[i])>.04) center++;
            }
            else if ((x>34 || y>34) && Diff(marked[i],ambient[i])>.04) outside++;
        }
        // Check the small built-in impact prefab at close range, independently
        // of the large graffiti used above for edge and removal tests.
        camera.WorldPosition = new Vector3(96,0,0);
        var near = Read();
        var impact = nativeImpact.Clone(new Transform(new Vector3(128,0,0),Rotation.Identity));
        var dotted = Read();
        impact.DestroyImmediate();
        var clean = Read();
        camera.WorldPosition = Vector3.Zero;
        int impactPixels=0, retained=0;
        for (int i=0;i<near.Length;i++)
        {
            if (Diff(near[i],dotted[i])>.025) impactPixels++;
            if (Diff(near[i],clean[i])>.025) retained++;
        }
        bool ok = impactPixels>2 && retained==0 && baseLevel>2 && gain>10 && bright>100 && control<5 && reset<5 && center>30 && outside<10 &&
            unshadowed>10 && nativeGain>10 && spotGain>10 && pointGain>10;
        var shader = Material.Load("mount://deadlock/"+path).ShaderName;
        samples.Add(new {name,path,shader,baseLevel,gain,bright,control,center,outside,reset,ok,unshadowed,nativeGain,cookie.Index,impactPixels,retained,
            spotGain,pointGain,baseline=ambient[8256].ToString(), directional=lit[8256].ToString(), noCookie=plain[8256].ToString()});
        passed &= ok;
    }
    return new {Ready=true, Passed=passed, samples};
}
finally { scene.Destroy(); }

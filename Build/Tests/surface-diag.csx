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
bool passed=true;
var results = new List<object>();
foreach (var surface in new[] {"cube","nativeBrick","mountedBrick"})
foreach (var moved in new[]{false,true})
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        if (surface=="mountedBrick")
        {
            var lighting = new GameObject(true,"Map path").Components.Create<Deadlock.DeadlockMapLighting>();
            lighting.Textures.Add("mount://deadlock/textures/dev/brdf_lut.vtex");
            lighting.BrdfLookup=0;
            lighting.AmbientRed=lighting.AmbientGreen=lighting.AmbientBlue=new Vector4(0,0,0,.20f);
        }
        var camera = new GameObject(true,"View").Components.Create<CameraComponent>();
        camera.ClearFlags=ClearFlags.Color|ClearFlags.Depth;
        camera.BackgroundColor=Color.Black;
        camera.EnablePostProcessing=false;
        camera.FieldOfView=90;
        var panel = new GameObject(true,"Target").Components.Create<ModelRenderer>();
        panel.Model=surface=="cube"?Model.Cube:Panel("materials/brick/brick_wall_indus_01b_layer.vmat");
        var edge = panel.Model.Bounds.Size;
        if(surface=="cube")panel.WorldScale=new Vector3(2/edge.x,256/edge.y,256/edge.z);
        using var image=new Sandbox.Bitmap(128,128);
        async System.Threading.Tasks.Task<double> Read(bool yieldFirst=false)
        {
            if(yieldFirst)await System.Threading.Tasks.Task.Delay(60);
            for(int i=0;i<3;i++){scene.GameTick(1f/60);camera.RenderToBitmap(image,false);}
            double sum=0;
            for(int y=48;y<80;y++)for(int x=48;x<80;x++)
            {
                var c=image.GetPixel(x,y);
                sum+=(c.r+c.g+c.b)/(3*1024);
            }
            return Math.Round(sum,5);
        }
        {
            var pos=moved?new Vector3(543,210,256):Vector3.Zero;
            var aim=moved?Rotation.From(4,-50,0):Rotation.Identity;
            camera.WorldPosition=pos;
            camera.WorldRotation=aim;
            panel.WorldPosition=pos+aim.Forward*(surface=="cube"?129:0);
            panel.WorldRotation=aim;
            var eye=pos+(moved?aim.Forward*24+aim.Left*7:Vector3.Zero);
            var toward=Rotation.LookAt(pos+aim.Forward*128-eye);
            var ambient=await Read(true);
            var spotObject=new GameObject(false,"Spot");
            spotObject.WorldPosition=eye;
            spotObject.WorldRotation=toward;
            var lamp=spotObject.Components.Create<SpotLight>();
            lamp.Radius=1500;
            lamp.Shadows=false;
            lamp.ConeInner=19.676113f;
            lamp.ConeOuter=42;
            lamp.LightColor=new Color(12.68f,11.64494f,10.37991f);
            lamp.Attenuation=1.0931175f;
            lamp.Intensity=1;
            lamp.Cookie=cookie;
            spotObject.Enabled=true;
            var stock=await Read(true);
            lamp.Shadows=true;
            var shadow=await Read();
            lamp.Shadows=false;
            spotObject.WorldRotation=Rotation.LookAt(-toward.Forward);
            var reversed=await Read();
            spotObject.WorldRotation=toward;
            lamp.Cookie=null;
            var plain=await Read();
            var active=lamp.Active;
            spotObject.DestroyImmediate();
            var ok=active && stock>ambient+.05 && shadow>ambient+.05 && Math.Abs(reversed-ambient)<.01 &&
                plain>ambient+.05; // Vehicle and effect lights can use a spot without a cookie.
            passed &= ok;
            results.Add(new{surface,moved,ambient,active,stock,shadow,reversed,plain,ok});
        }
    }
    finally {scene.Destroy();}
}
return new {Ready=true, Passed=passed, cookie.Index,cookie.IsError,cookie.Width,results};

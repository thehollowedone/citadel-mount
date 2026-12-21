// Shared by the two full-map captures. Keep the same camera and minimize
// elapsed time between control and test frames to isolate local changes.
object LightPair(string name, Vector3 position, Vector3 target, ModelRenderer card = null)
{
    using var picture = new Sandbox.Bitmap(768,432);
    eye.WorldPosition = position;
    eye.WorldRotation = Rotation.LookAt(target-position);
    camera.FieldOfView = 78;
    Color[] ReadFrame(string suffix)
    {
        for (int f=0; f<4; ++f)
        {
            scene.GameTick(.000001f);
            camera.RenderToBitmap(picture,false);
        }
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,name+suffix+"-"+version+".png"), picture.ToPng());
        var pixels = new Color[768*432];
        for(int i=0;i<pixels.Length;++i) pixels[i]=picture.GetPixel(i%768,i/768);
        return pixels;
    }
    if (card != null) card.Enabled=false;
    var before = ReadFrame("-off");
    GameObject source=null;
    if (card != null) card.Enabled=true;
    else
    {
        source=new GameObject(false,"Player flashlight");
        source.WorldTransform=eye.WorldTransform;
        var lamp=source.Components.Create<SpotLight>();
        lamp.Radius=1500;
        lamp.ConeOuter=42;
        lamp.ConeInner=19.676113f;
        lamp.LightColor=new Color(12.68f,11.64494f,10.37991f);
        lamp.Intensity=1;
        lamp.Attenuation=1.0931175f;
        lamp.Shadows=true;
        lamp.Cookie=Texture.Load("textures/lightcookies/lightcookies_01.vtex",false);
        source.Enabled=true;
    }
    var after=ReadFrame("-on");
    if(source!=null) source.DestroyImmediate();
    int brighter=0,darker=0;
    double gain=0, peak=0;
    for(int y=50;y<366;y++)
    for(int x=card!=null?345:200;x<(card!=null?425:568);x++)
    {
        int i=y*768+x;
        double delta = (after[i].r-before[i].r+after[i].g-before[i].g+after[i].b-before[i].b)/3.0;
        if(delta>.005) brighter++;
        if(delta<-.005) darker++;
        gain+=delta;
        peak=Math.Max(peak,delta);
    }
    return new {name,brighter,darker,gain,peak};
}

var scene=new Scene();
try
{
    using var scope=scene.Push();
    var tex=Texture.CreateRenderTarget("Probe Plate", ImageFormat.RGBA8888, new Vector2(128,64));
    using(var painter=Painter.Begin(tex))
        painter.Rect(new Rect(0,0,128,64), new Vector4(0,0,1,1), Color.White, Color.White, Color.White, Color.White, new Painter.CornerRadii(0));
    var camera=new GameObject(true,"Probe camera").Components.Create<CameraComponent>();
    camera.IsMainCamera=false; camera.Priority=-100;
    camera.WorldPosition=new Vector3(100,-400,100);
    camera.WorldRotation=Rotation.LookAt(new Vector3(100,0,110)-camera.WorldPosition);
    var fromTex=new GameObject(true,"FromTexture");
    fromTex.WorldPosition=new Vector3(0,0,100);
    var spriteA=fromTex.Components.Create<SpriteRenderer>();
    spriteA.Sprite=Sprite.FromTexture(tex);
    spriteA.Size=new Vector2(80,40);
    spriteA.Lighting=false; spriteA.Shadows=false;
    var setTex=new GameObject(true,"Texture setter");
    setTex.WorldPosition=new Vector3(200,0,100);
    var spriteB=setTex.Components.Create<SpriteRenderer>();
    spriteB.Texture=tex;
    spriteB.Size=new Vector2(80,40);
    spriteB.Lighting=false; spriteB.Shadows=false;
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    // Repaint the left half red after the sprites exist: a snapshot-at-creation binding keeps showing
    // the full white first paint, a live binding follows the half-red.
    using(var painter=Painter.Begin(tex))
        painter.Rect(new Rect(0,0,64,64), new Vector4(0,0,1,1), Color.Red, Color.Red, Color.Red, Color.Red, new Painter.CornerRadii(0));
    for(int i=0;i<6;i++)scene.GameTick(1f/60);
    var preRender=typeof(Scene).GetMethod("PreRender",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    using var image=new Sandbox.Bitmap(1280,720);
    preRender.Invoke(scene,null);
    camera.RenderToBitmap(image,false);
    int bright=0, red=0;
    int brightL=0, brightR=0;
    var box=new System.Drawing.Rectangle(9999,9999,-1,-1);
    for(int y=0;y<720;y+=2)for(int x=0;x<1280;x+=2)
    {
        var p=image.GetPixel(x,y);
        bool isBright=p.r>.9f&&p.g>.9f&&p.b>.9f;
        bool isRed=p.r>.8f&&p.g<.2f&&p.b<.2f;
        if(isBright||isRed)
        {
            box=System.Drawing.Rectangle.FromLTRB(Math.Min(box.Left,x),Math.Min(box.Top,y),Math.Max(box.Right,x),Math.Max(box.Bottom,y));
            if(x<640)brightL++; else brightR++;
        }
        if(isBright)bright++;
        if(isRed)red++;
    }
    System.IO.File.WriteAllBytes("C:/Users/hollow/citadel-mount/Build/Tests/sprite-probe.png",image.ToPng());
    return new{
        spriteKind=spriteA.Sprite!=null,
        spriteATexture=spriteA.Texture!=null, spriteBTexture=spriteB.Texture!=null,
        sameTexture=ReferenceEquals(spriteA.Texture,tex)&&ReferenceEquals(spriteB.Texture,tex),
        fromTexEnabled=fromTex.Enabled, setTexEnabled=setTex.Enabled,
        bright, red, brightL, brightR,
        box=box.Width<0?"none":box.ToString() };
}
finally{scene.Destroy();}

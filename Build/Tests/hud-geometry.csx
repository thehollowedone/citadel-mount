var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var layout=typeof(Deadlock.DeadlockHudLayer).Assembly.GetType("Deadlock.DeadlockHudLayout");
if(layout==null)return new{Ready=true,Passed=false,reason="missing DeadlockHudLayout"};
var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public;
System.Func<string,object[],object> Invoke=(name,args)=>layout.GetMethod(name,flags).Invoke(null,args);
Rect RectOf(string name,params object[] args)=>(Rect)Invoke(name,args);
float Num(string name,params object[] args)=>(float)Invoke(name,args);
Vector2 At(float x,float y)=>new Vector2(x,y);
bool Near(float actual,float expected)=>Math.Abs(actual-expected)<=.51f;
bool Is(Rect rect,float left,float top,float width,float height)=>
    Near(rect.Left,left)&&Near(rect.Top,top)&&Near(rect.Width,width)&&Near(rect.Height,height);
// The drawers hand the layout the chrome scale they were given, so every rect call takes it too.
Rect Screen(string name,Vector2 viewport,params object[] rest)
{
    var args=new object[rest.Length+2];
    args[0]=viewport;
    args[1]=Num("Scale",viewport);
    rest.CopyTo(args,2);
    return (Rect)Invoke(name,args);
}

// hud_health/hud: #health_and_abilities_container is 250x380 at ui-scale 120%, centered with a
// 1290px margin-right, so on a 1920x1080 viewport it covers x 165..465 and y 604..1060, and it is
// the same size at every resolution from 1920 up, which is the whole of the Panorama layout rule.
var cluster1080=Screen("Cluster",At(1920,1080));
bool fixedSize=Is(cluster1080,165,604,300,456)&&
    Is(Screen("Cluster",At(2560,1440)),485,964,300,456)&&
    Is(Screen("Cluster",At(3840,2160)),1125,1684,300,456)&&
    Near(Num("Scale",At(1280,720)),.8f)&&Near(Num("Scale",At(1920,1080)),1.2f)&&
    Near(Num("Scale",At(2560,1440)),1.2f)&&Near(Num("Scale",At(3840,2160)),1.2f);

// .AspectRatio21x9/.AspectRatio16x10 swap the cluster's margin, and the 21:9 clamp band puts it
// 320px in from the screen edge.
bool aspect=Near(Num("ClusterMargin",At(1920,1080)),1290)&&
    Near(Num("ClusterMargin",At(2560,1080)),1210)&&
    Near(Num("ClusterMargin",At(1920,1200)),1030)&&
    Near(Screen("Cluster",At(2560,1080)).Left,525)&&
    Near(Screen("Cluster",At(1920,1200)).Left,295)&&
    Near(RectOf("Band",At(2560,1080)).Left,320);

// .bars_container: 135x310 right-aligned with margin-right 20 inside the 250 wide cluster.
bool bars=Is(Screen("Bars",At(1920,1080)),279,628,162,372);

// The vitals plate is the bar box's rotated bounding box, kept on the bar box's centre: turned about any
// other point its lower left corner falls outside the texture and the bar clips.
var barsRect=Screen("Bars",At(1920,1080));
var vitalsRect=Screen("Vitals",At(1920,1080));
var plate=(Vector2)layout.GetProperty("VitalsSize",flags).GetValue(null);
var corners=(Vector2[])layout.GetMethod("VitalsCorners",flags).Invoke(null,null);
bool vitals=Near(vitalsRect.Center.x,barsRect.Center.x)&&Near(vitalsRect.Center.y,barsRect.Center.y)&&
    Near(plate.x,232.88f)&&Near(plate.y,337.48f)&&
    corners.All(c=>c.x>=-.01f&&c.y>=-.01f&&c.x<=plate.x+.01f&&c.y<=plate.y+.01f);

// #hud_signature runs the four 120px plates at 90% inside the 120% cluster, so a plate draws 129.6px
// wide on a 118.8px pitch, centred on the cluster rather than on the screen and riding 10px up from
// its bottom, and #slot_signature_2/#slot_signature_3 sit 20px higher.
var p0=Screen("Plate",At(1920,1080),0);
var p1=Screen("Plate",At(1920,1080),1);
var p3=Screen("Plate",At(1920,1080),3);
bool row=Near(p0.Left,77.4f)&&Near(p0.Width,129.6f)&&Near(p0.Bottom,1048)&&
    Near(p1.Left-p0.Left,118.8f)&&Near(p0.Top-p1.Top,21.6f)&&Near(p3.Top,p0.Top)&&
    Near(Num("PlatePitch",Num("Scale",At(1920,1080))),118.8f)&&
    Is(RectOf("PlateIcon",p0,Num("Scale",At(1920,1080))),94.68f,935.68f,95.04f,95.04f);

// #gold_and_ap_container is styled at ui-scale 100%: the 20x36 glyph sits 140+8+18+5 above the
// bottom and 88 in from the left, and it does not grow with the cluster.
var glyph=RectOf("SoulsGlyph",At(1920,1080));
bool souls=Is(glyph,91,870,20,36)&&Near(Num("SoulsScale",At(1920,1080)),1f)&&
    Near(RectOf("SoulsLabel",At(1920,1080)).Top,909)&&
    Near(RectOf("SoulsGlyph",At(2560,1440)).Width,20)&&
    Near(RectOf("SoulsGlyph",At(1280,720)).Width,13.33f);

// Nothing the chrome draws may leave the viewport: the cluster, both ends of the ability row, the
// rotated vitals plate and the souls counter all stay inside at the resolutions the mount is played.
bool inside=new[]{At(1920,1080),At(2560,1440),At(3840,2160),At(2560,1080),At(1920,1200),At(1280,720)}.All(v=>
{
    var cluster=Screen("Cluster",v);var plate0=Screen("Plate",v,0);var plate3=Screen("Plate",v,3);
    var plateVitals=Screen("Vitals",v);var counter=RectOf("SoulsGlyph",v);
    return cluster.Left>=-.01f&&cluster.Bottom<=v.y+.01f&&cluster.Right<=v.x+.01f&&
        plate0.Left>=-.01f&&plate3.Right<=v.x+.01f&&plate3.Bottom<=v.y+.01f&&
        plateVitals.Left>=-.01f&&plateVitals.Right<=v.x+.01f&&plateVitals.Bottom<=v.y+.01f&&
        counter.Left>=0&&counter.Bottom<=v.y+.01f;
});

return new{Ready=true,Passed=fixedSize&&aspect&&bars&&vitals&&row&&souls&&inside,
    fixedSize,aspect,bars,vitals,row,souls,inside,
    cluster=cluster1080.ToString(),barsRect=barsRect.ToString(),vitalsRect=vitalsRect.ToString(),
    plate=plate.ToString(),p0=p0.ToString(),p1=p1.ToString(),plate3=p3.ToString()};

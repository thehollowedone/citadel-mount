var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new { Ready = false };
var scene = new Scene();
try
{
    using var scope = scene.Push();
    var root = new GameObject(true, "Projection test");
    var map = root.Components.Create<Deadlock.DeadlockMap>();
    map.MapName = "dl_hideout";
    map.SpawnHero = "";
    map.LoadMap();
    for (int i=0; i<4; i++) scene.GameTick(1f/60);
    const string cookie = "materials/effects/lightcookies/hideout_projector_watch_00.vtex";
    var spot = scene.GetAllComponents<SpotLight>().Single(l =>
        l.GetComponent<Deadlock.DeadlockEntity>()?.Get("lightcookie", "") == cookie);
    var lighting = scene.GetAllComponents<Deadlock.DeadlockMapLighting>().Single();
    int slot = lighting.Textures.IndexOf("mount://deadlock/" + cookie);
    var face = lighting.Lights.Single(l => l.Color.w == slot+1);
    bool Reaches(Vector3 p)
    {
        float Eval(Vector4 row) => row.x*p.x + row.y*p.y + row.z*p.z + row.w;
        return Math.Abs(Eval(face.Illumination0)) <= 1 && Math.Abs(Eval(face.Illumination1)) <= 1 &&
               Math.Abs(Eval(face.Illumination2)) <= 1;
    }
    // Independently measured in the installed map, from the merged canvas and door geometry.
    bool canvas = Reaches(new(12247,-5408.9f,-245)) && Reaches(new(12178,-5408.9f,-196))
        && Reaches(new(12316,-5408.9f,-293));
    bool blocked = !Reaches(new(12247,-5304,-245));
    bool textured = slot >= 0 && spot.Cookie is { IsValid: true };
    float angle = spot.ConeOuter;
    bool fog = spot.FogMode == Light.FogInfluence.Enabled && spot.Shadows && Math.Abs(spot.FogStrength-3.482202f)<.001f;
    var shaft = spot.GetComponent<Deadlock.DeadlockProjectorShaft>();
    bool bounded = shaft != null && shaft.Distance > 195 && shaft.Distance < 205 &&
        shaft.Radius > 73 && shaft.Radius < 81;
    if (!bounded) return new { Ready=true, Passed=false, bounded };
    var eye = new GameObject(true, "Projector side view");
    eye.WorldPosition = new Vector3(12095,-5710,-260);
    eye.WorldRotation = Rotation.LookAt(new Vector3(12246,-5510,-250)-eye.WorldPosition);
    var camera = eye.Components.Create<CameraComponent>();
    camera.FieldOfView = 78;
    camera.EnablePostProcessing = false;
    using var image = new Sandbox.Bitmap(384,216);
    double Core(bool enabled)
    {
        shaft.Enabled = enabled;
        for (int i=0; i<4; ++i)
        {
            scene.GameTick(.000001f);
            camera.RenderToBitmap(image,false);
        }
        // Sample the gap between the reel housing and the screen.
        double sum = 0;
        for (int y=106; y<132; ++y)
            for (int x=205; x<250; ++x)
                sum += image.GetPixel(x,y).r;
        return sum/(26*45);
    }
    double before = Core(false), lit = Core(true), after = Core(false);
    bool beam = lit > Math.Max(before,after) + .005;
    return new { Ready=true, Passed=canvas && blocked && textured && angle>23 && angle<24 && fog && beam,
        canvas, blocked, textured, angle, fog, bounded, beam, before, lit, after };
}
finally { scene.Destroy(); }

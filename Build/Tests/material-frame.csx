var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new {Ready=false};
var type=typeof(Deadlock.DeadlockMaterialExpressions);
var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
var update=type.GetMethod("Update",flags);
var list=(System.Collections.IList)type.GetField("Animated",flags).GetValue(null);
var first=list.Count;
Material Make(string name)=>Material.Create("material-frame-"+name,"shaders/deadlock_pbr.shader");
var a=Make("write");
var b=Make("read");
var c=Make("time");
var d=Material.Create("material-frame-uv","shaders/deadlock_environment.shader");
float Scale(Material m)=>m.GetVector4("g_flSelfIllumScale").x;
void Animate(Material m,byte[] code)=>Deadlock.DeadlockMaterialExpressions.Animate(m,"g_flSelfIllumScale1",code);
try
{
    // Store the clock in the last local slot, leave an extra operand and abort.
    Animate(a,new byte[]{6,27,0,6,27,0,8,255,255});
    Animate(b,new byte[]{9,255,0});
    Animate(c,new byte[]{6,27,0,8,255,9,255,0});
    Deadlock.DeadlockMaterialExpressions.Animate(d,"g_vScaleRotationTranslation2",new byte[]{6,27,0,0});
    bool passed=list.Count==first+4;
    foreach(var t in new[]{2f,4f,8f})
    {
        b.Set("g_flSelfIllumScale",71f);
        update.Invoke(null,new object[]{t});
        passed &= Scale(b)==0 && Scale(c)==t && Math.Abs(d.GetVector4("g_vUvTransform2").z-1f)<.001f;
    }
    var nested=Deadlock.DeadlockMaterialExpressions.Evaluate(new byte[]{6,27,0,25,0,0,0,0,6,26,0,0},5f,
        hash=>Deadlock.DeadlockMaterialExpressions.Evaluate(new byte[]{6,27,0,0},3f));
    passed &= nested is { } v && v.x==5 && v.y==3;
    return new {Ready=true,Passed=passed,nested=nested?.ToString(),isolated=Scale(b),clock=Scale(c),uv=d.GetVector4("g_vUvTransform2").ToString()};
}
finally
{
    lock(list)
    {
        for(int i=list.Count-1;i>=first;i--)
        {
            var m=((System.ValueTuple<Material,string,byte[]>)list[i]).Item1;
            if(m==a||m==b||m==c||m==d)list.RemoveAt(i);
        }
    }
}

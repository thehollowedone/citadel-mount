var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var rows=new List<object>();
    // Dump the shader a material ended up on, through its native handle's reflection.
    string ShaderOf(Material m)
    {
        if(m is null)return "null";
        foreach(var field in m.GetType().GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public))
        {
            var name=field.Name;
            if(name.Contains("hader",StringComparison.OrdinalIgnoreCase)&&field.FieldType==typeof(string))
                return $"{name}={field.GetValue(m)}";
        }
        foreach(var prop in m.GetType().GetProperties(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public))
            if(prop.Name.Contains("hader",StringComparison.OrdinalIgnoreCase))
            {
                try{return $"{prop.Name}={prop.GetValue(m)}";}catch{}
            }
        return "unresolved";
    }
    foreach(var path in new[]
    {
        "mount://citadel/models/props_endgame/endgame_amber_newtruck02.vmdl",
        "mount://citadel/models/props_vehicles/vehicle_sedan_01a.vmdl",
    })
    {
        var model=Model.Load(path);
        if(model is null||model.IsError){rows.Add(new{path,error="model load failed"});continue;}
        var materials=model.Materials.ToArray();
        // RenderAttributes exposes no key lookup, so the probe reads the color texture slot the importer binds.
        bool Has( Material material, string name ) => material?.GetTexture( name ) is not null;
        rows.Add(new{path,count=materials.Length,
            materials=materials.Select(m=>new{name=m?.Name,shader=ShaderOf(m),
                hasColor=Has(m,"Color")||Has(m,"g_tColor"),
                attr=new[]{"Color","g_tColor"}.Where(n=>Has(m,n)).ToArray()}).ToArray()});
    }
    return new{Ready=true,rows};
}
finally{scene.Destroy();}

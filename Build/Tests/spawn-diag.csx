var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
var stages=new List<string>();
try
{
    using var scope=scene.Push();
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(4000,4000,32);
    floor.Center=Vector3.Down*16;
    GameObject Spawn(string path)
    {
        stages.Add("load "+path);
        var prefab=PrefabFile.Load(path);
        if(prefab==null){stages.Add("prefab null");return null;}
        stages.Add("clone "+path);
        var obj=GameObject.Clone(prefab,new CloneConfig{Transform=new Transform(new Vector3(0,0,3)),StartEnabled=false});
        stages.Add("spawn "+path);
        obj.NetworkSpawn(true,null);
        return obj;
    }
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    stages.Add("crate");
    var crate=Spawn("mount://citadel/entities/breakables/wooden_crate.prefab");
    Tick(4);
    stages.Add("crateMass");
    var crateMass=crate?.GetComponent<Rigidbody>() is { } cb && cb.PhysicsBody is not null?cb.PhysicsBody.Mass:-1;
    stages.Add("truck");
    var probePrefab=PrefabFile.Load("mount://citadel/entities/vehicles/endgame_amber_newtruck02.prefab");
    var probeObj=probePrefab is null?null:GameObject.Clone(probePrefab,new CloneConfig{Transform=new Transform(new Vector3(0,0,-4000)),StartEnabled=false});
    if(probeObj is { } po)
    {
        foreach(var c in po.Components.GetAll<Component>(FindMode.Enabled|FindMode.Disabled))
            stages.Add($"clone comp {c.GetType().Name} enabled={c.Enabled}");
        foreach(var child in po.Children)
            foreach(var c in child.Components.GetAll<Component>(FindMode.Enabled|FindMode.Disabled))
                stages.Add($"clone child {child.Name}:{c.GetType().Name} enabled={c.Enabled}");
    }
    probeObj?.Destroy();
    var truck=Spawn("mount://citadel/entities/vehicles/endgame_amber_newtruck02.prefab");
    Tick(4);
    stages.Add("truckMass");
    var truckBody=truck?.GetComponent<Rigidbody>();
    var truckMass=truckBody?.PhysicsBody is not null?truckBody.PhysicsBody.Mass:-1;
    stages.Add($"override={truckBody?.MassOverride.ToString()??"null"} bodyMass={truckMass}");
    Tick(6);
    var truckBody2=truck?.GetComponent<Rigidbody>();
    stages.Add($"after6 override={truckBody2?.MassOverride.ToString()??"null"} bodyMass={(truckBody2?.PhysicsBody is not null?truckBody2.PhysicsBody.Mass:-1)} colliders={truck?.Components.GetAll<BoxCollider>(FindMode.Enabled|FindMode.Disabled).Count()}");
    stages.Add("typeLib");
    var drive=Game.TypeLibrary.GetType<Component>("FourWheelVehicle");
    stages.Add($"drive={drive?.Name??"null"} targetType={drive?.TargetType?.Name??"null"}");
    object car=null;
    if(drive?.TargetType is { } dt){stages.Add("get "+dt.Name);car=truck.Components.Get(dt);}
    stages.Add($"car={(car==null?"null":car.GetType().Name)}");
    float applied=-1;
    if(car is { } && drive.GetProperty("FrontAxle") is { } fa)
    {
        stages.Add("frontAxle");
        if(fa.GetValue(car) is { } front){stages.Add("wheelRadius");applied=(float)front.GetType().GetProperty("WheelRadius").GetValue(front);}
        else stages.Add("frontAxle null");
    }
    else stages.Add("no FrontAxle property");
    return new{Ready=true,Passed=true,stages,crateMass,truckMass,applied};
}
catch(Exception ex){return new{Ready=true,Passed=false,stages,error=ex.GetType().Name+": "+ex.Message,where=ex.StackTrace?.Split('\n').FirstOrDefault(l=>l.Contains("at ")&&!l.Contains("System."))};}
finally{scene.Destroy();}

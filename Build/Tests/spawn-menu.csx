var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true) return new {Ready=false};
var all=mount.GetAll(Sandbox.Mounting.ResourceType.PrefabFile).ToList();
var counts=new[]{"npc","weapon","item"}.ToDictionary(t=>t,t=>all.Count(x=>x.Tags.Contains(t)));
var failures=new List<string>();
if(counts["npc"]<100) failures.Add($"npc {counts["npc"]} under 100");
if(counts["weapon"]<2) failures.Add($"weapon {counts["weapon"]} under 2");
if(counts["item"]<30) failures.Add($"item {counts["item"]} under 30");
// Titles come from the prefab's metadata, so read them off the built prefabs.
foreach(var (path,expected) in new (string,string)[]
{
    ("mount://citadel/entities/npcs/neutral_barrel_01_normal.prefab","Barrel Mimic II (Barrel 01)"),
    ("mount://citadel/entities/npcs/neutral_park_watcher_normal.prefab","Gutter Ghoul II (Park Watcher)"),
    ("mount://citadel/entities/heroes/atlas.prefab","Abrams"),
    ("mount://citadel/entities/weapons/ember_lantern.prefab","Ember Lantern"),
    ("mount://citadel/entities/breakables/wooden_crate.prefab","Wooden Crate"),
    ("mount://citadel/entities/vehicles/endgame_amber_newtruck02.prefab","Box Truck")
})
{
    var title=PrefabFile.Load(path)?.GetMetadata("Title") as string;
    if(title!=expected) failures.Add($"{path}: {title ?? "(none)"}");
}
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Scale=new Vector3(4000,4000,32);
    floor.Center=Vector3.Down*16;
    GameObject Spawn(string path)
    {
        var prefab=PrefabFile.Load(path);
        var obj=GameObject.Clone(prefab,new CloneConfig{Transform=new Transform(new Vector3(0,0,3)),StartEnabled=false});
        obj.NetworkSpawn(true,null);
        return obj;
    }
    void Tick(int n){for(int i=0;i<n;i++) scene.GameTick(1f/60);}
    var crate=Spawn("mount://citadel/entities/breakables/wooden_crate.prefab");
    Tick(4);
    var crateMass=crate.GetComponent<Rigidbody>() is { } crateBody && crateBody.PhysicsBody is not null
        ? crateBody.PhysicsBody.Mass : -1;
    if(crateMass<100||crateMass>900) failures.Add($"crate mass {crateMass:0.#}");
    var truck=Spawn("mount://citadel/entities/vehicles/endgame_amber_newtruck02.prefab");
    Tick(4);
    var truckBody=truck.GetComponent<Rigidbody>();
    var truckMass=truckBody?.PhysicsBody is not null ? truckBody.PhysicsBody.Mass : -1;
    if(truckMass<10000||truckMass>14000) failures.Add($"truck mass {truckMass:0.#}");
    // The rig feeds its own wheel sizes to the game's drivetrain by reflection; check they landed.
    float applied=-1;
    var drive=Game.TypeLibrary.GetType<Component>("FourWheelVehicle");
    if(truck.Components.Get(drive?.TargetType) is { } car && drive.GetProperty("FrontAxle")?.GetValue(car) is { } front)
        applied=(float)front.GetType().GetProperty("WheelRadius").GetValue(front);
    if(Math.Abs(applied-22f)>0.01f) failures.Add($"front wheel radius {applied:0.#}");
    return new{Ready=true,Passed=failures.Count==0,failures,counts,crateMass,truckMass,applied};
}
catch(Exception ex){return new{Ready=true,Passed=false,failures=new[]{ex.Message},counts};}
finally{scene.Destroy();}
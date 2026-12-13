var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
var scene=new Scene();
try{
using var scope=scene.Push();
var map=new GameObject(true,"slope").Components.Create<Deadlock.DeadlockMap>();
map.MapName="dl_midtown";map.SpawnHero="";map.LoadMap();scene.GameTick(1f/30);
var npc=GameObject.Clone(PrefabFile.Load("mount://deadlock/entities/npcs/trooper.prefab"),new CloneConfig{StartEnabled=false});
var hull=npc.GetComponent<CapsuleCollider>(true);
var center=Vector3.Up*((hull.End.z+hull.Radius)*.5f);
var shape=new Capsule(hull.Start-center,hull.End-center,hull.Radius-1);
var tests=new List<string>();
foreach(var point in new[]{new Vector3(2262,6998,650.7523f),new Vector3(-6731.36f,3113.943f,267.7469f)})
foreach(var rise in new[]{0f,1f,2f,4f,8f,12f,16f,24f,32f})
{
var at=point+center+Vector3.Up*rise;
var down=scene.Trace.Capsule(shape,at,point+center-Vector3.Up*60).WithoutTags("trigger").Run();
var up=scene.Trace.Capsule(shape,at,at+Vector3.Up*24).WithoutTags("trigger").Run();
tests.Add($"{rise} up={up.StartedSolid}/{up.Hit} {up.Normal} down={down.StartedSolid}/{down.Hit} {down.Normal} delta={down.EndPosition.z-center.z-point.z} {down.GameObject?.Name}");
}
return new{Ready=true,Passed=true,hull.Radius,tests};
}finally{scene.Destroy();}

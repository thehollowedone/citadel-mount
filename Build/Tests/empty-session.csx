var scene = new Scene();
try
{
    using var scope = scene.Push();
    scene.GameTick(1f/60);
    return new {Ready=true,Passed=!scene.GetAllComponents<Deadlock.DeadlockMap>().Any()};
}
finally {scene.Destroy();}

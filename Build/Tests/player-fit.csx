var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new {Ready=false};
var rows = new List<object>();
bool passed=true;
foreach (var level in new[] { "dl_hideout", "dl_midtown" })
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        void Step(int frames) { for(int i=0;i<frames;i++) scene.GameTick(1f/60); }
        var floor=new GameObject(true,"Test floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Scale=new Vector3(2400,2400,32);
        floor.Center=Vector3.Up*23984;
        var prefab=PrefabFile.Load("prefabs/engine/player.prefab");
        PlayerController Spawn(int x,float scale,bool player=true)
        {
            // Keep the real controller, collider and avatar. Avoid connecting inventory, HUD or account data.
            var go=GameObject.Clone(prefab,new CloneConfig{StartEnabled=false,Transform=new Transform(new Vector3(x,0,24000),Rotation.Identity,scale)});
            var pc=go.GetComponent<PlayerController>(true);
            foreach(var c in go.GetComponentsInChildren<Component>(true))
                if(c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk) c.Enabled=false;
            if (!player) go.Tags.Remove("player");
            go.Enabled=true;
            return pc;
        }
        // A detached test scene has no controller input pass. Run the engine's own eye update.
        var updateEye=typeof(PlayerController).GetMethod("UpdateEyeTransform",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        float Eye(PlayerController pc)
        {
            updateEye.Invoke(pc,null);
            return pc.EyePosition.z-pc.WorldPosition.z;
        }
        var original=Spawn(0,1);
        var custom=Spawn(300,1.1f);
        var unrelated=Spawn(-300,1,false);
        Step(4);
        var before=Eye(original);
        var manual=Eye(custom);
        var manualActor=Spawn(900,1.35f);
        Step(4);
        var scaledEye=Eye(manualActor);
        var confined=Spawn(-600,1);
        var free=Spawn(-900,1);
        var passenger=Spawn(-1050,1);
        passenger.UseInputControls=false;
        Step(2);
        free.Body.Gravity=false;
        free.Body.Tags.Set("noclip",true);
        var roof=new GameObject(true,"Low ceiling").Components.Create<BoxCollider>();
        roof.Static=true;
        roof.Scale=new Vector3(150,150,16);
        roof.Center=new Vector3(-600,0,24090);
        var root = new GameObject(true,"Map");
        var map=root.Components.Create<Deadlock.DeadlockMap>();
        bool optIn=string.IsNullOrEmpty(map.SpawnHero);
        // A preconfigured scene can still have a hero selection saved from an older build.
        map.SpawnHero="hero_drifter";
        map.MapName=level;
        map.LoadMap();
        Step(22);
        bool singlePawn=!scene.GetAllComponents<Deadlock.DeadlockHero>().Any();
        bool exempt=free.WorldScale==Vector3.One && passenger.WorldScale==Vector3.One;
        free.Body.Tags.Set("noclip",false);
        free.WorldPosition=new Vector3(-900,0,24001);
        free.Body.Velocity=Vector3.Zero;
        free.Body.Gravity=true;
        passenger.UseInputControls=true;
        float height=Eye(original),scale=original.WorldScale.z;
        var body=original.GetComponentInChildren<SkinnedModelRenderer>(true);
        var visual=body.WorldScale.z;
        var other=unrelated.WorldScale.z;
        var customScale=custom.WorldScale.z;
        var blocked=confined.WorldScale.z;
        roof.GameObject.DestroyImmediate();
        var later=Spawn(600,1);
        Step(24);
        float lateEye=Eye(later);
        var released=confined.WorldScale.z;
        bool resumed=Math.Abs(free.WorldScale.z-1.35f)<.001f && Math.Abs(passenger.WorldScale.z-1.35f)<.001f;
        var stable=original.WorldScale.z==scale;
        later.WorldScale=Vector3.One*1.2f;
        Step(24);
        float edited=later.WorldScale.z;
        root.DestroyImmediate();
        Step(4);
        float restored=Eye(original);
        bool preserved=free.WorldScale==Vector3.One && passenger.WorldScale==Vector3.One;
        var ok=Math.Abs(before-64)<1 && height>85 && height<88 && Math.Abs(lateEye-height)<.1f
            && Math.Abs(visual-scale)<.01f && stable && Math.Abs(customScale-1.1f)<.001f && other==1
            && Math.Abs(restored-before)<.1f && Math.Abs(edited-1.2f)<.001f && Math.Abs(later.WorldScale.z-1.2f)<.001f;
        ok &= blocked==1 && Math.Abs(released-1.35f)<.001f;
        ok &= optIn && singlePawn && exempt && resumed && preserved;
        passed &= ok;
        rows.Add(new{level,before,manual,scaledEye,height,scale,visual,other,customScale,lateEye,stable,edited,restored,blocked,released,optIn,singlePawn,exempt,resumed,preserved,ok,original.BodyHeight,original.CurrentHeight,original.Active});
    }
    finally { scene.Destroy(); }
}
return new {Ready=true, Passed=passed, rows};

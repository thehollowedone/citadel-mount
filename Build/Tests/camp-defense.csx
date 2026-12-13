var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new {Ready=false};
var results = new List<object>();
foreach(var file in global::MountedPrefabs.WithTag("npc","deadlock"))
{
    var path=file.Path;
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        GameObject Spawn(string url,Vector3 pos)
        {
            var go=GameObject.Clone(PrefabFile.Load(url),new CloneConfig{Transform=new Transform(pos),StartEnabled=false});
            if (go.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true) is {} bot)
                bot.WeaponChoices=[];
            go.NetworkSpawn(true,null);
            return go;
        }
        var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Scale=new Vector3(1000,1000,32);
        floor.Center=Vector3.Down*16;
        var creature=Spawn(path,Vector3.Up*2).GetComponent<Deadlock.MountedPlantNpc>();
        if (!creature.IsValid()) continue;
        var hp=creature.Health;
        creature.Profile.Chance=0; // Special attacks have their own test with guaranteed selection.
        // A scratch Scene ticks normally under run_csharp, but the editor host is outside Play mode.
        if (!Game.IsPlaying) creature.Animator.PlayInEditor=true;
        var foe=Spawn("mount://deadlock/entities/npcs/trooper.prefab",new Vector3(74,0,2)).GetComponent<Sandbox.Npcs.BaseCombatNpc>();
        for(int i=0;i<210;i++) scene.GameTick(1f/60);
        var close=foe.Health;
        foe.WorldPosition=new Vector3(2500,0,2);
        var field=typeof(Deadlock.DeadlockAnimator).GetField("modelSpace",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        var pose=(field.GetValue(creature.Animator) as Transform[])?.ToArray();
        for(int i=0;i<140;i++) scene.GameTick(1f/60);
        var next=field.GetValue(creature.Animator) as Transform[];
        var changed=pose!=null && next!=null && !pose.SequenceEqual(next);
        results.Add(new {path,hp,creature.Profile.Key,creature.Profile.Damage,creature.Profile.MeleeDamage,creature.Profile.NoMelee,close,far=foe.Health,parameters=creature.Animator.ParameterNames.Count,looking=creature.Animation.IsLooking,changed,Game.IsPlaying});
    }
    catch(Exception ex){results.Add(new {path,error=ex.Message});}
    finally{scene.Destroy();}
}
return new{Ready=true,Version=mount.GetType().Assembly.GetName().Version?.ToString(),Results=results};

var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    // A flat stage far above the parked world; the lane is one track along +X.
    var floor=new GameObject(true,"Bot floor").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.WorldPosition=new Vector3(80000,0,7984);
    floor.Scale=new Vector3(200000,4000,32);
    var laneGo=new GameObject(true,"Bot lane");
    var routes=laneGo.Components.Create<Deadlock.DeadlockLaneRoutes>();
    routes.Tracks.Add(new Deadlock.DeadlockLaneRoutes.Track{Lane=0,NodeCount=2,
        Points=[new Vector3(600,0,8000),new Vector3(4000,0,8000)]});
    var heroGo=new GameObject(false,"Bot hero");
    heroGo.WorldPosition=new Vector3(400,0,8001);
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_abrams";
    var bot=heroGo.Components.Create<Deadlock.DeadlockHeroBot>();
    bot.BotEnabled=true;
    heroGo.Enabled=true;
    var trooperGo=GameObject.Clone(PrefabFile.Load(Deadlock.DeadlockMounts.Path("entities/npcs/trooper.prefab")),
        new CloneConfig{Transform=new Transform(new Vector3(1100,0,8001)),StartEnabled=false});
    var npc=trooperGo.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true);
    if(npc!=null)npc.WeaponChoices=[]; // A dummy: the check watches the bot's fire, not the trooper's.
    trooperGo.NetworkSpawn(true,null);
    var trooper=trooperGo.GetComponent<Deadlock.MountedLaneTrooper>();
    if(trooper==null)return new{Ready=true,Passed=false,reason="no trooper"};
    // The harness has no match to hand out a team; the internal assignment is what MapTeam carries.
    var assign=typeof(Deadlock.MountedLaneTrooper).GetMethod("AssignLane",System.Reflection.BindingFlags.Instance|
        System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
    if(assign==null)return new{Ready=true,Passed=false,reason="no AssignLane"};
    assign.Invoke(trooper,new object[]{routes,0,3});
    void Tick(int n)
    {
        for(int i=0;i<n;i++)
        {
            // The host route from DeadlockHero.OnUpdate: the bot's input, then the hero's simulate.
            hero.Simulate(bot.BuildInput(hero),1f/60);
            scene.GameTick(1f/60);
        }
    }
    Tick(3);
    if(hero.Data==null||hero.Data.Primary==null||!hero.Controller.IsValid())
        return new{Ready=false,hero=hero.Hero};
    var startX=hero.WorldPosition.x;
    var startHealth=trooper.Health;
    Tick(300);
    var endX=hero.WorldPosition.x;
    var endHealth=trooper.Health;
    // The lane's walk direction is +X from the spawn, and the trooper started in open sight ahead of it.
    bool moved=endX>startX+100;
    bool fired=endHealth<startHealth;
    return new{Ready=true,Passed=moved&&fired,moved,fired,startX,endX,startHealth,endHealth,
        primaryRange=hero.Data.Primary.Range,reaction=bot.ReactionDelay};
}
finally{scene.Destroy();}

var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new {Ready=false};
var actors=new[]{"bellkeeper","bellkeeper_rival","stormweaver","stormweaver_rival"};
var listed=global::MountedPrefabs.WithTag("npc","deadlock").Select(x=>x.Path).ToHashSet();
string PathFor(string name)=>"mount://deadlock/entities/npcs/"+name+".prefab";
var missing=actors.Where(name=>!listed.Contains(PathFor(name))).ToArray();
if (missing.Length>0) return new {Ready=false,missing};
var rows=new List<object>();
foreach(var name in actors)
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var floor=new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Center=Vector3.Down*16;
        floor.Scale=new Vector3(2500,2500,32);
        Sandbox.Npcs.BaseCombatNpc Add(string slug,Vector3 pos)
        {
            var prefab=PrefabFile.Load(PathFor(slug));
            var go=GameObject.Clone(prefab,new CloneConfig{Transform=new Transform(pos),StartEnabled=false});
            var npc=go.GetComponent<Sandbox.Npcs.BaseCombatNpc>(true);
            // Isolate the ability from Sandbox equipment damage.
            npc.WeaponChoices=[];
            go.NetworkSpawn(true,null);
            return npc;
        }
        void Step(int frames){for(int f=0;f<frames;f++)scene.GameTick(1f/60);}
        var support=name.StartsWith("bellkeeper");
        var rival=name.EndsWith("rival");
        var slug=support!=rival?"trooper_ally":"trooper";
        var caster=Add(name,new Vector3(0,0,2));
        var a=Add(slug,new Vector3(200,0,2));
        var b=Add(slug,new Vector3(205,105,2));
        var distant=Add(slug,new Vector3(1200,0,2));
        var wall=new GameObject(true,"Wall").Components.Create<BoxCollider>();
        wall.Static=true;
        wall.Center=new Vector3(95,20,110);
        wall.Scale=new Vector3(20,600,220);
        Step(5);
        if(support){a.Health=25;b.Health=80;distant.Health=10;}
        Step(120);
        var blocked=a.Health;
        wall.Enabled=false;
        Step(85);
        var first=a.Health;
        var second=b.Health;
        Step(35);
        var cooling=a.Health;
        Step(255);
        rows.Add(new{name,blocked,first,second,cooling,later=a.Health,far=distant.Health,own=caster.Health,cap=a.MaxHealth});
    }
    finally{scene.Destroy();}
}
return new {Ready=true,Version=mount.GetType().Assembly.GetName().Version?.ToString(),Rows=rows};

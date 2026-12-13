var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
var results = new List<object>();
foreach(var file in mount.GetAll(Sandbox.Mounting.ResourceType.PrefabFile).Where(x=>x.Path.Contains("/breakables/") || x.Tags.Contains("weapon") || x.Tags.Contains("npc")))
{
    var scene = new Scene();
    var path = file.Path;
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject(true,"Floor").Components.Create<BoxCollider>();
        floor.Static=true;
        floor.Scale=new Vector3(3000,3000,32);
        floor.Center=Vector3.Down*16;
        void Step(int frames) { for(int i=0;i<frames;i++) scene.GameTick(1f/60); }
        var prefab=PrefabFile.Load(path);
        var obj=GameObject.Clone(prefab,new CloneConfig {Transform=new Transform(Vector3.Up*8),StartEnabled=false});
        obj.NetworkSpawn(true,null);
        Step(3);
        if (obj.GetComponent<Prop>() is {} prop)
        {
            var health=prop.Health;
            var pieces=prop.Model.GetData<Sandbox.ModelEditor.Nodes.ModelBreakPiece[]>()?.Length;
            var broken=false;
            prop.OnPropBreak+=()=>broken=true;
            ((Component.IDamageable)prop).OnDamage(new DamageInfo { Damage=2f, Position=prop.WorldPosition, Attacker=floor.GameObject });
            Step(5);
            results.Add(new {path,health,pieces,broken,destroyed=!obj.IsValid()});
        }
        else if(obj.GetComponent<BaseCombatWeapon>() is {} weapon)
        {
            var scale = obj.GetComponentInChildren<ModelRenderer>(true)?.LocalScale.ToString();
            var pos=obj.WorldPosition.ToString();
            Step(65);
            var time=typeof(BaseCombatWeapon).GetProperty("NextPrimaryFire",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            var before=time?.GetValue(weapon)?.ToString();
            weapon.FirePrimary();
            var after=time?.GetValue(weapon)?.ToString();
            var playerObj=new GameObject(true,"Inventory test");
            var player=playerObj.Components.Create<global::Player>();
            var inv=playerObj.Components.Create<global::PlayerInventory>();
            inv.Player=player;
            var pickup=inv.Pickup(GameObject.GetPrefab(path),false);
            var equipped=inv.Weapons.FirstOrDefault();
            if(equipped.IsValid()) inv.Switch(equipped,true);
            results.Add(new {path,pos,scale,before,after,pickup,held=equipped?.IsHeld,active=inv.ActiveWeapon?.DisplayName,
                        size=obj.GetComponent<BoxCollider>(true)?.Scale.ToString(), heldModel=equipped?.GetComponentInChildren<ModelRenderer>(true)?.GameObject.Enabled,
                        count=inv.Weapons.Count(),controls=equipped?.GetComponent<global::WeaponControls>(true)!=null});
        }
        else if(obj.GetComponent<Sandbox.Npcs.BaseNpc>() is {} npc)
        {
            var skin=npc.Renderer;
            var start=obj.WorldPosition;
            var t0=skin.Sequence.Time;
            Step(120);
            results.Add(new {path,active=npc.Active,health=npc.Health,move=(obj.WorldPosition-start).ToString(),clip=skin.Sequence.Name,t0,t1=skin.Sequence.Time,
                bones=skin.Model.Bones.AllBones.Select(x=>x.Name).Where(x=>x.ToLower().Contains("hand") || x.ToLower().Contains("hold")).ToArray(),
                items=obj.GetComponentsInChildren<BaseCombatWeapon>(true).Select(x=>x.DisplayName).ToArray()});
        }
        else results.Add(new{path,error="No active gameplay component"});
    }
    catch(Exception e) {results.Add(new {path,error=e.ToString()});}
    finally {scene.Destroy();}
}
return new {Host=Networking.IsHost,Results=results};

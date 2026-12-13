var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Learn book").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/60);}
    var fx=scene.GetAllComponents<Deadlock.DeadlockParticleEffect>().Single(e=>
        e.Particle?.ResourcePath?.EndsWith("hideout/learn_floating_book_model.vpcf")==true);
    var eye=new GameObject(true,"Reader");
    eye.Components.Create<CameraComponent>();
    eye.WorldPosition=fx.WorldPosition+new Vector3(-150,-30,10);
    eye.WorldRotation=Rotation.LookAt(fx.WorldPosition-eye.WorldPosition);
    Tick(6);
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
    object Field(object o,string k)=>o.GetType().GetField(k,flags).GetValue(o);
    var renderer=((System.Collections.IEnumerable)Field(Field(fx,"renderer"),"renderers"))
        .Cast<object>().Single(r=>r.GetType().Name=="RenderSceneModels");
    var instances=(List<SceneModel>[])Field(renderer,"_instances");
    var book=instances.SelectMany(p=>p).Single();
    Vector3 Bone(string name)=>book.GetBoneWorldTransform(book.Model.Bones.GetBone(name).Index).Position;
    var opening=book.CurrentSequence.Name=="shop_book_open";
    var initial=book.Transform.Scale.x;
    Tick(69);
    var floating=book.CurrentSequence.Name=="shop_book_float";
    var size=book.Transform.Scale.x;
    var separation=Bone("front_cover_0").Distance(Bone("back_cover_0"));
    var root=Bone("book_0");
    Tick(60);
    var travel=root.Distance(Bone("book_0"));
    var aligned=book.Transform.Position.Distance(fx.WorldPosition)<.1f;
    var visible=book.RenderingEnabled && book.CurrentSequence.Name=="shop_book_float";
    map.Enabled=false;
    Tick(2);
    var disposed=!book.IsValid();
    return new{Ready=true,Passed=opening && floating && initial<size && Math.Abs(size-1.25f)<.02f &&
        separation>6 && travel>.1f && visible && aligned && disposed,
        opening,floating,initial,size,separation,travel,visible,aligned,disposed};
}
finally{scene.Destroy();}

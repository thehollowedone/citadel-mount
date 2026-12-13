var mount=await Sandbox.Mounting.Directory.Mount("deadlock");
if(mount?.IsMounted!=true) return new {Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var list=Deadlock.DeadlockHero.AvailableHeroes?.Invoke();
    if(list==null || list.Length<2)return new {Ready=false,error="No playable definitions"};
    var floor=new GameObject(true,"Stage").Components.Create<BoxCollider>();
    floor.Static=true;
    floor.Center=Vector3.Down*8;
    floor.Scale=new Vector3(800,800,16);
    var go=new GameObject(false,"Test actor");
    var hero=go.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    go.Enabled=true;
    scene.GameTick(1f/60);
    var prior=hero.Hero;
    bool invalid=!hero.SelectHero("../invalid") && hero.Hero==prior;
    var options=list.Select(x=>(x.Name,x.Title,data:Deadlock.DeadlockHeroData.Load(x.Name))).ToArray();
    var playable=options.Where(x=>x.data?.Primary is {Damage:>0,Capacity:>1} && x.data.Signatures.Any(s=>s?.Cooldown>1)).ToArray();
    if(playable.Length==0)return new {Ready=false,count=list.Length,error="No loadouts"};
    var choice=playable.First(x=>x.Name!=prior);
    bool selected=hero.SelectHero(choice.Title)&&hero.Hero==choice.Name&&hero.Body.IsValid()&&hero.Animator.IsValid();
    var target=new GameObject(true,"Target");
    target.WorldPosition=Vector3.Forward*175+Vector3.Up*60;
    var shape=target.Components.Create<BoxCollider>();
    shape.Static=true;
    shape.Scale=new Vector3(20,130,110);
    var dummy=target.Components.Create<Deadlock.DeadlockPracticeTarget>();
    dummy.Capacity=10000;
    var wall=new GameObject(true,"Wall").Components.Create<BoxCollider>();
    wall.Static=true;
    wall.WorldPosition=target.WorldPosition-Vector3.Forward*80;
    wall.Scale=shape.Scale;
    scene.GameTick(1f/60);
    void Step(bool attack=false,int signature=0,bool reload=false) => hero.Simulate(
        new Deadlock.DeadlockHero.HeroInput{PrimaryHeld=attack,Signature=signature,Reload=reload},1f/60);
    Step(true);
    bool blocked=dummy.DamageTaken==0 && hero.PrimaryUses==1 && hero.Aim(500).GameObject==wall.GameObject;
    wall.Enabled=false;
    scene.GameTick(1f/60);
    for(int i=0;i<Math.Ceiling(hero.Data.Primary.Interval*60)+1;i++)Step();
    Step(true);
    Step(true);
    bool hit=dummy.DamageTaken>0 && hero.PrimaryUses==2;
    int slot=Array.FindIndex(hero.Data.Signatures.ToArray(),s=>s?.Cooldown>1)+1;
    int calls=0;
    hero.ActivateSignature=(skill,trace)=>++calls>1;
    for(int i=0;i<Math.Ceiling(hero.Data.Primary.Interval*60)+1;i++)Step();
    Step(signature:slot);Step(signature:slot);Step(signature:slot);
    bool cooldown=calls==2;
    Step(reload:true);
    for(int i=0;i<95;i++)Step();
    bool loaded=hero.Remaining==hero.Data.Primary.Capacity;
    bool swapped=hero.SelectHero(prior) && hero.PrimaryUses==0;
    return new {Ready=true,Passed=selected&&invalid&&blocked&&hit&&cooldown&&loaded&&swapped,
        invalid,selected,blocked,hit,cooldown,loaded,swapped,count=list.Length,profiles=playable.Length,
        damage=dummy.DamageTaken,choice.Name,calls};
}
finally{scene.Destroy();}

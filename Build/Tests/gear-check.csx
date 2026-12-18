var mount=await Sandbox.Mounting.Directory.Mount(Deadlock.DeadlockMounts.Ident);
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Gear shop").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_hideout";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
    Tick(3);
    var store=scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
    var shop=store.Shops.FirstOrDefault(s=>s.Active&&s.IsShop&&s.ShopAudio.IsValid());
    if(shop==null||!store.IsHideout)return new{Ready=true,Passed=false,shops=store.Shops.Count,hideout=store.IsHideout};
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var center=shop.WorldTransform.PointToWorld(shop.Volume.LocalBounds.Center);
    var heroGo=new GameObject(false,"Buyer");
    heroGo.WorldPosition=center;
    var hero=heroGo.Components.Create<Deadlock.DeadlockHero>();
    hero.StartAtSpawnPoint=false;
    hero.Hero="hero_abrams";
    heroGo.Enabled=true;
    Tick(30);
    if(hero.Data?.Primary is not { Capacity:>0,Damage:>0 } primary)
        return new{Ready=true,Passed=false,primary=hero.Data?.Primary!=null};
    var type=hero.GetType();
    float Gear(string name)=>(float)type.GetField(name,flags).GetValue(hero);
    bool Buy(string key)=>store.TryBuy(shop,heroGo,key);
    bool Sell(string key)=>store.TrySell(shop,heroGo,key);
    // One listing per stat family, priced so the cheapest stays first when values tie.
    Deadlock.DeadlockStore.Listing Pick(string stat)=>store.ShopItems
        .Where(i=>i.Bonuses.ContainsKey(stat)).OrderBy(i=>i.Price).FirstOrDefault();
    var fire=Pick("BonusFireRate");
    var flat=Pick("BonusClipSize");
    var percent=Pick("BonusClipSizePercent");
    if(fire==null||flat==null||percent==null)
        return new{Ready=true,Passed=false,fire=fire!=null,flat=flat!=null,percent=percent!=null,
            listings=store.ShopItems.Count};
    int capacity=hero.LoadedCapacity;
    bool stock=capacity==primary.Capacity&&hero.Remaining==capacity&&Gear("GearFireRate")==0f&&
        Gear("GearClipBonus")==0f&&Gear("GearClipPercent")==0f;
    // BonusFireRate lands on the hero and quickens the fired interval by the same percent.
    bool bought=Buy(fire.Key);
    float rate=Gear("GearFireRate");
    Tick(2);
    hero.Simulate(new Deadlock.DeadlockHero.HeroInput{PrimaryHeld=true},1f/60);
    float interval=(float)type.GetField("actionDelay",flags).GetValue(hero);
    float expectedInterval=primary.Interval/(1+rate*.01f);
    bool quick=bought&&MathF.Abs(rate-fire.Bonuses["BonusFireRate"])<.001f&&hero.PrimaryUses==1&&
        MathF.Abs(interval-expectedInterval)<.001f&&interval<primary.Interval;
    // BonusClipSize adds flat rounds; a second fire-rate item stacks onto the first.
    bool expanded=Buy(flat.Key)&&MathF.Abs(Gear("GearFireRate")-rate-flat.Bonuses.GetValueOrDefault("BonusFireRate"))<.001f&&
        hero.LoadedCapacity==(int)MathF.Ceiling(MathF.Max(1,capacity+flat.Bonuses["BonusClipSize"])*(1+Gear("GearClipPercent")*.01f));
    // BonusClipSizePercent multiplies the stocked capacity, flat bonus included.
    bool percented=Buy(percent.Key)&&MathF.Abs(Gear("GearClipPercent")-percent.Bonuses["BonusClipSizePercent"])<.001f&&
        hero.LoadedCapacity==(int)MathF.Ceiling(MathF.Max(1,capacity+flat.Bonuses["BonusClipSize"])*(1+percent.Bonuses["BonusClipSizePercent"]*.01f));
    // Selling unwinds each family in turn.
    bool unwound=Sell(flat.Key)&&hero.LoadedCapacity==(int)MathF.Ceiling(MathF.Max(1,capacity)*(1+percent.Bonuses["BonusClipSizePercent"]*.01f))&&
        MathF.Abs(Gear("GearFireRate")-rate)<.001f&&
        Sell(percent.Key)&&hero.LoadedCapacity==capacity&&
        Sell(fire.Key)&&Gear("GearFireRate")==0f&&hero.LoadedCapacity==capacity;
    // The stock catalog still equips a hero: Extra Health raises and restores the maximum.
    var health=store.Catalog.Single(i=>i.Key=="upgrade_health");
    var vital=hero.MaxHealth;
    bool vitalized=Buy(health.Key)&&hero.MaxHealth==vital+health.Primary&&
        Sell(health.Key)&&hero.MaxHealth==vital;
    Tick(3);
    return new{Ready=true,Passed=stock&&quick&&expanded&&percented&&unwound&&vitalized,
        stock,quick,expanded,percented,unwound,vitalized,
        fire.Key,fireValue=fire.Bonuses["BonusFireRate"],rate,interval,expectedInterval,primary.Interval,
        flat.Key,flatValue=flat.Bonuses["BonusClipSize"],percent.Key,percentValue=percent.Bonuses["BonusClipSizePercent"],
        capacity,uses=hero.PrimaryUses,vital,health.Primary};
}
finally{scene.Destroy();}

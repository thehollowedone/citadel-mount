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
    hero.Hero="hero_atlas";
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
    int primaryCapacity=primary.Capacity;
    int remaining=hero.Remaining;
    float clipBonus=Gear("GearClipBonus");
    float clipPercent=Gear("GearClipPercent");
    bool stock=capacity==primaryCapacity&&remaining==capacity&&Gear("GearFireRate")==0f&&
        clipBonus==0f&&clipPercent==0f;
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
    bool boughtFlat=Buy(flat.Key);
    float stackedRate=Gear("GearFireRate");
    float flatClipPercent=Gear("GearClipPercent");
    int flatCapacity=hero.LoadedCapacity;
    int expectedFlat=(int)MathF.Ceiling(MathF.Max(1,capacity+flat.Bonuses["BonusClipSize"])*(1+flatClipPercent*.01f));
    bool expanded=boughtFlat&&MathF.Abs(stackedRate-rate-flat.Bonuses.GetValueOrDefault("BonusFireRate"))<.001f&&
        flatCapacity==expectedFlat;
    // BonusClipSizePercent multiplies the stocked capacity, flat bonus included.
    bool boughtPercent=Buy(percent.Key);
    float percentGear=Gear("GearClipPercent");
    int percentCapacity=hero.LoadedCapacity;
    int expectedPercent=(int)MathF.Ceiling(MathF.Max(1,capacity+flat.Bonuses["BonusClipSize"])*(1+percent.Bonuses["BonusClipSizePercent"]*.01f));
    bool percented=boughtPercent&&MathF.Abs(percentGear-percent.Bonuses["BonusClipSizePercent"])<.001f&&
        percentCapacity==expectedPercent;
    // Selling unwinds each family in turn.
    bool soldFlat=Sell(flat.Key);
    int unwoundCapacity=hero.LoadedCapacity;
    int expectedUnwound=(int)MathF.Ceiling(MathF.Max(1,capacity)*(1+percent.Bonuses["BonusClipSizePercent"]*.01f));
    bool unwound=soldFlat&&unwoundCapacity==expectedUnwound&&
        MathF.Abs(Gear("GearFireRate")-rate)<.001f&&
        Sell(percent.Key)&&hero.LoadedCapacity==capacity&&
        Sell(fire.Key)&&Gear("GearFireRate")==0f&&hero.LoadedCapacity==capacity;
    // The stock catalog still equips a hero: Extra Health raises and restores the maximum.
    var health=store.Catalog.Single(i=>i.Key=="upgrade_health");
    var vital=hero.MaxHealth;
    bool vitalized=Buy(health.Key)&&hero.MaxHealth==vital+health.Primary&&
        Sell(health.Key)&&hero.MaxHealth==vital;
    // The resists and damage multipliers the gear surface carries: buy the cheapest passive that grants each,
    // read the hero field, then sell it back to zero.
    Deadlock.DeadlockStore.Listing Passive(string stat)=>store.ShopItems
        .Where(i=>!i.Active&&i.Bonuses.ContainsKey(stat)&&i.Bonuses[stat]!=0).OrderBy(i=>i.Price).FirstOrDefault();
    var lands=new List<object>();
    bool Landed(string stat,string field,float scale=1f)
    {
        var item=Passive(stat);
        if(item==null){lands.Add(new{stat,field,item=(string)null});return false;}
        float before=Gear(field);
        bool bought=Buy(item.Key);
        float after=Gear(field);
        float expected=before+item.Bonuses[stat]*scale;
        bool ok=bought&&MathF.Abs(after-expected)<.001f;
        bool sold=ok&&Sell(item.Key);
        float back=Gear(field);
        lands.Add(new{stat,field,item=item.Key,bonus=item.Bonuses[stat],before,after,expected,back,bought,ok,sold});
        return sold&&MathF.Abs(back-before)<.001f;
    }
    bool resisted=Landed("BulletResist","GearBulletResist")&&Landed("TechResist","GearTechResist")&&
        Landed("MeleeResistPercent","GearMeleeResist");
    bool resists=Landed("StatusResistancePercent","GearStatusResist")&&Landed("SlowResistancePercent","GearSlowResist");
    bool damage=Landed("BonusDamagePercent","GearAllDamagePercent")&&Landed("BonusBulletSpeedPercent","GearBulletSpeedPercent")&&
        Landed("MeleeDamagePercent","GearMeleeDamage");
    bool cooldowns=Landed("UltimateCooldownReduction","GearUltCooldownReduction");
    Tick(3);
    return new{Ready=true,Passed=stock&&quick&&expanded&&percented&&unwound&&vitalized&&resisted&&resists&&damage&&cooldowns,
        stock,quick,expanded,percented,unwound,vitalized,resisted,resists,damage,cooldowns,
        fireKey=fire.Key,fireValue=fire.Bonuses["BonusFireRate"],rate,interval,expectedInterval,primaryInterval=primary.Interval,
        flatKey=flat.Key,flatValue=flat.Bonuses["BonusClipSize"],percentKey=percent.Key,percentValue=percent.Bonuses["BonusClipSizePercent"],
        capacity,primaryCapacity,remaining,clipBonus,clipPercent,
        stackedRate,flatCapacity,expectedFlat,percentGear,percentCapacity,expectedPercent,unwoundCapacity,expectedUnwound,
        uses=hero.PrimaryUses,vital,healthPrimary=health.Primary,lands};
}
finally{scene.Destroy();}

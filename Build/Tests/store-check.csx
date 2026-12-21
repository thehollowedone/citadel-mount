var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var rows=new List<object>();
var ok=true;
foreach(var name in new[]{"dl_hideout","dl_midtown"})
{
    var scene=new Scene();
    try
    {
        using var scope=scene.Push();
        var map=new GameObject(true,"Store check").Components.Create<Deadlock.DeadlockMap>();
        map.MapName=name;map.SpawnHero="";map.LoadMap();
        void Tick(int n){for(int i=0;i<n;i++)scene.GameTick(1f/30);}
        Tick(3);
        var store=scene.GetAllComponents<Deadlock.DeadlockStore>().Single();
        var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
        var catalog=store.Catalog.Select(i=>new{i.Key,i.Title,i.IconPath,i.Category,i.ShowDescription,i.Price,i.Primary,i.Secondary}).ToArray();
        var teams=store.Shops.Select(s=>s.ShopTeam).ToArray();
        var shop=store.Shops.FirstOrDefault(s=>s.Active && s.ShopTeam!=3 && s.ShopAudio.IsValid());
        if(shop==null || catalog.Length!=4)return new{Ready=true,Passed=false,name,teams,catalog};
        var type=Game.TypeLibrary.GetType<Component>("Player");
        var at=shop.WorldTransform.PointToWorld(shop.Volume.LocalBounds.Center);
        var player=GameObject.Clone(PrefabFile.Load("prefabs/engine/player.prefab"),
            new CloneConfig{StartEnabled=false,Transform=new Transform(at)});
        var stock=player.Components.Get(type.TargetType,FindMode.Enabled|FindMode.Disabled|FindMode.InSelf);
        foreach(var c in player.GetComponentsInChildren<Component>(true))
            if(c!=stock && c is not PlayerController and not Rigidbody and not SkinnedModelRenderer and not Collider and not Sandbox.Movement.MoveModeWalk)c.Enabled=false;
        player.Enabled=true;
        Tick(3);
        var pc=player.GetComponent<PlayerController>();
        pc.Body.Gravity=false;
        var speed=pc.RunSpeed;
        float Max()=>(float)type.GetProperty("MaxHealth").GetValue(stock);
        type.GetProperty("MaxHealth").SetValue(stock,100f);
        type.GetProperty("Health").SetValue(stock,80f);
        const string health="upgrade_health", boots="upgrade_sprint_booster", ammo="upgrade_clip_size";
        var cueField=shop.ShopAudio.GetType().GetField("cue",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        bool tradeAudio=true;
        bool Trade(string key,bool sell){
            var prior=cueField.GetValue(shop.ShopAudio);
            var result=sell?store.TrySell(shop,player,key):store.TryBuy(shop,player,key);
            var next=cueField.GetValue(shop.ShopAudio);
            tradeAudio &= result ? next is SoundHandle { IsPlaying:true } && !ReferenceEquals(prior,next) : ReferenceEquals(prior,next);
            return result;
        }
        bool Buy(string key)=>Trade(key,false);
        bool Sell(string key)=>Trade(key,true);
        bool practice=name=="dl_hideout";
        // A mounted round opens on citadel_player_starting_gold 600 (DeadlockSouls.cs) while a tier-1 item
        // costs 800 (m_nItemPricePerTier), so a player cannot buy at the opening bell. These stages shop
        // from a wallet of one tier-1 purchase instead. BeginRound clears the round wallet, so the fixture
        // writes whichever wallet the ledger resolves at that moment and follows every round it opens.
        var accounts=typeof(Deadlock.DeadlockSoulLedger)
            .GetProperty("Accounts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        void SetWallet(GameObject pawn,int souls)
        {
            if(accounts?.GetValue(ledger) is System.Collections.Generic.Dictionary<Guid,int> wallet)
                wallet[pawn.Network.Owner?.Id ?? pawn.Id]=souls;
        }
        const int TierOne=800;
        SetWallet(player,practice?0:TierOne);
        int opening=ledger.Balance(player);
        bool allowance=ledger.Balance(player)==opening && store.IsHideout==practice;
        var failedListings=new List<string>();
        bool trading=!Sell(health) && !Sell("invalid") && store.ItemValue(player)==0;
        var regen=store.ShopItems.Where(i=>i.Bonuses.ContainsKey("BonusHealthRegen") && !i.Active)
            .OrderBy(i=>i.Price).FirstOrDefault();
        float HealthNow()=>(float)type.GetProperty("Health").GetValue(stock);
        bool healing=regen!=null && (practice || regen.Price<=opening);
        float gain=0;
        if(healing && Buy(regen.Key)){
            float hp=HealthNow();
            Tick(30);
            gain=HealthNow()-hp;
            float idleRate=regen.Bonuses["BonusHealthRegen"]+regen.Bonuses.GetValueOrDefault("OutOfCombatHealthRegen");
            healing=Math.Abs(gain-Math.Min(Max()-hp,idleRate))<.01f;
            type.GetProperty("Health").SetValue(stock,Max()-.01f);
            Tick(3);
            healing &= HealthNow()==Max();
            healing &= Sell(regen.Key) && ledger.Balance(player)==opening;
            type.GetProperty("Health").SetValue(stock,80f);
            Tick(5);
            healing &= HealthNow()==80f;
        }else healing=false;
        ok &= healing;
        var restRate=store.Catalog.Single(i=>i.Key==boots).Secondary;
        bool resting=Buy(boots);
        // The health drop after selling regen happened with an empty inventory.
        // Buying boots must not clear that combat window.
        bool sprint=Math.Abs(pc.RunSpeed-speed)<.01f;
        // Every stage the sprint total passes through, so a miss reports the number, not just the verdict.
        var stages=new List<string>{$"start {pc.RunSpeed:0.##} want {speed:0.##}"};
        Tick(110);
        sprint &= Math.Abs(pc.RunSpeed-speed)<.01f && HealthNow()==80f;
        stages.Add($"outOfCombat {pc.RunSpeed:0.##} want {speed:0.##}");
        Tick(10);
        float priorRest=HealthNow();
        Tick(30);
        float rested=HealthNow();
        resting &= Math.Abs(rested-priorRest-restRate)<.01f;
        float bootsSpeed=speed+store.Catalog.Single(i=>i.Key==boots).Primary;
        sprint &= Math.Abs(pc.RunSpeed-bootsSpeed)<.01f;
        stages.Add($"boots {pc.RunSpeed:0.##} want {bootsSpeed:0.##}");
        var movement=scene.GetAllComponents<Deadlock.DeadlockBridge>().FirstOrDefault()?.Items.Single(i=>i.Name=="movement_powerup_pickup");
        var boost=new GameObject(false,"Sprint overlap");
        if(movement!=null)
        {
            var effect=boost.Components.Create<Deadlock.DeadlockBridgeBonus>();
            effect.Spec=movement;
            effect.Pawn=player;
            boost.Enabled=true;
            sprint &= pc.RunSpeed>bootsSpeed;
            stages.Add($"bridgeBonus {pc.RunSpeed:0.##} want > {bootsSpeed:0.##}");
        }
        type.GetProperty("Health").SetValue(stock,70f);
        Tick(115);
        float fightingSpeed=pc.RunSpeed;
        sprint &= Math.Abs(fightingSpeed-speed)<.01f;
        stages.Add($"fighting {fightingSpeed:0.##} want {speed:0.##}");
        boost.DestroyImmediate();
        sprint &= Math.Abs(pc.RunSpeed-speed)<.01f;
        stages.Add($"bonusGone {pc.RunSpeed:0.##} want {speed:0.##}");
        float interrupted=HealthNow();
        resting &= interrupted==70f;
        Tick(36);
        float resumed=HealthNow();
        sprint &= Math.Abs(pc.RunSpeed-bootsSpeed)<.01f;
        stages.Add($"resumed {pc.RunSpeed:0.##} want {bootsSpeed:0.##}");
        resting &= Math.Abs(resumed-70-restRate)<.15f;
        type.GetProperty("Health").SetValue(stock,Max());
        Tick(2);
        type.GetProperty("Health").SetValue(stock,60f);
        Tick(30);
        resting &= HealthNow()==60f;
        if(practice)
        {
            resting &= Buy(regen.Key);
            Tick(30);
            resting &= Math.Abs(HealthNow()-60-regen.Bonuses["BonusHealthRegen"])<.01f;
            resting &= Sell(regen.Key);
        }
        Tick(125);
        float afterRecovery=HealthNow();
        resting &= afterRecovery>60;
        using(var attack=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-300,()=>Input.SetAction("Attack1",true),"Shop test","Interrupt recovery"))
            Tick(1);
        Input.Clear("Attack1");
        Input.SetLastAction("Attack1",false);
        Tick(30);
        resting &= HealthNow()==afterRecovery;
        sprint &= Math.Abs(pc.RunSpeed-speed)<.01f;
        Tick(125);
        float beforeSale=HealthNow();
        resting &= beforeSale>afterRecovery;
        sprint &= Math.Abs(pc.RunSpeed-bootsSpeed)<.01f;
        resting &= Sell(boots);
        sprint &= Math.Abs(pc.RunSpeed-speed)<.01f;
        stages.Add($"sold {pc.RunSpeed:0.##} want {speed:0.##}");
        if(!sprint)return new{Ready=true,Passed=false,name,speed,bootsSpeed,fightingSpeed,stages};
        Tick(5);
        resting &= HealthNow()==beforeSale && ledger.Balance(player)==opening;
        if(!resting)return new{Ready=true,Passed=false,name,restRate,rested,interrupted,resumed,afterRecovery,beforeSale};
        type.GetProperty("Health").SetValue(stock,80f);
        if(practice)
        {
            // Every listing works at zero souls. A sale cannot mint currency.
            foreach(var item in store.ShopItems)
            {
                if(!Buy(item.Key) || Buy(item.Key) || store.ItemValue(player)!=item.Price ||
                   !Sell(item.Key) || Sell(item.Key) || store.ItemValue(player)!=0 || ledger.Balance(player)!=0)
                    failedListings.Add(item.Key);
            }
            var hpItems=store.ShopItems.Where(i=>i.Bonuses.ContainsKey("BonusHealth")).OrderByDescending(i=>i.Tier).Take(2).ToArray();
            trading &= hpItems.Length==2 && Buy(hpItems[0].Key) && Buy(hpItems[1].Key) &&
                Max()==100+hpItems.Sum(i=>i.Bonuses["BonusHealth"]) &&
                Sell(hpItems[0].Key) && Max()==100+hpItems[1].Bonuses["BonusHealth"] &&
                Sell(hpItems[1].Key) && Max()==100;
            var recipe=store.ShopItems.First(i=>i.Components.Length==1 &&
                store.ShopItems.Any(p=>p.Key==i.Components[0] && p.Components.Length==0));
            var part=store.ShopItems.Single(i=>i.Key==recipe.Components[0]);
            var batch=store.ShopItems.Where(i=>i.Components.Length==0 && i.Key!=part.Key).Prepend(part).Take(13).ToArray();
            trading &= failedListings.Count==0 && batch.Length==13 && batch.Take(12).All(i=>Buy(i.Key)) &&
                !Buy(batch[12].Key) && store.Items(player).Length==12 && store.ItemValue(player)==batch.Take(12).Sum(i=>i.Price);
            trading &= Buy(recipe.Key) && !Buy(recipe.Key) && !Sell(part.Key) &&
                store.Items(player).SequenceEqual(batch.Take(12).Select(i=>i==part?recipe.Key:i.Key)) &&
                store.ItemValue(player)==batch.Take(12).Sum(i=>i.Price)-part.Price+recipe.Price &&
                ledger.Balance(player)==0 && Sell(recipe.Key);
            foreach(var item in batch.Skip(1).Take(11))trading &= Sell(item.Key);
            trading &= store.Items(player).Length==0 && Max()==100 && Math.Abs(pc.RunSpeed-speed)<.01f &&
                (float)type.GetProperty("Health").GetValue(stock)==80f && ledger.Balance(player)==0;
        }
        string upgradeKey=null;
        if(!practice)
        {
            ledger.BeginRound();
            SetWallet(player,opening);
            bool Usable(Deadlock.DeadlockStore.Listing i)=>i.Key==health || i.Key==boots ||
                i.Bonuses.Keys.Any(k=>k=="BonusHealth" || k=="BonusSprintSpeed" || k=="BonusHealthRegen" || k=="OutOfCombatHealthRegen");
            var upgrade=store.ShopItems.OrderBy(i=>i.Price).First(i=>Usable(i) && i.Components.Length==1 &&
                store.ShopItems.Any(p=>p.Key==i.Components[0] && Usable(p) && p.Price==opening));
            upgradeKey=upgrade.Key;
            var component=upgrade.Components[0];
            bool upgraded=Buy(component) && !Buy(upgradeKey) && ledger.Balance(player)==0 &&
                store.Items(player).SequenceEqual(new[]{component});
            upgraded &= Deadlock.DeadlockSouls.Emit(player,player,upgrade.Price-opening);
            Tick(30);
            upgraded &= Buy(upgradeKey) && ledger.Balance(player)==0 && !Sell(component) &&
                store.Items(player).SequenceEqual(new[]{upgradeKey}) && store.ItemValue(player)==upgrade.Price;
            upgraded &= Sell(upgradeKey) && ledger.Balance(player)==upgrade.Price && Buy(component);
            player.WorldPosition=at+Vector3.Up*2000;
            Tick(5);
            player.WorldPosition=at;
            Tick(5);
            upgraded &= Buy(upgradeKey) && ledger.Balance(player)==0 && Sell(upgradeKey) &&
                ledger.Balance(player)==upgrade.Price-opening/2 && !Sell(upgradeKey);
            if(!upgraded)return new{Ready=true,Passed=false,upgradeKey,component,upgrade.Price,funds=ledger.Balance(player),slots=store.Items(player)};
            ledger.EndRound();
        }
        ledger.BeginRound();
        SetWallet(player,opening);
        allowance &= ledger.Balance(player)==opening && Buy(health)==(opening>0);
        ledger.BeginRound();
        bool poor=ledger.Balance(player)==0 && !Buy(boots);
        ledger.EndRound();
        allowance &= ledger.Balance(player)==opening && store.Items(player).Length==0;
        type.GetProperty("Health").SetValue(stock,80f);
        var grant=Deadlock.DeadlockSouls.Emit(player,player,2400-opening);
        Tick(26);
        var before=ledger.Balance(player);
        var entered=shop.Inside;
        bool rejected=!Buy("invalid") && (practice || !Buy(ammo));
        var team=shop.ShopTeam;
        shop.ShopTeam=3;
        rejected &= !Buy(health);
        shop.ShopTeam=team;
        var other=store.Shops.FirstOrDefault(s=>s!=shop);
        if(other!=null) rejected &= !store.TryBuy(other,player,health);
        var bridge=scene.GetAllComponents<Deadlock.DeadlockBridge>().FirstOrDefault();
        if(bridge!=null)
        {
            var spec=bridge.Items.Single(i=>i.Name=="survival_powerup_pickup");
            var go=new GameObject(false,"Temporary boost");
            var effect=go.Components.Create<Deadlock.DeadlockBridgeBonus>();
            effect.Spec=spec;effect.Pawn=player;
            go.Enabled=true;
            rejected &= Max()==300;
            var bought=Buy(health);
            go.Enabled=false;
            rejected &= bought;
        }
        else rejected &= Buy(health);
        var raised=Max();
        int remaining=practice?2400:800;
        var purchased=raised==310 && !Buy(health) && Buy(boots) && pc.RunSpeed>speed &&
            ledger.Balance(player)==remaining && store.ItemValue(player)==1600 && store.Items(player).SequenceEqual(new[]{health,boots});
        if(practice)
        {
            shop.ShopTeam=3;
            trading &= !Sell(health);
            shop.ShopTeam=team;
            trading &= Sell(boots) && Max()==310 && Math.Abs(pc.RunSpeed-speed)<.01f && store.ItemValue(player)==800 && Buy(boots);
        }
        else
        {
            var receipts=(System.Collections.Generic.Dictionary<(Guid Account,string Key),(GameObject Pawn,Deadlock.DeadlockMapTrigger Shop,int Amount)>)
                store.GetType().GetField("refundable",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(store);
            var account=player.Network.Owner?.Id ?? player.Id;
            Tick(2);
            trading &= receipts.Count==2 && receipts.ContainsKey((account,health)) && receipts.ContainsKey((account,boots));
            trading &= Sell(boots) && !Sell(boots) && ledger.Balance(player)==remaining+800 &&
                Math.Abs(pc.RunSpeed-speed)<.01f && Buy(boots);
            player.WorldPosition=at+Vector3.Up*2000;
            Tick(5);
            trading &= receipts.Count==0 && !Sell(boots) && ledger.Balance(player)==remaining;
            player.WorldPosition=at;
            Tick(5);
            // Model a sale after the account switched pawns, before the next contact scan.
            var priorPawn=new GameObject(true,"Former buyer");
            receipts[(account,boots)]=(priorPawn,shop,800);
            trading &= Sell(boots) && receipts.Count==0 && ledger.Balance(player)==remaining+400 && !Sell(boots) && Buy(boots);
            priorPawn.DestroyImmediate();
            remaining-=400;
        }
        var labels=catalog.Select(i=>i.Title).SequenceEqual(new[]{"Extra Health","Sprint Boots","Extra Stamina","Extended Magazine"});
        var icons=catalog.Select(i=>i.IconPath).Distinct().Count()==4 && catalog.All(i=>
            i.IconPath?.StartsWith("mount://citadel/panorama/images/items/")==true &&
            Texture.Load(i.IconPath,false) is {IsValid:true,IsError:false,Width:>0,Height:>0});
        var camera=new GameObject(true,"Shop HUD check").Components.Create<CameraComponent>();
        camera.IsMainCamera=true;
        camera.WorldPosition=at+Vector3.Up*48;
        Tick(1);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        // Exercise the registered input hook before either stock or mounted updates run.
        var browsing=store.GetType().GetProperty("Browsing");
        var edge=store.GetType().GetField("menuClick",flags);
        var conflicts=new[]{"Score","View","Chat","Use","Reload","SlotPrev","SlotNext","Melee"}
            .Where(key=>Input.ActionNames.Contains(key,StringComparer.OrdinalIgnoreCase)).ToArray();
        bool CheckInput(bool open)
        {
            bool injected=false,observed=false;
            using var inject=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-300,()=>{
                browsing.SetValue(store,open);
                Input.SetLastAction("Attack1",false);
                Input.SetAction("Attack1",true);
                Input.SetLastAction("Attack2",true);
                Input.SetAction("Attack2",true);
                foreach(var key in conflicts) Input.SetAction(key,true);
                Input.SetAction("Jump",true);
                Input.MouseWheel=new Vector2(0,1);
                injected=Input.Pressed("Attack1") && Input.Down("Attack2") && conflicts.All(key=>Input.Down(key));
            },"Shop test","Inject click and held alternate");
            using var observe=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-150,()=>{
                var actions=Deadlock.DeadlockHero.HeroInput.FromActions();
                observed=(bool)edge.GetValue(store)==open && actions.Attack==!open &&
                    actions.PrimaryHeld==!open && Input.Down("Attack2")==!open &&
                    Input.Down("Jump") && Input.MouseWheel.y==(open?0:1) &&
                    conflicts.All(key=>Input.Down(key)==!open && !Input.Released(key)) &&
                    !Input.Released("Attack1") && !Input.Released("Attack2");
                browsing.SetValue(store,false);
                edge.SetValue(store,false);
                Input.MouseWheel=default;
                Input.Clear("Jump");
                foreach(var key in conflicts)
                {
                    Input.Clear(key);
                    Input.SetLastAction(key,false);
                }
                Input.Clear("Attack1");
                Input.Clear("Attack2");
                Input.SetLastAction("Attack1",false);
                Input.SetLastAction("Attack2",false);
            },"Shop test","Check gameplay input");
            Tick(1);
            return injected && observed;
        }
        var inputPass=CheckInput(false);
        var inputBlocked=CheckInput(true);
        var draw=store.GetType().GetMethod("DrawCatalog",flags);
        using var frame=new Sandbox.Bitmap(1600,900);
        var counts=store.ShopItems.GroupBy(i=>i.Category).Select(g=>new{g.Key,count=g.Count(),tiers=g.Select(i=>i.Tier).Distinct().Count()}).ToArray();
        var art=store.ShopArt.Count;
        var links=store.ShopItems.Count(i=>i.Components.Length>0);
        var browse=store.ShopItems.FirstOrDefault(i=>!i.Supported && i.Bonuses.Count==0 && i.Components.Length==0);
        var safe=browse!=null && (practice ? Buy(browse.Key) && Sell(browse.Key) : !Buy(browse.Key)) &&
            ledger.Balance(player)==remaining && store.ItemValue(player)==1600;
        var wells=new List<int>();
        var neighbor=store.GetType().GetMethod("Neighbor",flags);
        var pages=new List<int>();
        foreach(var section in new[]{0,2,1})
        {
            store.GetType().GetField("section",flags).SetValue(store,section);
            for(int i=0;i<3;i++)
            {
                Tick(1);
                draw.Invoke(store,new object[]{player,false,new Vector2(1600,900),null});
                scene.Camera.RenderToBitmap(frame,true);
            }
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"store-{name}-{section}-{mount.GetType().Assembly.GetName().Version}.png"),frame.ToPng());
            wells.Add(Contrast(560,211,24));
            var grid=(List<(Deadlock.DeadlockStore.Listing Item,Rect Card)>)store.GetType().GetField("cards",flags).GetValue(store);
            int Move(int from,int dx,int dy)=>(int)neighbor.Invoke(store,new object[]{from,dx,dy});
            var reachable=new HashSet<int>{0};
            var queue=new Queue<int>();
            queue.Enqueue(0);
            while(queue.Count>0)
            {
                int from=queue.Dequeue();
                foreach(var (dx,dy) in new[]{(1,0),(-1,0),(0,1),(0,-1)})
                {
                    int to=Move(from,dx,dy);
                    var delta=grid[to].Card.Center-grid[from].Card.Center;
                    if(to!=from && delta.x*dx+delta.y*dy<=0) throw new Exception("Shop focus moved backwards");
                    if(reachable.Add(to)) queue.Enqueue(to);
                }
            }
            int bottom=grid.FindLastIndex(c=>c.Item.Tier==1);
            if(grid[Move(bottom,0,1)].Item.Tier!=3 || Move(0,-1,0)!=0 || Move(0,1,0)!=1)
                throw new Exception($"Shop navigation crossed the wrong tier in section {section}");
            pages.Add(reachable.Count);
            if(reachable.Count!=grid.Count) throw new Exception($"Only {reachable.Count}/{grid.Count} cards reachable in section {section}");
        }
        int Contrast(int cx,int cy,int radius)
        {
            var sample=frame.GetPixel(cx-radius,cy-radius);
            var different=0;
            for(int y=cy-radius;y<cy+radius;y++)
            for(int x=cx-radius;x<cx+radius;x++)
            {
                var pixel=frame.GetPixel(x,y);
                if(Math.Abs(sample.r-pixel.r)+Math.Abs(sample.g-pixel.g)+Math.Abs(sample.b-pixel.b)>.15f)different++;
            }
            return different;
        }
        var filled=Contrast(68,641,22);
        // The empty slot sits beside the two equipped icons in the same panel row: further
        // left the panel edge is translucent, and the shelf behind it now shows through.
        var empty=Contrast(195,641,22);
        var highlight=frame.GetPixel(58,50);
        var menu=pages.Sum()==store.ShopItems.Count && counts.Length==3 && counts.All(c=>c.tiers==4) && links>0 && safe && art>=18 &&
            store.ShopItems.Count(i=>i.Supported)==4 && wells.All(n=>n>20) && filled>20 && empty<filled;
        camera.GameObject.DestroyImmediate();
        ledger.BeginRound();
        SetWallet(player,opening);
        var isolated=ledger.Balance(player)==opening && store.Items(player).Length==0 && Max()==100 && Math.Abs(pc.RunSpeed-speed)<.01f;
        ledger.EndRound();
        Tick(10);
        var restored=Max()==310 && pc.RunSpeed>speed && ledger.Balance(player)==remaining && store.Items(player).Length==2;
        store.Enabled=false;
        var clean=Max()==100 && Math.Abs(pc.RunSpeed-speed)<.01f && !Buy(health);
        type.GetProperty("Health").SetValue(stock,52f);
        store.Enabled=true;
        // Suppress the boots' timed recovery to isolate the maximum-health rebind.
        using(var combat=scene.AddHook(GameObjectSystem.Stage.StartUpdate,-300,()=>Input.SetAction("Attack1",true),"Shop test","Restore in combat"))
            Tick(10);
        Input.Clear("Attack1");
        Input.SetLastAction("Attack1",false);
        var noHeal=Max()==310 && (float)type.GetProperty("Health").GetValue(stock)==52f;
        if(practice)
            trading &= Sell(health) && Max()==100 && (float)type.GetProperty("Health").GetValue(stock)==1f &&
                Math.Abs(pc.RunSpeed-speed)<.01f && Sell(boots) && Math.Abs(pc.RunSpeed-speed)<.01f &&
                store.ItemValue(player)==0 && ledger.Balance(player)==remaining;
        player.Enabled=false;
        var actor=new GameObject(false,"Mounted buyer");
        var hero=actor.Components.Create<Deadlock.DeadlockHero>();
        hero.StartAtSpawnPoint=false;
        hero.InfiniteStamina=true;
        actor.WorldPosition=at;
        actor.Enabled=true;
        Tick(3);
        var clip=hero.LoadedCapacity;
        SetWallet(actor,opening);
        allowance &= ledger.Balance(actor)==opening;
        var funded=Deadlock.DeadlockSouls.Emit(actor,actor,1600-opening);
        Tick(26);
        actor.WorldPosition=at;
        var mounted=funded && store.TryBuy(shop,actor,ammo) && store.TryBuy(shop,actor,"upgrade_improved_stamina");
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput(),1f/30);
        mounted &= clip>0 && hero.LoadedCapacity==(int)MathF.Ceiling(clip*1.3f) && hero.Stamina==hero.Data.Stamina+1 &&
            ledger.Balance(actor)==(practice?1600:0) && store.Items(actor).Length==2;
        ledger.BeginRound();
        hero.Simulate(new Deadlock.DeadlockHero.HeroInput(),1f/30);
        var cleared=hero.LoadedCapacity==clip && hero.Stamina==hero.Data.Stamina && store.Items(actor).Length==0;
        var phase=hero.GetType().GetField("meleePhase",flags);
        var customer=store.GetType().GetField("customer",flags);
        bool pendingCancelled=true;
        foreach(var state in new[]{"Holding","Charging"})
        {
            customer.SetValue(store,actor);
            phase.SetValue(hero,Enum.Parse(phase.FieldType,state));
            pendingCancelled &= CheckInput(true) && phase.GetValue(hero).ToString()=="None";
        }
        var inputRestored=CheckInput(false);
        rows.Add(new{name,upgradeKey,regen=regen?.Key,rate=regen?.Bonuses["BonusHealthRegen"],gain,healing,opening,allowance,trading,failedListings,teams,catalog,labels,icons,menu,inputPass,inputBlocked,inputRestored,counts,links,art,safe,wells,filled,empty,highlight=highlight.ToString(),poor,grant,before,entered,rejected,raised,purchased,isolated,restored,clean,noHeal,mounted,cleared});
        ok &= tradeAudio && trading && allowance && inputPass && inputBlocked && pendingCancelled && inputRestored;
        ok &= labels && icons && menu && poor && grant && before==2400 && entered && rejected && purchased && isolated && restored && clean &&
            noHeal && mounted && cleared && catalog.All(i=>i.Price==800 && i.Category==(i.Key==ammo?"Weapon":"Vitality") &&
                i.ShowDescription==(i.Key==boots || i.Key=="upgrade_improved_stamina"));
    }
    finally{scene.Destroy();}
}
return new{Ready=true,Passed=ok,rows};

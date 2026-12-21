var mount=await Sandbox.Mounting.Directory.Mount("citadel");
if(mount?.IsMounted!=true)return new{Ready=false};
var scene=new Scene();
try
{
    using var scope=scene.Push();
    var map=new GameObject(true,"Round").Components.Create<Deadlock.DeadlockMap>();
    map.MapName="dl_midtown";
    map.SpawnHero="";
    map.LoadMap();
    void Tick(int n){for(int f=0;f<n;f++)scene.GameTick(1f/30);}
    Tick(3);
    var routes=scene.GetAllComponents<Deadlock.DeadlockLaneRoutes>().Single();
    var encounters=routes.GetComponent<Deadlock.DeadlockEncounters>();
    var instance=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    var pending=(System.Collections.Generic.Dictionary<Vector3,int>)encounters.GetType().GetField("unpaid",instance).GetValue(encounters);
    var breakReward=encounters.GetType().GetMethod("RewardBreakable",instance);
    var active=(System.Collections.Generic.Dictionary<Deadlock.DeadlockEncounters.Spot,GameObject>)encounters.GetType().GetField("active",instance).GetValue(encounters);
    var spawn=encounters.GetType().GetMethod("Spawn",instance);
    var ledger=scene.GetSystem<Deadlock.DeadlockSoulLedger>();
    var rows=new List<object>();
    var errors=new List<string>();
    if(encounters.ClockFont!=14 || encounters.ClockHeight!=20 || encounters.ClockWidth!=80 ||
        encounters.ClockPadding!=5 || encounters.ClockRadius!=5 || encounters.ClockTop!=8 ||
        Math.Abs(encounters.ClockBackground.a-144f/255f)>.005f)
        return new{Ready=true,Passed=false,encounters.ClockFont,encounters.ClockHeight,encounters.ClockWidth,
            encounters.ClockPadding,encounters.ClockRadius,encounters.ClockTop,alpha=encounters.ClockBackground.a};
    void CheckDraftButtons(string phase)
    {
        var buttons=scene.GetAllComponents<Deadlock.DeadlockEntity>().Where(e=>e.Classname=="citadel_pregame_hero_draft_button").ToArray();
        if(buttons.Length!=2 || buttons.Any(e=>e.Get("model")!="models/match_intro/game_change_hero_cards.vmdl" ||
            e.GameObject.GetComponentsInChildren<ModelRenderer>(true).Any() ||
            e.GameObject.GetComponentsInChildren<Collider>(true).Any() ||
            e.GameObject.GetComponentsInChildren<Deadlock.DeadlockAnimator>(true).Any()))
            errors.Add("draft buttons in "+phase);
    }
    CheckDraftButtons("practice");
    var targets=scene.GetAllComponents<Deadlock.DeadlockPracticeTarget>().ToArray();
    var player=new GameObject(false,"Amber");
    player.WorldPosition=Vector3.Up*16000;
    player.Components.Create<Deadlock.DeadlockHero>().StartAtSpawnPoint=false;
    player.Enabled=true;
    var bridges=scene.GetAllComponents<Deadlock.DeadlockBridge>().ToArray();
    foreach(var bridge in bridges)bridge.Delay=.05f;
    foreach(var team in new[]{2,3})
    {
        if(!routes.StartMatch())return new{Ready=true,Passed=false,reason="cannot start",count=targets.Length,stations=scene.GetAllComponents<Deadlock.DeadlockOrbStation>().Count(),rows};
        if(routes.StartMatch() || !ledger.InRound)errors.Add("double start or ledger");
        Tick(190);
        if(team==2)
        {
            var view=new GameObject(true,"Clock test").Components.Create<CameraComponent>();
            view.IsMainCamera=false;
            view.Priority=-200;
            var main=new GameObject(true,"Gameplay view").Components.Create<CameraComponent>();
            main.IsMainCamera=true;
            view.WorldPosition=Vector3.Up*24000;
            var paint=routes.GetType().GetMethod("DrawRoundHud",instance);
            var render=typeof(Scene).GetMethod("PreRender",instance|System.Reflection.BindingFlags.Public);
            foreach(int width in new[]{640,1600})
            {
                using var frame=new Sandbox.Bitmap(width,200);
                for(int repeat=0;repeat<3;repeat++)
                {
                    Tick(1);
                    render.Invoke(scene,null);
                    var bottom=(float)paint.Invoke(routes,new object[]{view,new Vector2(width,width*9/16),"Wave 1    Midboss in 540s\nPit bonus   Amber ×1   Sapphire ×2\nRift 2   Contested   75%   Closing soon"});
                    if(bottom<50 || bottom>=width*9/16*.45f)errors.Add($"panel height at {width}: bottom {bottom:0.#} of {width*9/16} (want 50..{width*9/16*.45f:0.#})");
                    view.RenderToBitmap(frame,true);
                }
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(__CAPTURE_DIR__,$"match-hud-{width}.png"),frame.ToPng());
                int ink=0;
                for(int y=6;y<40;y++)for(int x=width/2-34;x<width/2+34;x++)
                {
                    var pixel=frame.GetPixel(x,y);
                    if(pixel.r>.8f && pixel.g>.8f && pixel.b>.75f)ink++;
                }
                if(ink<12)errors.Add("missing clock at "+width);
            }
            view.GameObject.DestroyImmediate();
            main.GameObject.DestroyImmediate();
        }
        if(bridges.Length!=2 || bridges.Any(b=>b.Current==null))errors.Add("missing bridge pickup");
        CheckDraftButtons("round "+team);
        var count=routes.Departures.Count(d=>routes.UnitAt(d).IsValid());
        if(count!=24 || routes.Wave!=1)errors.Add("wave");
        if(routes.Departures.Any(d=>routes.UnitAt(d)?.MapTeam!=d.Team))errors.Add("wave team");
        var casualty=routes.UnitAt(routes.Departures.First(d=>d.Team==3 && d.TrackIndex==0));
        var purse=ledger.Balance(player);
        ((Component.IDamageable)casualty).OnDamage(new DamageInfo{Attacker=player,Damage=100000,Position=casualty.WorldPosition});
        Tick(2);
        // citadel_trooper_instant_gold_ratio_laning 0.5: the last hitter takes 50 of the trooper's 100 souls at the
        // kill and the other 50 rides the orb the lane fights over.
        if(!scene.GetAllComponents<Deadlock.DeadlockSouls>().Any(s=>s.OwnerTeam==2 && s.Flying && s.Amount==50) ||
            ledger.Balance(player)-purse!=50)errors.Add("wave soul value");
        var actor=team==2?player:routes.UnitAt(routes.Departures.First(d=>d.Team==team && d.TrackIndex==5)).GameObject;
        Deadlock.DeadlockPracticeTarget[] Group(string kind,int lane,int side=0)=>targets.Where(t=>{
            var e=t.GetComponent<Deadlock.DeadlockEntity>();
            return e.Classname==kind && e.Get("teamnumber")== (side==0?5-team:side).ToString() && e.Get("LaneNum")==lane.ToString();
        }).ToArray();
        // An objective is shot from inside its reach, the way a player stands to attack it. Past 2000 units the
        // walker's ranged armor is 100% bullet resist, and backdoor protection takes 65% off a player's hit, so the
        // same 1,000,000 shot landed from the actor's 16,000-unit hold was worth 3,500 and left the walker standing.
        void Hit(Deadlock.DeadlockPracticeTarget t,Vector3? from=null)
        {
            actor.WorldPosition=from??t.WorldPosition+Vector3.Up*64;
            ((Component.IDamageable)t).OnDamage(new DamageInfo{Attacker=actor,Damage=1000000,Position=t.WorldPosition});
        }
        var patron=Group("npc_boss_tier3",3).Single();
        var own=Group("info_super_trooper_spawn",4,team).Single();
        var walker=Group("npc_boss_tier2",4).Single();
        var shrines=new[]{Group("destroyable_building",1).Single(),Group("destroyable_building",6).Single()};
        Hit(own);Hit(walker);Hit(patron);Hit(shrines[0]);
        if(own.DamageTaken+walker.DamageTaken+patron.DamageTaken+shrines[0].DamageTaken!=0)errors.Add("bypass");
        var guardian=Group("info_super_trooper_spawn",4).Single();
        guardian.ResetDelay=1;
        var prior=ledger.Balance(player);
        Hit(guardian);
        Hit(guardian);
        var payout=ledger.Balance(player)-prior;
        if(payout!=(team==2?1375:0)) errors.Add("guardian payout");
        Tick(36);
        if(guardian.DamageTaken!=guardian.TotalHealth)errors.Add("reset");
        Hit(walker);
        var watchers=Group("npc_barrack_boss",4);
        Hit(watchers[0]);Hit(shrines[0]);
        if(shrines[0].DamageTaken!=0)errors.Add("watcher");
        Hit(watchers[1]);Hit(shrines[0]);Hit(patron);
        if(patron.DamageTaken!=0)errors.Add("single shrine");
        Hit(shrines[1]);Hit(patron);Tick(2);
        // The pit shield refuses a shot from outside it: the actor's far hold, not the lane-6 shrine it just took.
        Hit(patron,Vector3.Up*16000);
        if(!patron.PhaseTwo || patron.BlockingBrush.Enabled || routes.Winner!=0)errors.Add("shield");
        var core=patron.Shield.WorldTransform.PointToWorld(patron.Shield.Model.PhysicsBounds.Center)-Vector3.Up*30;
        actor.WorldPosition=core;
        // Keep a drop pending until the winning hit. Check before another tick can flush it.
        var retryAt=player.WorldPosition;
        var camp=encounters.Spots.First(s=>s.Profile is {Reward:>0} && s.Anchor.Active && !s.Suspended && !active.ContainsKey(s));
        if(!(bool)spawn.Invoke(encounters,new object[]{camp}))return new{Ready=true,Passed=false,reason="camp spawn failed"};
        var defender=active[camp].GetComponent<Deadlock.MountedPlantNpc>(true);
        if(defender.CampBounty!=Math.Max(1,(int)MathF.Round(camp.Profile.Reward)))errors.Add("pre-victory bounty");
        pending[retryAt]=17;
        Hit(patron,core);
        if(defender.CampBounty!=0)errors.Add("bounty survived victory");
        if(pending.Count!=0)errors.Add("unpaid drops survived victory");
        pending[retryAt]=1;
        breakReward.Invoke(encounters,new object[]{retryAt});
        if(pending[retryAt]!=1)errors.Add("postgame breakable awarded souls");
        pending.Clear();
        Tick(3);
        if(routes.Winner!=team || routes.RoundLive || routes.Departures.Any(d=>routes.UnitAt(d).IsValid()))errors.Add("finish");
        if(bridges.Any(b=>b.Current!=null))errors.Add("bridge pickup after victory");
        rows.Add(new{team,count,payout,routes.Winner,routes.RoundStatus,guardian.DamageTaken,walker=walker.DamageTaken,patron=patron.DamageTaken});
    }
    routes.EndMatch();Tick(3);
    if(bridges.Any(b=>b.Current==null))errors.Add("bridge did not return to free play");
    CheckDraftButtons("reset");
    bool restored=routes.Winner==0 && !ledger.InRound && targets.Where(t=>t.PhaseTwoHealth>0).All(t=>t.DamageTaken==0 && t.BlockingBrush.Enabled && t.Body.Enabled);
    return new{Ready=true,Passed=errors.Count==0 && restored,restored,errors,rows};
}
finally{scene.Destroy();}

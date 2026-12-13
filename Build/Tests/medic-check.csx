var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var results = new List<object>();
bool passed = true;
foreach ( var friendly in new[] { true, false } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        void Box( Vector3 center, Vector3 size )
        {
            var box = new GameObject( true, "Support test" ).Components.Create<BoxCollider>();
            box.Static = true;
            box.Center = center;
            box.Scale = size;
        }
        Box( new Vector3( 0, 0, -16 ), new Vector3( 3000, 3000, 32 ) );
        Box( new Vector3( 0, 100, 100 ), new Vector3( 64, 12, 200 ) );
        string side = friendly ? "_ally" : "";
        Deadlock.MountedLaneTrooper Spawn( string name, float x, float y )
        {
            var prefab = PrefabFile.Load( "mount://deadlock/entities/npcs/" + name + ".prefab" );
            var go = GameObject.Clone( prefab, new CloneConfig
            {
                Transform = new Transform( new Vector3( x, y, 1 ), Rotation.Identity ),
                StartEnabled = false
            } );
            var unit = go.GetComponent<Deadlock.MountedLaneTrooper>( true );
            // Keep this scene focused on support. The independent encounter test exercises combat.
            unit.WeaponChoices = [];
            unit.IdleBehaviour = Sandbox.Npcs.BaseCombatNpc.IdleBehaviours.HoldPost;
            go.NetworkSpawn( true, null );
            return unit;
        }
        void Tick( int frames ) { for ( int i = 0; i < frames; ++i ) scene.GameTick( 1f / 60 ); }
        var medic = Spawn( "medic_trooper" + side, 0, 0 );
        var patient = Spawn( "trooper" + side, 150, 0 );
        var second = Spawn( "trooper" + side, 0, -160 );
        var blocked = Spawn( "trooper" + side, 0, 200 );
        var distant = Spawn( "trooper" + side, 600, 300 );
        var rival = Spawn( friendly ? "trooper" : "trooper_ally", -150, 0 );
        Tick( 4 );
        var support = medic.GetComponent<Deadlock.MountedTrooperMedic>();
        if ( !support.IsValid() ) return new { Ready = false, friendly, reason = "Missing medic component" };
        var nav = medic.GetComponent<Sandbox.Npcs.Layers.NavigationLayer>();
        bool profile = support.Caster == medic && medic.MaxHealth == 350 && medic.ContactDamage == 25 && nav.WalkSpeed == 248 && nav.RunSpeed == 512 &&
            medic.ReactionTimeAlert.x == .3f && medic.RecoveryTime == 1 && support.Cooldown == 6 &&
            MathF.Abs( support.Range - 590.55f ) < .1f && support.Amount == 80 && patient.Faction == medic.Faction &&
            rival.Faction != medic.Faction;
        medic.Health = 10;
        patient.Health = 100;
        second.Health = second.MaxHealth - 15;
        blocked.Health = distant.Health = rival.Health = 5;
        Tick( 45 );
        bool single = patient.Health == 180 && second.Health == second.MaxHealth - 15;
        Tick( 120 );
        bool cooldown = patient.Health == 180 && second.Health == second.MaxHealth - 15;
        patient.Health = patient.MaxHealth;
        Tick( 270 );
        bool capped = second.Health == second.MaxHealth;
        bool excluded = medic.Health == 10 && blocked.Health == 5 && distant.Health == 5 && rival.Health == 5;
        passed &= profile && single && cooldown && capped && excluded;
        results.Add( new { friendly, profile, single, cooldown, capped, excluded,
            support.Range, support.Amount, seconds = support.Cooldown, blockedHealth = blocked.Health, rivalHealth = rival.Health } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, results };

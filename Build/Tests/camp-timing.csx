var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var rows = new List<object>();
var passed = true;
foreach ( var scenario in new[] { "beam", "pulse", "volley", "interrupt" } )
foreach ( var fps in new[] { 8, 30, 120 } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var floor = new GameObject( true, "Floor" ).Components.Create<BoxCollider>();
        floor.Static = true;
        floor.Scale = new Vector3( 2000, 2000, 32 );
        floor.Center = Vector3.Down * 16;
        GameObject Place( string slug, float x )
        {
            var prefab = PrefabFile.Load( "mount://citadel/entities/npcs/" + slug + ".prefab" );
            var obj = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( new Vector3( x, 0, 1 ) ), StartEnabled = false } );
            if ( obj.GetComponent<Sandbox.Npcs.BaseCombatNpc>( true ) is {} bot )
            {
                bot.WeaponChoices = [];
                bot.IdleBehaviour = Sandbox.Npcs.BaseCombatNpc.IdleBehaviours.HoldPost;
                bot.Health = bot.MaxHealth = 1000;
            }
            obj.NetworkSpawn( true, null );
            return obj;
        }
        var caster = Place( "neutral_underground_normal", 0 ).GetComponent<Deadlock.MountedPlantNpc>();
        var dummy = Place( "trooper", 180 ).GetComponent<Sandbox.Npcs.BaseCombatNpc>();
        // One isolated cast. A 0.55-second channel includes a fractional final tick.
        var p = caster.Profile;
        p.Chance = 1;
        p.HoldTime = 10;
        p.Channel = .55f;
        p.Delay = .15f;
        p.PostCast = 10;
        p.Radius = scenario == "pulse" ? 240 : scenario == "volley" ? 24 : 0;
        p.Dps = scenario == "volley" ? 0 : 100;
        p.Power = 11;
        p.VolleySize = 10;
        p.Scatter = 0;
        p.HangTime = .2f;
        p.Interval = .1f;
        bool interrupted = false;
        float atInterruption = 0;
        var senses = caster.GetComponent<Sandbox.Npcs.Layers.SensesLayer>();
        for ( int tick = 0; tick < fps * 4; ++tick )
        {
            scene.GameTick( 1f / fps );
            if ( scenario == "interrupt" && !interrupted && dummy.Health < 1000 )
            {
                interrupted = true;
                atInterruption = 1000 - dummy.Health;
                senses.Enabled = false;
                scene.GameTick( 1f / fps );
                senses.Enabled = true;
            }
        }
        var lost = 1000 - dummy.Health;
        var expected = scenario == "volley" ? 66f : scenario == "interrupt" ? atInterruption : 55f;
        var ok = Math.Abs( lost - expected ) < .02f && (scenario != "interrupt" || interrupted && lost < 55);
        passed &= ok;
        rows.Add( new { scenario, fps, lost, expected, ok } );
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, rows };

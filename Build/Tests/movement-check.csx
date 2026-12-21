// Climbs one wall the way the exploit did - hold forward into it and press jump every frame - and judges the hero
// against the wall jump's own data. The push off the wall has to survive the keys for m_flWallJumpLateralInputSuppressTime,
// the same wall refuses a second jump inside that window, and a dash with no stamina answers with its refusal instead
// of doing nothing. A hero that gains a wall's height per second here is the climb the report was about.
var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };

var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var type = typeof( Deadlock.DeadlockHero );
var wallJumpsField = type.GetField( "wallJumps", flags );
var staminaProperty = type.GetProperty( "Stamina", flags | System.Reflection.BindingFlags.Public );
var refusalCode = type.GetProperty( "MoveRefusalCode", flags | System.Reflection.BindingFlags.Public );
var refusalTime = type.GetProperty( "MoveRefusalTime", flags | System.Reflection.BindingFlags.Public );
var staminaRefusal = type.GetField( "MoveRefusedStamina", flags | System.Reflection.BindingFlags.Static );
if ( wallJumpsField is null || staminaProperty is null || refusalCode is null || refusalTime is null || staminaRefusal is null )
	return new { Ready = false, missing = "wallJumps/Stamina/MoveRefusal" };

const float WallFace = 100f;      // the wall's near face, in world X
const float HeroStart = 76f;      // the hero's centre: its hull edge sits 8 units off the face, inside a wall jump's reach
const float Radius = 16f;
const int FrameRate = 60;

var failures = new List<string>();
var rows = new List<object>();
var scene = new Scene();
try
{
	using var scope = scene.Push();
	var floor = new GameObject( true, "Wall check floor" ).Components.Create<BoxCollider>();
	floor.Static = true;
	floor.Center = new Vector3( 4096f, 0f, -16f );
	floor.Scale = new Vector3( 8192f, 8192f, 32f );

	var wall = new GameObject( true, "Wall check wall" ).Components.Create<BoxCollider>();
	wall.Static = true;
	wall.Center = new Vector3( WallFace + 16f, 0f, 0f );
	wall.Scale = new Vector3( 32f, 800f, 600f );

	// A hero in a scene with no player steps itself with the machine's own keys on every scene tick, so the frames
	// judged here are driven by hand: one Simulate per frame and nothing else.
	void Tick( int frames, Deadlock.DeadlockHero walker = null, Deadlock.DeadlockHero.HeroInput? held = null )
	{
		for ( var i = 0; i < frames; ++i )
		{
			if ( !walker.IsValid() ) scene.GameTick( 1f / FrameRate );
			else walker.Simulate( held ?? new Deadlock.DeadlockHero.HeroInput(), 1f / FrameRate );
		}
	}

	var heroGo = new GameObject( false, "Wall check hero" ) { WorldPosition = new Vector3( HeroStart, 0f, 0f ) };
	var hero = heroGo.Components.Create<Deadlock.DeadlockHero>();
	hero.StartAtSpawnPoint = false;
	hero.Hero = Deadlock.DeadlockHero.AvailableHeroes()[0].Name;
	heroGo.Enabled = true;
	Tick( 3 );
	if ( hero.Data is null ) return new { Ready = false, missing = "hero data" };

	hero.EyeAngles = new Angles( 0f, 0f, 0f );
	hero.WorldPosition = new Vector3( HeroStart, 0f, 0f );
	Tick( 30, hero, new Deadlock.DeadlockHero.HeroInput { Move = new Vector2( 0f, 1f ) } );
	if ( !hero.Controller.IsOnGround ) return new { Ready = false, why = "the hero never settled on the floor", z = hero.WorldPosition.z };

	// A ground jump, then the exploit: forward held every frame and jump pressed every frame.
	int Jumps() => (int)wallJumpsField.GetValue( hero );
	var forward = new Vector2( 0f, 1f );
	var maxHeight = hero.WorldPosition.z;
	var gapAtJump = 0f;
	var gapAfter = 0f;
	var awaySpeed = 0f;
	var before = Jumps();
	Tick( 8, hero, new Deadlock.DeadlockHero.HeroInput { Move = forward, Jump = true } );
	Tick( 2, hero, new Deadlock.DeadlockHero.HeroInput { Move = forward } );
	var airborne = !hero.Controller.IsOnGround;
	if ( airborne ) gapAtJump = WallFace - (hero.WorldPosition.x + Radius);

	// wallJumps resets when the hero lands, so the count is the sum of its rises rather than its last value.
	var jumps = 0;
	var early = 0;
	var seen = before;
	for ( var f = 0; f < 120; ++f )
	{
		Tick( 1, hero, new Deadlock.DeadlockHero.HeroInput { Move = forward, Jump = true } );
		var now = Jumps();
		if ( now > seen ) { jumps += now - seen; if ( f < 45 ) early += now - seen; }
		seen = now;
		maxHeight = MathF.Max( maxHeight, hero.WorldPosition.z );
		if ( f == 10 ) awaySpeed = hero.Controller.Velocity.x;
		if ( f == 30 ) gapAfter = WallFace - (hero.WorldPosition.x + Radius);
	}

	// One wall gives one jump per approach: the suppress time runs the hero out of the wall's reach rather than
	// letting a held forward key turn each hop into another hop on the spot.
	var stayedOut = airborne && gapAtJump > 0f && gapAfter - gapAtJump >= 40f;
	var pushedAway = awaySpeed < -140f;
	var oneJump = early <= 1;
	// A single wall jump rises WallJumpUpSpeed squared over twice the gravity; a climb stacks hop on hop.
	var apex = hero.Data.WallJumpUpSpeed * hero.Data.WallJumpUpSpeed / (2f * MathF.Max( hero.EffectiveGravity, 1f ));
	var noClimb = maxHeight <= apex * 1.35f + 80f;

	if ( !stayedOut ) failures.Add( $"held forward: the hero went from {gapAtJump:0.0} to {gapAfter:0.0} units off the wall" );
	if ( !pushedAway ) failures.Add( $"held forward: away speed {awaySpeed:0.0} ten frames after the jump" );
	if ( !oneJump ) failures.Add( $"held forward: {early} wall jumps off one wall inside its suppress window ({jumps} in two seconds)" );
	if ( !noClimb ) failures.Add( $"held forward: {maxHeight:0} units up against a single jump's {apex:0}" );
	rows.Add( new { step = "wall climb", airborne, gapAtJump, gapAfter, awaySpeed, jumps, maxHeight, apex, stayedOut, pushedAway, oneJump, noClimb } );

	// A dash with no stamina answers with the refusal the HUD draws, rather than a key that did nothing.
	Tick( 40, hero, new Deadlock.DeadlockHero.HeroInput() );
	staminaProperty.SetValue( hero, 0f );
	var refusedBefore = (int)refusalCode.GetValue( hero );
	hero.Simulate( new Deadlock.DeadlockHero.HeroInput { Dash = true, Move = forward }, 1f / FrameRate );
	var code = (int)refusalCode.GetValue( hero );
	var shown = (float)refusalTime.GetValue( hero );
	var refused = code == (int)staminaRefusal.GetValue( null ) && shown > 0f && refusedBefore != code;
	if ( !refused ) failures.Add( $"dash without stamina: code {code} for {shown:0.0}s" );
	rows.Add( new { step = "stamina refusal", code, shown, refused } );
}
finally
{
	scene.Destroy();
}

return new { Ready = true, Passed = failures.Count == 0, failures, rows };

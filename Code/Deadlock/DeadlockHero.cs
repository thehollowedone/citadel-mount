using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// Plays as a Deadlock hero: spawns at one of the map's spawn points, moves with the hero's own numbers from VData
/// (run, out of combat sprint, crouch, jump and air jump, ground and air dash with stamina, dash jump, slide, mantle,
/// zipline), animates through <see cref="DeadlockAnimator"/> and drives the camera over the shoulder.
/// </summary>
/// <remarks>
/// Controls are the project's input actions: move, Jump to jump or grab a zipline, Run to dash, Duck to crouch, slide
/// or let go of a zipline, Attack1/Attack2 to leave out of combat for <see cref="OutOfCombatDelay"/>. It builds its
/// body and a <see cref="CharacterController"/> when play starts, so put it on its own GameObject next to a
/// <see cref="DeadlockMap"/>.
/// </remarks>
[Title( "Deadlock Hero" ), Category( "Deadlock" ), Icon( "sports_martial_arts" ),
	Description( "Plays one of Deadlock's playable heroes, by its name in scripts/heroes.vdata: hero_drifter (Drifter), " +
		"hero_inferno (Infernus), hero_atlas (Abrams) and the rest of the released heroes. Left blank it plays Drifter." )]
public sealed partial class DeadlockHero : Component
{
	public enum HeroMoveState
	{
		/// <summary>Running, crouching, jumping and falling.</summary>
		Normal,
		GroundDash,
		AirDash,
		Slide,
		Mantle,
		ZipLine,
	}

	/// <summary>Tag on map colliders a hero walks through in game (foliage, line of sight and NPC blockers); controllers ignore it.</summary>
	public const string PassableTag = "deadlock_passable";

	/// <summary>
	/// Tag on a hero's hurtbox hull: the body a physics query or a trace sees where the hero stands. Controllers ignore
	/// it, so no hero walks into the hull.
	/// </summary>
	public const string HurtboxTag = "deadlock_hurtbox";

	/// <summary>
	/// Collision tags of map colliders that block heroes. Map colliders tagged with none of these don't.
	/// </summary>
	private static readonly string[] BlockingTags = ["solid", "contents_solid", "playerclip", "window", "passbullets", "sky", "citadel_skyclip"];

	/// <summary>
	/// The hero, by its name in scripts/heroes.vdata: hero_drifter, hero_inferno... Changing it while playing swaps the
	/// hero where it stands. Blank plays <see cref="DefaultHero"/>.
	/// </summary>
	[Property, Editor( "deadlock_hero" )] public string Hero
	{
		get => string.IsNullOrWhiteSpace( hero ) ? DefaultHero : hero;
		set => hero = value;
	}

	/// <summary>The hero a <see cref="DeadlockHero"/> plays when <see cref="Hero"/> is left blank.</summary>
	private const string DefaultHero = "hero_drifter";

	private string hero = DefaultHero;

	/// <summary>Starts at one of the map's spawn points rather than where this GameObject is.</summary>
	[Property] public bool StartAtSpawnPoint { get; set; } = true;

	/// <summary>Placement only. The hosting mode owns team relationships.</summary>
	[Property] public int SpawnTeam { get; set; } = 2;
	/// <summary>Preferred authored lane. Zero accepts any lane on the selected team.</summary>
	[Property] public int SpawnLane { get; set; }

	/// <summary>The camera that follows the hero. Unset, the scene's main camera.</summary>
	[Property] public CameraComponent Camera { get; set; }

	/// <summary>
	/// Seconds after Attack1 or Attack2 before the hero is out of combat again, with the relaxed animations and the
	/// sprint bonus. The game counts damage dealt and taken instead, which nothing here does.
	/// </summary>
	internal const float DefaultOutOfCombatDelay = 4f;
	[Property, Group( "Combat" )] public float OutOfCombatDelay { get; set; } = DefaultOutOfCombatDelay;

	// Deadlock's movement convars at their defaults: sv_gravity, sv_friction, sv_stopspeed.
	[Property, Group( "Movement" )] public float Gravity { get; set; } = 800f;
	[Property, Group( "Movement" )] public float Friction { get; set; } = 4f;
	[Property, Group( "Movement" )] public float StopSpeed { get; set; } = 100f;
	[Property, Group( "Movement" )] public float Radius { get; set; } = 16f;
	[Property, Group( "Movement" )] public float StandingHeight { get; set; } = 72f;
	// The game's crouch hull is 36 tall, not 48: its hull table holds (16,16,72) standing and (16,16,36)
	// crouched, and nothing in the VData carries either.
	[Property, Group( "Movement" )] public float CrouchingHeight { get; set; } = 36f;

	/// <summary>How far the camera turns from a standing hero before it turns in place, playing its turn animation.</summary>
	[Property, Group( "Movement" )] public float TurnInPlaceAngle { get; set; } = 70f;

	/// <summary>How fast the body turns to face where the camera looks while moving, in degrees a second.</summary>
	[Property, Group( "Movement" )] public float BodyTurnSpeed { get; set; } = 720f;

	// The camera, with Deadlock's own defaults (its citadel_camera_override_* convars): a pivot above the hero's
	// feet, the camera behind and right of it.
	/// <summary>For testing: stamina never runs out.</summary>
	[Property, Group( "Testing" )] public bool InfiniteStamina { get; set; } = false;

	// More of Deadlock's movement convars (constants, so hot reloads keep them).
	/// <summary>sv_airaccelerate: how fast air control reaches its speed, times the wished speed, a second.</summary>
	private const float AirAccelerate = 10f;

	/// <summary>
	/// citadel_aircontrol_speed_slow and _fast: the most speed air control adds along the keys, falling from the first
	/// to the second as the hero goes from 600 to 800 units/s across the ground.
	/// </summary>
	private const float AirControlSpeedSlow = 80f;
	private const float AirControlSpeedFast = 50f;
	private const float AirControlSlowUntilSpeed = 600f;
	private const float AirControlFastFromSpeed = 800f;

	/// <summary>citadel_air_drag_min: the air drag there always is, like friction in the air.</summary>
	private const float AirDragMin = 0.2f;

	/// <summary>citadel_min_accel_speed: ground acceleration is at least as hard as toward this speed.</summary>
	private const float MinAccelSpeed = 400f;

	/// <summary>
	/// citadel_wall_jump_num_free_wall_jumps is -1 in the game: no wall jump costs stamina. A negative count is
	/// unlimited free wall jumps; anything else leaves the ones past it paying citadel_wall_jump_stamina_cost.
	/// What a climb costs is the push off the wall and the fatigue in the jump's own power curve, not stamina.
	/// </summary>
	private const int FreeWallJumps = -1;
	private const float WallJumpStaminaCost = 0.5f;

	[Property, Group( "Camera" )] public float CameraDistance { get; set; } = 135f;
	[Property, Group( "Camera" )] public float CameraHeight { get; set; } = 86f;
	[Property, Group( "Camera" )] public float CameraCrouchingHeight { get; set; } = 55f;
	[Property, Group( "Camera" )] public float CameraShoulder { get; set; } = 34f;
	[Property, Group( "Camera" )] public float CameraFieldOfView { get; set; } = 90f;

	/// <summary>Where the hero looks: the camera's angles.</summary>
	public Angles EyeAngles { get; set; }

	public DeadlockHeroData Data { get; private set; }
	public HeroMoveState MoveState { get; private set; }
	public float Stamina { get; private set; }

	/// <summary>Synced so a possessor's own camera can sit at the right height while the host simulates.</summary>
	[Sync] public bool IsCrouching { get; private set; }

	/// <summary>
	/// The frame's dash, jump or wall jump refused for stamina, carried to the HUD. A dash and a jump hold no cast
	/// slot and no charge bar that would show the spend, so the refusal is the only thing the player can read.
	/// </summary>
	internal const int MoveRefusedStamina = 1;

	/// <summary>How long the refusal stands, and which one it was, synced so a possessor sees its host's answer.</summary>
	[Sync( SyncFlags.FromHost )] internal float MoveRefusalTime { get; private set; }
	[Sync( SyncFlags.FromHost )] internal int MoveRefusalCode { get; private set; }

	private void NoteMovementRefusal( int why )
	{
		MoveRefusalCode = why;
		MoveRefusalTime = 2f;
	}

	public bool IsOutOfCombat => combatTime <= 0f;
	public CharacterController Controller => controller;
	public float EffectiveGravity => Flying ? Gravity * DeadlockVents.Movement( GameObject ).Gravity * .02f
		: Gravity * DeadlockVents.Movement( GameObject ).Gravity * MathF.Max( .1f, 1f + GearGravityScale * .01f );

	// CharacterController movement does not reliably register a touching rigidbody.
	// Check the capsule against the brush itself, including rotated and non-box volumes.
	internal bool TouchesVolume( Collider brush )
	{
		if ( !Active || KnockedOut || !controller.IsValid() || !controller.Active || !brush.IsValid() ||
			!brush.Active || !brush.IsTrigger ) return false;
		var radius = controller.Radius * MathF.Abs( WorldScale.x );
		var height = MathF.Max( controller.Height * MathF.Abs( WorldScale.z ), radius * 2 );
		var bottom = WorldPosition + Vector3.Up * radius;
		var top = WorldPosition + Vector3.Up * (height - radius);
		var closest = brush.FindClosestPoint( (bottom + top) * .5f );
		var axis = bottom.WithZ( Math.Clamp( closest.z, bottom.z, top.z ) );
		return brush.FindClosestPoint( axis ).DistanceSquared( axis ) <= radius * radius;
	}
	public SkinnedModelRenderer Body => body;
	public DeadlockAnimator Animator => animator;

	private CharacterController controller;
	private SkinnedModelRenderer body;
	private DeadlockAnimator animator;
	private CapsuleCollider hurtbox;
	private HeroInput input;
	private string loadedHero;
	private DeadlockAbilities abilities;

	/// <summary>
	/// What this hero's casts have thrown: the bodies still flying on the cast's own air physics.
	/// </summary>
	internal DeadlockBodyCarry Launches { get; } = new();

	private float bodyYaw;
	private float bodyYawRate;
	private float crouchFraction;
	private float combatTime;

	// The travel a fear has turned the body to, and whether one is driving it.
	private float fearYaw;
	private bool fearSteering;
	private float timeSinceGrounded;
	private bool jumpedSinceGrounded;
	private bool airJumped;
	private bool airDashed;
	private int wallJumps;
	private float timeOnGround;
	private bool wasMoving;

	// Slide jumps in a row (the hero not standing on the ground for the slide's air drag reset time between them),
	// and since when the last slide ended: from the second, the slide's air drag slows the hero after the jump.
	private int slideJumps;
	private float timeSinceSlideEnd = float.MaxValue;

	// After a dash jump, air control is stronger for a moment.
	private float dashJumpAirControlTime;
	private float turnTime;

	// The base_action the graph sees for one update (an action, like ground_jump), rather than a held state.
	private string pendingAction;

	private Vector3 dashDirection;
	private float dashTime;
	private float dashDuration;
	private float dashDistance;
	private float timeSinceDash = float.MaxValue;

	// Where an air dash started (it ends once it's covered its distance), and since when the last one ended: its
	// post drag slows a hero still going very fast right after.
	private Vector3 airDashStart;
	private float timeSinceAirDash = float.MaxValue;

	// How fast the hero has recently been moving (decaying), what a mantle carries over the ledge, and since when.
	private float recentSpeed;
	private float mantleSpeed;
	private float timeSinceMantle = float.MaxValue;

	// citadel_ability_jump's latest upward jump: what it cost and how long ago, for the mantle and zipline refunds.
	private float jumpStaminaSpent;
	private float timeSinceJumpSpent = float.MaxValue;

	// How long ago the hero last touched the ground, and how long after the slide started that began on landing.
	private float timeSinceLanded = float.MaxValue;
	private bool wasGrounded;
	private float slideGetUpTime = float.MaxValue;
	private float slideGrace;

	// The cable the hero rides: the map's rails, the cable and how far along it, which way it runs, and the speed the
	// ride has built up, plus how long the grab has been pulling the hero in.
	private DeadlockZiplines cableNetwork;
	private DeadlockZiplines.Track cable;
	private float cableAlong, cableDirection, cableSpeed, cableLatchTime;
	// The health the ride last saw and when the last knockdown stops mattering: the two the knock-off reads.
	private float cableHealth, cableKnockOffUntil;

	private float slideTime;
	private float slideDashFrictionTime;
	private float slideCooldown;
	private bool slideBuffered;

	private float timeSinceWallJump = float.MaxValue;

	// What is left of the wall jump's own suppress time: while it runs the keys cannot steer back into the wall
	// the jump left, and a second jump off that wall is refused.
	private float wallJumpSuppressTime;

	private enum MeleePhase
	{
		None,
		Holding,
		Charging,
		Attacking,
	}

	private MeleePhase meleePhase;
	private float meleeTime;
	private float meleeCooldown;

	// A burst weapon's shots still owed to the current pull, and the timer to the next.
	private int burstShots;
	private float burstTimer;

	// The primary fire's camera kick still owed to recovery, up and sideways. The bloom itself lives with the
	// weapon's own tick, where the decay delay is read (DeadlockHero.Actions.cs).
	private float recoilPitch, recoilYaw;

	private readonly DeadlockParry parry = new();
	private DeadlockHideoutButton practiceButton;
	private float toggleDelay;
	public bool FastCooldowns => practiceButton.IsValid() && practiceButton.CanTrain;

	/// <summary>
	/// Whether this hero is the one this machine plays as: the hero of a scene with no player of its own, or one this
	/// machine's possessor holds. It alone reads this machine's keys, and the HUD follows it.
	/// </summary>
	public bool IsLocalPlayerPawn { get; private set; }

	/// <summary>The cast this hero is channelling, for the HUD's cast bar: its name and progress. Null when none.</summary>
	public (string Name, float Elapsed, float Total, bool Channeling)? CastProgress => abilities?.CastProgress;

	/// <summary>The game's scale on this hero's live ability damage against a boss (DeadlockAbilities).</summary>
	internal float BossDamageScale => abilities?.BossDamageScale ?? 1f;

	/// <summary>The point this hero sees and aims from: its camera height above its feet, at its crouch.</summary>
	public Vector3 EyePoint => WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
	private bool meleeSecondSwing;
	private bool meleeHeavy;
	private bool meleeAir;
	private bool meleeHit;
	private Vector3 meleeDirection;
	private DeadlockHeroData.MeleeAttack meleeAttack;
	private DeadlockParticleEffect meleeChargeEffect;
	private Vector3 wallJumpNormal;
	private float staminaPenaltyTime;
	private string wallAttach = "";

	// Movement particles: the ones following the hero, and every one still playing out.
	private DeadlockParticleEffect slideEffect;
	private DeadlockParticleEffect dashEffect;
	private readonly List<MovementEffect> movementEffects = [];

	private sealed class MovementEffect
	{
		public DeadlockParticleEffect Effect;
		public float Age;

		/// <summary>The model attachment control point 1 follows, if any.</summary>
		public string Attachment;
		public GameObject Body;
	}

	private DeadlockHeroData.MantleType mantleType;
	private Vector3 mantleStart;
	private Vector3 mantleDirection;
	private float mantleRise;
	private float mantleForward;
	private float mantleTime;
	private float mantlePushTime;

	/// <summary>
	/// What the player does in one update: the input actions, or anything else driving the hero.
	/// </summary>
	public struct HeroInput
	{
		/// <summary>Movement keys: x forward, y left, each -1 to 1.</summary>
		public Vector2 Move;

		/// <summary>How far the camera turns.</summary>
		public Angles Look;

		public bool Jump;
		public bool Dash;
		public bool DuckPressed;
		public bool DuckHeld;
		public bool Attack;
		public bool PrimaryHeld;
		public bool Reload;
		public int Signature;

		/// <summary>The slot an upgrade key named this update, 1 to 4, or 0 for none.</summary>
		public int SignatureUpgrade;

		/// <summary>The item-active keys pressed this update: bit 0 is the first registered active.</summary>
		public int ActiveItems;
		public bool MeleePressed;
		public bool MeleeHeld;
		public bool ParryPressed;
		public bool Use;

		/// <summary>Holding the weapon's zoom (a Zoom action, or right click when it isn't the melee action).</summary>
		public bool Zoom;

		/// <summary>
		/// This frame's input actions: move, Jump, Run (dash), Duck (crouch and slide), Attack1 and Attack2.
		/// </summary>
		// The standalone project defines Melee. Stock Sandbox only supplies secondary attack.
		public static string MeleeAction => Input.GetActions().Any( a => string.Equals( a.Name, "Melee", StringComparison.OrdinalIgnoreCase ) ) ? "Melee" : "Attack2";

		public static HeroInput FromActions() => FromActions( MeleeAction );

		internal static HeroInput FromActions( string melee ) => new()
		{
			Move = new Vector2( Input.AnalogMove.x, Input.AnalogMove.y ),
			Look = Input.AnalogLook,
			Jump = Input.Pressed( "Jump" ),
			Dash = Input.Pressed( "Run" ),
			DuckPressed = Input.Pressed( "Duck" ),
			DuckHeld = Input.Down( "Duck" ),
			Attack = Input.Pressed( "Attack1" ) || Input.Pressed( "Attack2" ),
			PrimaryHeld = Input.Down( "Attack1" ),
			Reload = Input.Pressed( "Reload" ),
			MeleePressed = Input.Pressed( melee ),
			MeleeHeld = Input.Down( melee ),
			ParryPressed = Input.Keyboard.Pressed( "f" ),
			Use = Input.Pressed( "Use" ),

			// The game aims down sights on right click; here that key is the melee action unless a project defines
			// its own Melee, so zoom rides it only then. A Zoom action always works.
			Zoom = Input.Down( "Zoom" ) || (melee != "Attack2" && Input.Down( "Attack2" )),

			// The hero's four signature abilities, on the game's own ability slots (nothing else binds these).
			Signature = Input.Pressed( "Slot1" ) ? 1 : Input.Pressed( "Slot2" ) ? 2
				: Input.Pressed( "Slot3" ) ? 3 : Input.Pressed( "Slot4" ) ? 4 : 0,
		};
	}

	private string meleeAction;
	private HeroPossession possession;
	private DeadlockHeroBot bot;

	protected override void OnStart()
	{
		meleeAction = HeroInput.MeleeAction;
		// The hero casts its own abilities unless a hosting mode replaces the cast.
		ActivateSignature ??= CastSignature;
		Spawn();
	}

	/// <summary>Loads the hero, builds its body and controller and puts it at a spawn point.</summary>
	public void Spawn()
	{
		controller = Components.GetOrCreate<CharacterController>();
		controller.Radius = Radius;
		controller.Height = StandingHeight;
		controller.IgnoreLayers.Add( PassableTag );
		controller.IgnoreLayers.Add( HurtboxTag );
		MarkPassableMapColliders();

		EyeAngles = new Angles( 0f, WorldRotation.Yaw(), 0f );

		if ( StartAtSpawnPoint )
			MoveToSpawnPoint();

		WorldRotation = Rotation.Identity;
		bodyYaw = EyeAngles.yaw;

		practiceStart = WorldPosition;
		practiceFacing = EyeAngles;
		LoadHero();
	}

	/// <summary>
	/// Loads <see cref="Hero"/>'s data and builds its body in place of the last one.
	/// </summary>
	private void LoadHero()
	{
		loadedHero = Hero;
		abilities ??= new DeadlockAbilities( this );
		abilities.Clear();
		RestoreWeapon();
		ClearWeaponBuffs();
		EndStealth();

		if ( body.IsValid() )
			body.GameObject.Destroy();

		body = null;
		animator = null;
		bodyVariant = "";
		bodyVariantDefault = "";
		StopEffect( ref slideEffect );
		StopEffect( ref dashEffect );
		StopEffect( ref meleeChargeEffect );
		meleePhase = MeleePhase.None;
		MoveState = HeroMoveState.Normal;
		pendingAction = null;

		Data = DeadlockHeroData.Load( Hero );
		ResetActions();
		if ( Data is null )
		{
			Log.Warning( $"{GameObject.Name}: no hero '{Hero}' in Deadlock's scripts/heroes.vdata. Is the Deadlock mount enabled?" );
			return;
		}

		Stamina = Data.Stamina;
		// A new hero re-reads the level from the round's souls: the boons it carries are its own.
		roundSouls = -1;
		// SyncLevel moves health by the new hero's boon, so the fraction the switch preserves is read first.
		float fraction = MaxHealth > 0 ? Health / MaxHealth : 1;
		SyncLevel();
		LoadVitals( fraction );
		CreateBody();
		LogInertSignatures();
	}

	/// <summary>
	/// Names the signature keys that do nothing for this hero, on load: a slot with no cast answers its key with
	/// silence, which reads as a broken key rather than a slot this mount cannot cast. Passive slots have no key at
	/// all, so they are named apart.
	/// </summary>
	private void LogInertSignatures()
	{
		// A bound key whose entry is absent is not an inert cast: there is no ability at all, so the key and the
		// trigger answer with nothing. Name the entry the hero asked for, so a silent slot reads as missing data.
		if ( Data.MissingEntries.Count > 0 )
			Log.Warning( $"{Hero}: scripts/abilities.vdata has no entry for {string.Join( ", ", Data.MissingEntries )}; " +
				"nothing casts or fires from them." );

		var inert = new List<string>();
		var passive = new List<string>();
		for ( var i = 0; i < Data.Signatures.Count; i++ )
		{
			if ( Data.Signatures[i] is not { } slot ) continue;
			var name = $"{i + 1} ({slot.Kind ?? slot.Key})";
			if ( slot.IsPassive ) passive.Add( name );
			else if ( !DeadlockAbilities.Implements( slot ) ) inert.Add( name );
		}

		if ( passive.Count > 0 )
			Log.Info( $"{Hero}: abilities {string.Join( ", ", passive )} are passives, with no key to press." );
		if ( inert.Count > 0 )
			Log.Info( $"{Hero}: no cast for ability {string.Join( ", ", inert )}; those keys do nothing here." );
	}

	private bool shopInputCaptured;

	internal void CaptureShopInput()
	{
		shopInputCaptured = true;
		// Clearing the binding alone looks like a release to the melee state machine.
		if ( meleePhase is not (MeleePhase.Holding or MeleePhase.Charging) ) return;
		meleePhase = MeleePhase.None;
		meleeTime = 0;
		StopEffect( ref meleeChargeEffect );
	}

	protected override void OnUpdate()
	{
		bool shopping = shopInputCaptured;
		shopInputCaptured = false;
		UpdateVitals();
		UpdateCorpse();
		if ( IsProxy || controller is null )
			return;

		if ( Hero != loadedHero )
			LoadHero();

		// A possessing player's connection drives the hero instead of this machine's own keys; a bot drives it
		// when nobody does, and like a possessor it looks through no camera and draws no HUD.
		possession ??= Components.Get<HeroPossession>();
		bot ??= Components.Get<DeadlockHeroBot>();
		IsLocalPlayerPawn = !IsProxy && (possession?.IsPossessed == true || !AnyPlayer());
		var possessed = possession?.IsPossessed == true;
		var botDriven = !possessed && bot is { Active: true, BotEnabled: true };
		var controls = possessed ? possession.BuildHostInput( this )
			: botDriven ? bot.BuildInput( this )
			// Only the hero that stands in for this machine's own player reads its keys. A hero placed in a scene
			// that has a player of its own is somebody's avatar to possess, not a second copy of the player.
			: IsLocalPlayerPawn ? HeroInput.FromActions( meleeAction ) : default;
		if ( shopping )
		{
			controls.Look = default;
			controls.Attack = controls.PrimaryHeld = controls.MeleePressed = controls.MeleeHeld = false;
			controls.ParryPressed = false;
			controls.Reload = controls.Use = false;
			controls.Signature = 0;
			controls.SignatureUpgrade = 0;
		}
		Simulate( controls, Time.Delta );

		// While possessed the possessor's machine owns the camera and the HUD; drawing here would put them
		// on the host's screen. A bot-driven hero is the same, and so is one nobody plays: it stands in the
		// world like a unit, not a second view.
		var localPawn = !possessed && !botDriven && IsLocalPlayerPawn;
		if ( localPawn )
			UpdateCamera();

		if ( !shopping && localPawn )
			DrawPracticeHint();
	}

	// The scene's players, by membership: recomputed on a cadence, not on every hero's frame.
	DeadlockSceneList<PlayerController> players;

	private bool AnyPlayer()
	{
		players ??= new( Scene, .25f );
		if ( AnyLive( players.Items ) ) return true;
		// An empty list hands this hero the machine's keys and HUD, so it is not trusted for the rest of the cadence:
		// a player spawned since the scan must not get this hero standing in for it. Only a hit rescans.
		if ( !Scene.IsValid() || Scene.Get<PlayerController>() is null ) return false;
		players = new( Scene, .25f );
		return AnyLive( players.Items );
	}

	private static bool AnyLive( IReadOnlyList<PlayerController> controllers )
	{
		for ( var i = 0; i < controllers.Count; i++ )
			if ( controllers[i].IsValid() && controllers[i].Active && controllers[i].Enabled ) return true;
		return false;
	}

	/// <summary>Moves and animates the hero for one update with this input.</summary>
	public void Simulate( HeroInput input, float dt )
	{
		if ( controller is null || Data is null || KnockedOut || !float.IsFinite( dt ) || dt <= 0f )
			return;

		this.input = input;
		// A cast that holds the hero takes the keys with the body: the direction, the air drag's axes and the graph's
		// input_forward all read what was pressed, and the hero can act on none of it.
		var held = abilities is { CastStopsMovement: true };
		if ( held )
		{
			input.Move = default;
			this.input = input;
		}

		Look( dt );
		var wishDirection = WishDirection();

		// A feared hero's move keys are not its own: the status sets the travel and the body turns away from the
		// source at the modifier's steer rate. A hold outranks the fear.
		DeadlockStatus.FearDrive? fear = held ? null : DeadlockStatus.Fear( GameObject );
		if ( fear is { } drive )
		{
			input.Move = default;
			this.input = input;
			wishDirection = FleeDirection( drive, dt );
		}
		else
		{
			fearSteering = false;
		}

		Tick( dt );
		if ( input.Use ) TryPracticeButton( use: true );
		HandleActions( wishDirection );
		UpdateMelee( dt );
		UpdateActions( dt );
		abilities?.Tick( dt );
		// The toss's air physics land on the flying bodies before this hero's own move reads its velocity back.
		Launches.Step( dt, EffectiveGravity );
		UpdateCrouch();
		Move( wishDirection, dt );
		UpdateFacing( wishDirection, dt );
		UpdateWallAttach( wishDirection );
		Animate( wishDirection, dt );
		UpdateEffects( dt );
	}

	private void CreateBody()
	{
		var model = Model.Load( DeadlockMounts.Path( Data.ModelName ) );

		var bodyObject = new GameObject( true, "Body" );
		bodyObject.SetParent( GameObject, false );

		body = bodyObject.Components.Create<SkinnedModelRenderer>();
		body.Model = model;
		ApplyBodyVariant();

		animator = bodyObject.Components.Create<DeadlockAnimator>();
		animator.Renderer = body;
		animator.UpdateAutomatically = false;
		animator.Graph = FindGraph( model, Data.ModelName );

		bodyObject.Components.Create<DeadlockNprOutline>();

		// Seven released heroes bloom somewhere on the body (a glowing gun, eyes, a lit blade); the pass draws
		// what pbr.vfx's bloom amount override puts in the bloom layer, and the post process takes it in.
		if ( DeadlockBloomLayer.HasBloom( model ) )
			bodyObject.Components.Create<DeadlockBloomLayer>();

		CreateHurtbox();
	}

	/// <summary>
	/// The hull other bodies find a hero by: the body is a SkinnedModelRenderer and its movement a CharacterController,
	/// neither of which a physics query or a plain trace sees. The capsule is a trooper's (radius 16, 72 tall standing),
	/// tagged <see cref="HurtboxTag"/> and carried in every hero controller's IgnoreLayers, so it never stops a hero.
	/// </summary>
	private void CreateHurtbox()
	{
		if ( !hurtbox.IsValid() )
		{
			var hullObject = new GameObject( true, "Hurtbox" );
			hullObject.SetParent( GameObject, false );
			hullObject.Tags.Add( HurtboxTag );
			hurtbox = hullObject.Components.Create<CapsuleCollider>();
		}
		FitHurtbox();
	}

	/// <summary>Fits the hurtbox to the hull the controller stands at now, so a ducking hero is as short to a trace as to its own movement.</summary>
	private void FitHurtbox()
	{
		if ( !hurtbox.IsValid() ) return;
		var height = controller.IsValid() && controller.Active ? controller.Height : StandingHeight;
		var radius = MathF.Min( Radius, height * .5f );
		hurtbox.Radius = radius;
		hurtbox.Start = Vector3.Up * radius;
		hurtbox.End = Vector3.Up * MathF.Max( radius, height - radius );
	}

	/// <summary>
	/// The graph a hero model plays: the first it lists. A model imported before the mount recorded graphs (until
	/// s&amp;box restarts) gets a guess from its name, right for most heroes.
	/// </summary>
	private static DeadlockAnimationGraph FindGraph( Model model, string modelName )
	{
		if ( model.IsValid() && model.TryGetData<DeadlockAnimGraphs>( out var graphs ) && graphs?.Graphs is { Count: > 0 } references
			&& DeadlockAnimationGraph.Find( references[0].Graph ) is { } graph )
			return graph;

		var name = modelName.Replace( '\\', '/' );
		name = name[(name.LastIndexOf( '/' ) + 1)..];
		if ( name.EndsWith( ".vmdl" ) )
			name = name[..^5];

		return DeadlockAnimationGraph.Find( $"animgraphs/animgraph2/hero/hero.vnmgraph+{name}.vnmgraph" );
	}

	/// <summary>Map colliders heroes walk through in game get <see cref="PassableTag"/>: the mount keeps each collision attribute's tags, and only some block players.</summary>
	internal void MarkPassableMapColliders()
	{
		foreach ( var map in Scene.GetAllComponents<DeadlockMap>() )
		{
			foreach ( var collider in map.Components.GetAll<Collider>( FindMode.EverythingInDescendants ) )
			{
				var tags = collider.GameObject.Tags;
				// Snow marks even the untagged, solid default group as terrain.
				// Only authored collision tags can opt a surface out of hero collision.
				if ( collider.IsTrigger || !tags.TryGetAll().Any( tag => tag != "dlterrain" ) )
					continue;

				if ( !BlockingTags.Any( tags.Has ) )
					tags.Add( PassableTag );
			}
		}
	}

	public SpawnPoint FindSpawnPoint()
	{
		// Uniform reservoir sampling within the best available group. A spectator
		// or opposing team's marker is never a fallback for a missing lane.
		SpawnPoint choice = null;
		int best = -1, count = 0;
		foreach ( var point in Scene.GetAllComponents<SpawnPoint>() )
		{
			if ( !point.Active ) continue;
			int rank = 0;
			if ( TeamMarker( point, out var team, out var lane ) )
			{
				if ( SpawnTeam is not (2 or 3) || team != SpawnTeam ) continue;
				rank = SpawnLane > 0 && lane == SpawnLane ? 2 : 1;
			}
			if ( rank < best ) continue;
			if ( rank > best ) { best = rank; count = 0; }
			if ( Game.Random.Next( ++count ) == 0 ) choice = point;
		}
		return choice;
	}

	/// <summary>The nearest of the map's spawn markers for <paramref name="team"/> to <paramref name="near"/>, or null when the map has none for that side.</summary>
	private SpawnPoint NearestTeamSpawn( int team, Vector3 near )
	{
		SpawnPoint nearest = null;
		float best = float.MaxValue;
		foreach ( var point in Scene.GetAllComponents<SpawnPoint>() )
		{
			if ( !point.Active || !TeamMarker( point, out var markerTeam, out _ ) || markerTeam != team ) continue;
			var distance = point.WorldPosition.DistanceSquared( near );
			if ( !(distance < best) ) continue;
			best = distance;
			nearest = point;
		}
		return nearest;
	}

	// A marker's side and lane, off the map entity the loader bound it to. False for a spawn point that is not one
	// of the map's team spawns.
	private static bool TeamMarker( SpawnPoint point, out int team, out int lane )
	{
		team = lane = 0;
		if ( point.GetComponent<DeadlockEntity>() is not { Classname: "info_team_spawn" } marker ) return false;
		int.TryParse( marker.Get( "teamnumber" ), out team );
		int.TryParse( marker.Get( "LaneNum" ), out lane );
		return true;
	}

	private void MoveToSpawnPoint()
	{
		var spawn = FindSpawnPoint();
		if ( !spawn.IsValid() ) return;
		WorldPosition = spawn.WorldPosition;
		EyeAngles = new Angles( 0f, spawn.WorldRotation.Yaw(), 0f );
	}

	/// <summary>
	/// Where the camera turns this update: the mouse's angles, held to the fastest a status lets the view turn
	/// (the fear's CameraTurnRateMax, 15 a second). The cap only shortens a look, so a status ending leaves
	/// nothing to put back.
	/// </summary>
	private void Look( float dt )
	{
		var look = input.Look;
		var turn = MathF.Sqrt( look.pitch * look.pitch + look.yaw * look.yaw );
		var most = DeadlockStatus.CameraTurnRateCap( GameObject ) * dt;
		if ( turn > most )
		{
			var keep = most / turn;
			look = new Angles( look.pitch * keep, look.yaw * keep, 0f );
		}

		var angles = EyeAngles + look;
		angles.pitch = Math.Clamp( angles.pitch, -89f, 89f );
		angles.roll = 0f;
		EyeAngles = angles;
	}

	/// <summary>The direction the movement keys ask for, flat, relative to where the camera looks; zero for none.</summary>
	private Vector3 WishDirection()
	{
		var move = input.Move;
		var wish = Rotation.FromYaw( EyeAngles.yaw ) * new Vector3( move.x, move.y, 0f );
		return wish.Length > 0.01f ? wish.Normal : Vector3.Zero;
	}

	/// <summary>
	/// The direction a fear drives the body: the travel it had when the status landed turns toward away from the
	/// source at the modifier's steer rate, so a victim already running carries on and one standing sets off.
	/// </summary>
	private Vector3 FleeDirection( DeadlockStatus.FearDrive fear, float dt )
	{
		if ( !fearSteering )
		{
			fearSteering = true;
			var horizontal = controller.Velocity.WithZ( 0f );
			fearYaw = horizontal.Length > 1f ? YawOf( horizontal ) : bodyYaw;
		}

		var away = (WorldPosition - fear.From).WithZ( 0f );
		if ( away.Length > 4f )
			fearYaw = ApproachAngle( fearYaw, YawOf( away ), fear.SteerTurnRate * dt );

		return Rotation.FromYaw( fearYaw ).Forward;
	}

	private float GroundSpeed()
	{
		// Held is a stun or a root: neither leaves the hero any speed to carry into an accelerate.
		if ( DeadlockStatus.IsHeld( GameObject ) ) return 0f;

		// An ice path underfoot speeds the run and the sprint up by the game's own bonus, and a landed parry lets
		// the hero close on its stunned victim.
		var bonus = (abilities?.MoveSpeedBonus ?? 0f) + parry.SpeedBonus;
		var speed = MathF.Max( 0, IsCrouching ? Data.CrouchSpeed + bonus : Data.MaxMoveSpeed + GearMoveSpeed + BuffMoveSpeed +
			(IsOutOfCombat ? Data.SprintSpeed + GearSprint + BuffSprintSpeed + (abilities?.SprintSpeedBonus ?? 0f) + BridgeStat( "MODIFIER_VALUE_SPRINT_SPEED_BONUS" ) : 0f) + bonus );

		// Holding fire slows the hero to the weapon's own share of its speed, a reload caps it, looking down the
		// weapon's sights slows it to the weapon's own zoom share, statuses slow it.
		var primary = Primary;
		if ( ReloadTime > 0 )
			speed = MathF.Min( speed, primary?.ReloadMoveSpeed ?? speed );
		else if ( primary is { ShootMoveSpeedPercent: < 1 } && TriggerHeld && (primary.Capacity == 0 || Remaining > 0) )
			speed *= MathX.Lerp( primary.ShootMoveSpeedPercent, 1f, Math.Clamp( GearMoveShootPenaltyReduction, 0f, 100f ) * .01f );
		// m_flZoomMoveSpeedPercent is the weapon's own share of its speed while zoomed (the priest's crossbow 0.3,
		// the artist's tether 0.75; every hero's own weapon states 1).
		if ( input.Zoom && primary is { CanZoom: true, ZoomMoveSpeedPercent: < 1 } )
			speed *= primary.ZoomMoveSpeedPercent;

		speed *= DeadlockStatus.MovementScale( GameObject );

		// Magic Carpet holds the hero at its own fly speed while the item's window runs.
		if ( FlySpeed > 0f ) speed = MathF.Max( speed, FlySpeed );

		// Getting up from a slide is slower for a moment (m_GetupSpeedCurve, the hero's speed in percent).
		if ( slideGetUpTime < Data.SlideGetUpSpeedCurve.End )
			speed *= MathF.Max( 0f, 1f + Data.SlideGetUpSpeedCurve.Evaluate( slideGetUpTime ) * .01f );

		return meleePhase == MeleePhase.Charging ? MathF.Min( speed, Data.MeleeChargeMoveSpeed ) : speed;
	}

	private void Tick( float dt )
	{
		if ( !FastCooldowns ) practiceButton = null;
		toggleDelay -= dt;
		// Practice speeds up recovery only. Keep animation, lunges and physical movement in real time.
		var recovery = FastCooldowns ? dt * 4f : dt;
		// A wall jump slows stamina regeneration for a while.
		var regen = Data.StaminaRegenPerSecond * (staminaPenaltyTime > 0f ? 1f - Data.WallJumpStaminaRegenReduction : 1f);
		regen *= 1 + BridgeStat( "MODIFIER_VALUE_STAMINA_REGEN_PER_SECOND_PERCENTAGE" ) * .01f;
		regen *= DeadlockVents.Movement( GameObject ).Recovery;
		// Improved Stamina's gear value is the game's regen-per-second percentage (its own display type),
		// the same shape as the bridge stat above it.
		regen *= 1 + GearRecovery * .01f;
		Stamina = MathF.Min( Data.Stamina + GearStamina + BridgeStat( "MODIFIER_VALUE_STAMINA" ), Stamina + regen * dt );
		staminaPenaltyTime -= dt;
		timeSinceWallJump += recovery;
		wallJumpSuppressTime -= dt;
		timeSinceMantle += dt;

		var speed = controller.Velocity.WithZ( 0f ).Length;
		recentSpeed = MathF.Max( speed, recentSpeed * MathF.Max( 0f, 1f - 4f * dt ) );
		meleeCooldown -= recovery;

		// The camera's kick is paid back at the weapon's own recovery (the game's recoil recovery).
		if ( recoilPitch != 0f || recoilYaw != 0f )
		{
			var recoilSpeed = Primary?.RecoilRecoverySpeed ?? 6f;
			var pitch = MathF.Min( MathF.Abs( recoilPitch ), recoilSpeed * dt ) * MathF.Sign( recoilPitch );
			var yaw = MathF.Min( MathF.Abs( recoilYaw ), recoilSpeed * dt ) * MathF.Sign( recoilYaw );
			EyeAngles = new Angles( EyeAngles.pitch - pitch, EyeAngles.yaw - yaw, 0f );
			recoilPitch -= pitch;
			recoilYaw -= yaw;
		}

		if ( InfiniteStamina )
			Stamina = Data.Stamina + GearStamina + BridgeStat( "MODIFIER_VALUE_STAMINA" );
		combatTime -= dt;
		slideCooldown -= recovery;
		timeSinceDash += dt;
		timeSinceAirDash += dt;
		timeSinceSlideEnd += dt;
		timeSinceJumpSpent += dt;
		slideGetUpTime += dt;
		timeSinceLanded += dt;
		dashJumpAirControlTime -= dt;
		MoveRefusalTime = MathF.Max( 0f, MoveRefusalTime - dt );

		if ( controller.IsOnGround )
		{
			if ( !wasGrounded )
				timeSinceLanded = 0f;

			timeSinceGrounded = 0f;
			jumpedSinceGrounded = false;
			airJumped = false;
			airDashed = false;
			wallJumps = 0;
			// The ground is the one thing that ends a wall jump's suppress window early: the hero is off the wall.
			wallJumpSuppressTime = 0f;

			// Standing on the ground long enough ends a run of slide jumps.
			timeOnGround += dt;
			if ( timeOnGround > Data.SlideAirDragResetTime )
				slideJumps = 0;
		}
		else
		{
			timeSinceGrounded += dt;
			timeOnGround = 0f;
		}

		wasGrounded = controller.IsOnGround;
	}

	private void HandleActions( Vector3 wishDirection )
	{
		// A stunned hero starts nothing: no dash, jump or slide into it.
		if ( DeadlockStatus.IsStunned( GameObject ) )
			return;

		if ( input.Attack )
			combatTime = OutOfCombatDelay;

		// On a cable the hero can still shoot and cast; it only crouches to let go, and nothing else moves it.
		if ( MoveState == HeroMoveState.ZipLine )
		{
			if ( input.DuckPressed )
				EndZipLine( true );
			return;
		}

		// A fear takes the dashes, jumps and slides: the status owns the body's travel.
		if ( DeadlockStatus.IsFeared( GameObject ) )
			return;

		if ( MoveState == HeroMoveState.Mantle || meleePhase == MeleePhase.Charging || MeleeLunging )
			return;

		// A cast that owns the movement (Abrams' charge) owns it alone: no dash, jump or slide into it. A cast
		// holding the hero is the same: nothing starts a body the hold has stopped.
		if ( AbilitiesMoving || abilities is { CastStopsMovement: true } )
			return;

		if ( input.Dash )
			TryDash( wishDirection );

		if ( input.Jump )
			Jump( wishDirection );

		// Crouch is held in Deadlock: a slide starts as soon as it can while it is (mid dash, once dash slides
		// unlock, or when the hero gets fast enough). A press during a dash also counts until the dash can slide.
		if ( input.DuckPressed )
			slideBuffered = MoveState == HeroMoveState.GroundDash;

		if ( MoveState != HeroMoveState.GroundDash && timeSinceDash > Data.DashSlideWindow )
			slideBuffered = false;

		if ( input.DuckHeld || slideBuffered )
			TrySlide();
	}

	internal int DashSerial { get; private set; }

	private void TryDash( Vector3 wishDirection )
	{
		// A dash hold (the fear's gaze) stops the dash outright, where a dash cut only shortens one it starts.
		if ( DeadlockStatus.IsDashDisabled( GameObject ) )
			return;

		if ( MoveState is HeroMoveState.GroundDash or HeroMoveState.AirDash )
			return;

		// citadel_player_dash_stamina_cost is one charge of the hero's stamina every dash.
		if ( Stamina < 1f ) { NoteMovementRefusal( MoveRefusedStamina ); return; }

		// With no keys held, the hero dashes back, away from where it looks.
		var direction = wishDirection.Length > 0f ? wishDirection : Rotation.FromYaw( EyeAngles.yaw ).Backward;
		var grounded = controller.IsOnGround || MoveState == HeroMoveState.Slide;

		// One air dash until the hero lands.
		if ( !grounded && airDashed )
			return;

		Stamina -= 1f;
		DashSerial++;
		dashDirection = direction;
		dashTime = 0f;

		StopEffect( ref dashEffect );
		dashEffect = PlayEffect( Data.DashParticle, WorldPosition, Rotation.LookAt( direction ), true, values: new Vector3( StandingHeight, 0f, 0f ) );

		if ( grounded )
		{
			MoveState = HeroMoveState.GroundDash;
			dashDuration = Data.GroundDashDuration;
			// A dash cut (the banner's DashSlowPercent) shortens what the dash covers; its duration is the wave's.
			dashDistance = Data.GroundDashDistance * DeadlockStatus.DashScale( GameObject );

			// A ground dash starts the hero from a standstill: it covers its distance whatever the hero was doing.
			controller.Velocity = controller.Velocity.WithX( 0f ).WithY( 0f );
			Trigger( "Ground_Dash" );
		}
		else
		{
			// An air dash doesn't set the hero's speed: it raises air control's cap to the dash speed, falling over
			// the dash, and steers toward it (MoveAirDash).
			MoveState = HeroMoveState.AirDash;
			dashDuration = Data.AirDashDuration;
			dashDistance = Data.AirDashDistance;
			airDashStart = WorldPosition;
			airDashed = true;
			// Deadpack's air dash costs the jetpack heat while the pack is unlocked (HeatGainAirDash).
			AddResource( Rules?.Heat?.PerAirDash ?? 0f );
			Trigger( AirDashAction( direction ) );
			DeadlockVoice.AirDashed( this );
		}
	}

	/// <summary>
	/// The air dash animation for a direction: forward, back, left or right of the body.
	/// </summary>
	private string AirDashAction( Vector3 direction ) => "air_dash_" + DirectionName( direction );

	private void Jump( Vector3 wishDirection )
	{
		var velocity = controller.Velocity;
		var horizontal = velocity.WithZ( 0f );

		// Jumping while the hero looks at a cable in the ability's mount reach grabs it instead of jumping.
		if ( MoveState == HeroMoveState.Normal && TryZipLine() )
			return;

		switch ( MoveState )
		{
			case HeroMoveState.GroundDash:
			{
				MoveState = HeroMoveState.Normal;
				timeSinceDash = 0f;
				StopEffect( ref dashEffect );

				if ( dashTime >= Data.DashJumpStartTime && dashTime <= Data.DashJumpEndTime )
				{
					// A dash jump: the distance over the jump's own airtime.
					var airtime = 2f * Data.DashJumpSpeed / MathF.Max( EffectiveGravity, 1f );
					Launch( dashDirection * (Data.DashJumpDistance / airtime), Data.DashJumpSpeed );
					dashJumpAirControlTime = Data.DashJumpExtraAirControlTime;
					Trigger( "dash_jump" );
					DeadlockItemActives.NotifyDashJump( GameObject );
					PlayEffect( Data.DashJumpParticle, WorldPosition, Rotation.LookAt( dashDirection ), false );
					return;
				}

				Launch( horizontal.ClampLength( Data.DashJumpMissMaxSpeed ), Data.JumpSpeed );
				Trigger( "ground_jump" );
				return;
			}

			case HeroMoveState.Slide:
			{
				var speed = horizontal.Length;
				if ( slideTime < Data.SlideLeapSpeedPenaltyTime && speed > 0f )
				{
					var penalty = Data.SlideLeapSpeedPenaltyMax * (1f - slideTime / Data.SlideLeapSpeedPenaltyTime);
					horizontal *= MathF.Max( 0f, speed - penalty ) / speed;
				}

				EndSlide( false );
				slideJumps++;
				Launch( horizontal, Data.JumpSpeed );
				Trigger( "ground_jump" );
				return;
			}

			case HeroMoveState.AirDash:
				return;
		}

		// In the air next to a wall, jumping jumps off it. It costs no stamina: the game's free count is -1.
		if ( !controller.IsOnGround && TryWallJump( wishDirection ) )
			return;

		if ( controller.IsOnGround || (timeSinceGrounded <= Data.LateJumpGraceWindow && !jumpedSinceGrounded) )
		{
			// Jumping just after a slide ended still counts as a slide jump.
			if ( timeSinceSlideEnd <= Data.LateSlideJumpWindow )
				slideJumps++;

			Launch( horizontal, Data.JumpSpeed );
			Trigger( "ground_jump" );
			return;
		}

		if ( !airJumped )
		{
			if ( Stamina < 1f ) { NoteMovementRefusal( MoveRefusedStamina ); return; }

			// Deadlock's air jump: speed toward the keys, up to the hero's max speed along them and by at most the max
			// speed delta, keeping the rest of its momentum; and the jump's full upward speed, however fast the hero
			// was rising or falling.
			Stamina -= 1f;
			jumpStaminaSpent = 1f;
			timeSinceJumpSpent = 0f;
			airJumped = true;

			if ( wishDirection.Length > 0f )
			{
				var add = MathF.Min( GroundSpeed() - horizontal.Dot( wishDirection ), Data.AirJumpMaxSpeedDelta );
				if ( add > 0f )
					horizontal += wishDirection * add;
			}

			Launch( horizontal, Data.JumpSpeed );
			Trigger( "air_jump" );
			PlayEffect( Data.AirJumpParticle, WorldPosition, Rotation.FromYaw( bodyYaw ), false );
		}
	}

	/// <summary>
	/// Jumps off a wall the hero is in the air next to: out from it, keeping the speed along it plus a little toward
	/// where the keys point, and up. The upward push recovers from fatigue over the full power recharge time, so
	/// chained wall jumps climb less, and the jump's own suppress time holds the hero to leaving the wall, so one
	/// wall gives one jump per approach.
	/// </summary>
	private bool TryWallJump( Vector3 wishDirection )
	{
		// The game's free count is -1, so a wall jump costs nothing; a build that caps the free ones charges the
		// rest, and only then does the jump need that stamina.
		var cost = FreeWallJumps < 0 || wallJumps < FreeWallJumps ? 0f : WallJumpStaminaCost;
		if ( cost > 0f && Stamina < cost ) { NoteMovementRefusal( MoveRefusedStamina ); return false; }
		if ( !FindWall( out var normal, out var point ) )
			return false;

		// The wall the last jump left, while its suppress time runs: jumping it again would stack the upward push
		// on a hop that never got away, which is a climb on the spot. Another wall is free, so a hero can still
		// work its way up between two of them.
		if ( wallJumpSuppressTime > 0f && normal.Dot( wallJumpNormal ) > 0.7f )
			return false;

		Stamina -= cost;
		wallJumps++;

		// Fatigue: power recovers over the recharge time from the minimum, along the power bias (0 is aggressive,
		// full power early; 0.5 linear; 1 gentle). It only scales the upward speed.
		var recharge = Math.Clamp( timeSinceWallJump / MathF.Max( Data.WallJumpFullPowerRechargeTime, 0.01f ), 0f, 1f );
		var power = MathX.Lerp( Data.WallJumpPowerMin, 1f, Bias( recharge, 1f - Data.WallJumpPowerBias ) );

		// Out from the wall at the min out speed when the keys point into it, the max when they point away.
		var away = wishDirection.Length > 0f ? (wishDirection.Dot( normal ) + 1f) * 0.5f : 0.5f;
		var along = Vector3.Cross( normal, Vector3.Up ).Normal;
		var alongSpeed = controller.Velocity.Dot( along );
		var lateral = wishDirection.Dot( along ) * Data.WallJumpMaxLateralSpeed * Data.WallJumpLateralFalloff.Evaluate( MathF.Abs( alongSpeed ) );
		var horizontal = normal * MathX.Lerp( Data.WallJumpMinOutSpeed, Data.WallJumpMaxOutSpeed, away ) + along * (alongSpeed + lateral);

		timeSinceWallJump = 0f;
		wallJumpSuppressTime = Data.WallJumpLateralInputSuppressTime;
		staminaPenaltyTime = Data.WallJumpStaminaRegenReductionDuration;
		wallJumpNormal = normal;

		Launch( horizontal, Data.WallJumpUpSpeed * power );
		Trigger( "wall_jump_" + DirectionName( horizontal ) );

		var facing = Rotation.LookAt( horizontal.Length > 1f ? horizontal : normal );
		PlayEffect( Data.WallJumpParticle, point, facing, false, new Transform( point, Rotation.LookAt( normal ) ) );
		return true;
	}

	/// <summary>
	/// The nearest wall within a wall jump's reach of the hero, a reach that grows with the hero's speed.
	/// </summary>
	private bool FindWall( out Vector3 normal, out Vector3 point )
	{
		normal = default;
		point = default;

		var reach = Data.WallJumpReach;
		var speed = controller.Velocity.WithZ( 0f ).Length;
		var distance = MathX.Lerp( reach.MinDistance, reach.MaxDistance, InverseLerp( reach.MinSpeed, reach.MaxSpeed, speed ) );

		var hull = controller.BoundingBox;
		var start = WorldPosition + Vector3.Up * 2f;
		var nearest = float.MaxValue;

		for ( var i = 0; i < 8; i++ )
		{
			var direction = Rotation.FromYaw( i * 45f ).Forward;
			var trace = Scene.Trace.Box( hull, start, start + direction * distance )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( PassableTag )
				.Run();

			if ( !trace.Hit || trace.StartedSolid || MathF.Abs( trace.Normal.z ) > 0.7f || trace.Distance >= nearest )
				continue;

			nearest = trace.Distance;
			normal = trace.Normal.WithZ( 0f ).Normal;
			point = trace.HitPosition;
		}

		return nearest < float.MaxValue;
	}

	/// <summary>
	/// The wall attach pose (<c>base_state</c> wall_attach_forward, _left or _right) while the hero is in the air
	/// pushing into a wall it could jump off.
	/// </summary>
	private void UpdateWallAttach( Vector3 wishDirection )
	{
		wallAttach = "";

		if ( controller.IsOnGround || MoveState != HeroMoveState.Normal || wishDirection.Length <= 0f || !FindWall( out var normal, out _ ) )
			return;

		var into = -normal;
		if ( wishDirection.Dot( into ) < 0.5f )
			return;

		var facing = Rotation.FromYaw( bodyYaw );
		if ( into.Dot( facing.Forward ) > 0.7f )
			wallAttach = "wall_attach_forward";
		else if ( into.Dot( facing.Forward ) > -0.7f )
			wallAttach = into.Dot( facing.Left ) > 0f ? "wall_attach_left" : "wall_attach_right";
	}

	/// <summary>
	/// A direction relative to the body, as the graph's directional actions name it: forward, back, left or right.
	/// </summary>
	private string DirectionName( Vector3 direction )
	{
		// The game's split: within 30 degrees of the body's facing is forward, beyond 135 back, the rest the sides.
		var angle = DeltaAngle( bodyYaw, YawOf( direction ) );

		if ( MathF.Abs( angle ) <= 30f )
			return "forward";

		if ( MathF.Abs( angle ) >= 135f )
			return "back";

		return angle > 0f ? "left" : "right";
	}

	internal static float YawOf( Vector3 direction ) => MathF.Atan2( direction.y, direction.x ) * (180f / MathF.PI);

	/// <summary>
	/// The bias curve Source uses: 0 and 1 stay put, and the bias is what 0.5 becomes. Shared with the primary
	/// fire's falloff.
	/// </summary>
	internal static float Bias( float x, float bias )
		=> bias is <= 0f or >= 1f ? x : MathF.Pow( x, MathF.Log( bias ) / MathF.Log( 0.5f ) );

	/// <summary>
	/// Leaves the ground with this horizontal velocity and upward speed. Ability casts leap through it too.
	/// </summary>
	internal void Launch( Vector3 horizontal, float upSpeed )
	{
		jumpedSinceGrounded = true;
		controller.Velocity = horizontal.WithZ( 0f );
		controller.Punch( Vector3.Up * upSpeed );
	}

	private void TrySlide()
	{
		if ( MoveState == HeroMoveState.GroundDash )
		{
			// A dash turns into a dash slide once it's run for the dash slide start time, still going faster than
			// the fail speed.
			if ( dashTime < Data.SlideDashStartTime || !controller.IsOnGround )
				return;

			if ( controller.Velocity.WithZ( 0f ).Length >= Data.SlideDashFailSpeed )
			{
				StartSlide( dashDirection * Data.SlideDashSpeed, Data.SlideDashFrictionTime, boosted: false );
				return;
			}
		}
		else if ( MoveState != HeroMoveState.Normal || !controller.IsOnGround || slideCooldown > 0f )
		{
			return;
		}

		var horizontal = controller.Velocity.WithZ( 0f );
		var current = horizontal.Length;
		var afterDash = MoveState == HeroMoveState.GroundDash || timeSinceDash <= Data.DashSlideWindow || timeSinceMantle <= MantleSlideWindow;

		if ( current >= Data.SlideMinActivationSpeed || (afterDash && current >= Data.SlideDashMinActivationSpeed) || FacingDownSlope( horizontal ) )
			StartSlide( horizontal, afterDash ? Data.SlideDashFrictionTime : 0f, boosted: true );
	}

	/// <summary>
	/// Whether the hero is moving down a slope steep enough to slide on from any speed.
	/// </summary>
	private bool FacingDownSlope( Vector3 horizontal )
	{
		if ( horizontal.Length < 1f )
			return false;

		var normal = GroundNormal();
		if ( Vector3.GetAngle( Vector3.Up, normal ) < Data.SlideMinAngleToConsiderASlope )
			return false;

		var downhill = normal.WithZ( 0f ).Normal;
		return Vector3.GetAngle( horizontal.Normal, downhill ) <= Data.SlideSlopeFacingAngleToActivate;
	}

	private void StartSlide( Vector3 velocity, float dashFrictionTime, bool boosted )
	{
		slideBuffered = false;
		StopEffect( ref dashEffect );
		StopEffect( ref slideEffect );
		var direction = velocity.WithZ( 0f ).Length > 1f ? velocity.WithZ( 0f ) : Rotation.FromYaw( bodyYaw ).Forward;
		slideEffect = PlayEffect( Data.SlideParticle, WorldPosition, Rotation.LookAt( direction ), true, values: Vector3.One );
		MoveState = HeroMoveState.Slide;
		slideTime = 0f;
		slideDashFrictionTime = dashFrictionTime;

		// A slide that starts on landing keeps the flat ground grace for a little longer, and is the entry the
		// landing boost scales with.
		var onLanding = timeSinceLanded <= 0.15f;
		slideGrace = onLanding ? Data.SlideLandedFlatGroundFrictionGraceTime : Data.SlideFlatGroundFrictionGraceTime;

		// The slide's distance scale (Vyper's Snake Dash, MODIFIER_VALUE_MOVEMENT_SLIDE_DISTANCE_SCALE) rides the
		// push that starts it, which is the one number the mount's slide is built from.
		var push = velocity.WithZ( 0f );
		var boost = boosted ? SlideBoost( push.Length, onLanding ) : 0f;
		if ( boost > 0f )
			push += (push.Length > 1f ? push.Normal : Rotation.FromYaw( bodyYaw ).Forward) * boost;
		controller.Velocity = push * (abilities?.PassiveSlideScale ?? 1f);
	}

	/// <summary>
	/// The speed a slide adds to the hero's own. Landing into a slide pays m_flBoostMinSpeed..m_flBoostMaxSpeed
	/// across a landing speed of m_flBoostMinTriggerSpeed..m_flBoostMaxTriggerSpeed; a slide that starts running on
	/// the ground pays the flat m_flSprintBoostSpeed. Under the trigger speed the entry keeps its own speed alone.
	/// </summary>
	private float SlideBoost( float entrySpeed, bool onLanding )
	{
		if ( entrySpeed < Data.SlideBoostMinTriggerSpeed )
			return 0f;

		if ( !onLanding )
			return Data.SlideSprintBoostSpeed;

		return MathX.Lerp( Data.SlideBoostMinSpeed, Data.SlideBoostMaxSpeed,
			InverseLerp( Data.SlideBoostMinTriggerSpeed, Data.SlideBoostMaxTriggerSpeed, entrySpeed ) );
	}

	private void EndSlide( bool getUp )
	{
		StopEffect( ref slideEffect );
		MoveState = HeroMoveState.Normal;
		slideCooldown = Data.SlideCooldown;
		timeSinceSlideEnd = 0f;

		if ( getUp )
		{
			slideGetUpTime = 0f;
			Trigger( "slide_getup" );
		}
	}

	private void UpdateCrouch()
	{
		var wantsCrouch = !AbilitiesMoving && (MoveState == HeroMoveState.Slide || (input.DuckHeld && MoveState == HeroMoveState.Normal));

		if ( wantsCrouch && !IsCrouching )
		{
			IsCrouching = true;
			controller.Height = CrouchingHeight;
			FitHurtbox();
		}
		else if ( !wantsCrouch && IsCrouching && CanStand() )
		{
			IsCrouching = false;
			controller.Height = StandingHeight;
			FitHurtbox();
		}
	}

	private bool CanStand()
	{
		var crouched = controller.BoundingBox;
		var position = WorldPosition;
		var trace = Scene.Trace.Box( crouched, position, position + Vector3.Up * (StandingHeight - CrouchingHeight) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		return !trace.Hit;
	}

	/// <summary>
	/// Whether a cast owns the hero's movement this update (its charge), which takes it from dashes, jumps, slides
	/// and melee lunges.
	/// </summary>
	private bool AbilitiesMoving => abilities is { ClaimsMovement: true };

	private void Move( Vector3 wishDirection, float dt )
	{
		if ( AbilitiesMoving )
		{
			abilities.Move( dt );
			return;
		}

		if ( abilities is { CastStopsMovement: true } )
		{
			MoveHeld( dt );
			return;
		}

		if ( MeleeLunging )
		{
			MoveMeleeLunge( dt );
			return;
		}

		switch ( MoveState )
		{
			case HeroMoveState.GroundDash:
			case HeroMoveState.AirDash:
				MoveDash( dt );
				break;

			case HeroMoveState.Slide:
				MoveSlide( dt );
				break;

			case HeroMoveState.Mantle:
				MoveMantle( dt );
				break;

			case HeroMoveState.ZipLine:
				MoveZipLine( dt );
				break;

			default:
				MoveNormal( wishDirection, dt );
				break;
		}
	}

	/// <summary>
	/// Moves a hero a cast is holding: no speed of its own, so a run, a dash or a slide caught by the window stops
	/// where it stands rather than coasting on friction, which is slow on the ground and nearly absent in the air.
	/// Gravity still pulls a held hero down.
	/// </summary>
	private void MoveHeld( float dt )
	{
		var carried = controller.Velocity;
		var velocity = carried.WithZ( 0f );
		controller.Velocity = controller.IsOnGround ? velocity : velocity + Vector3.Up * (carried.z - EffectiveGravity * dt);
		controller.Move();
	}

	/// <summary>
	/// The keys as air control reads them: for the wall jump's own suppress time the part pointing back into the wall
	/// it left is dropped, so the hop leaves the wall instead of being steered straight back onto it. Steering along
	/// the wall and away from it is untouched, and the keys still aim the body.
	/// </summary>
	private Vector3 Steered( Vector3 wishDirection )
	{
		if ( wallJumpSuppressTime <= 0f || wallJumpNormal.LengthSquared <= 0f )
			return wishDirection;

		var into = wishDirection.Dot( -wallJumpNormal );
		return into > 0f ? wishDirection + wallJumpNormal * into : wishDirection;
	}

	private void MoveNormal( Vector3 wishDirection, float dt )
	{
		var velocity = controller.Velocity;

		if ( controller.IsOnGround )
		{
			velocity = ApplyFriction( velocity.WithZ( 0f ), Friction, dt );
			velocity = Accelerate( velocity, wishDirection, GroundSpeed(), Data.MoveAcceleration, dt );

			// Running out of keys from a run plays the stop.
			var moving = wishDirection.Length > 0f;
			if ( wasMoving && !moving && velocity.Length > Data.MaxMoveSpeed * 0.5f )
				Trigger( "run_to_stop" );
			wasMoving = moving;
		}
		else
		{
			// In the air the hero keeps its momentum: a little drag, and air control that only adds a little speed
			// along the keys (enough to steer, or stop by pushing against the motion).
			var controlScale = dashJumpAirControlTime > 0f ? 1f + Data.DashJumpExtraAirControlPercent / 100f : 1f;
			velocity = ApplyAirDrag( velocity, 0f, input.Move, dt );
			velocity = AirAccelerateVelocity( velocity, Steered( wishDirection ), GroundSpeed(), 0f, controlScale,
				DeadlockStatus.AirControlScale( GameObject ), dt );

			// Shortly after a wall jump, steering back toward the wall gets a fading bonus acceleration.
			var toward = wishDirection.Dot( -wallJumpNormal );
			if ( wallJumpSuppressTime > 0f && toward > 0f && Data.WallJumpReturnToWallBonusAccel > 0f )
				velocity -= wallJumpNormal * (Data.WallJumpReturnToWallBonusAccel * toward * (wallJumpSuppressTime / Data.WallJumpLateralInputSuppressTime) * dt);

			velocity -= Vector3.Up * EffectiveGravity * dt;
			wasMoving = false;

			if ( TryMantle( wishDirection, dt ) )
				return;
		}

		controller.Velocity = velocity;
		controller.Move();
	}

	/// <summary>
	/// Deadlock's ground acceleration (Source's): adds speed toward the wished direction, up to the wished speed along
	/// it, at the hero's acceleration times the wished speed a second, but at least times citadel_min_accel_speed.
	/// </summary>
	private static Vector3 Accelerate( Vector3 velocity, Vector3 wishDirection, float wishSpeed, float acceleration, float dt )
	{
		if ( wishDirection.Length <= 0f )
			return velocity;

		var add = wishSpeed - velocity.Dot( wishDirection );
		if ( add <= 0f )
			return velocity;

		return velocity + wishDirection * MathF.Min( acceleration * MathF.Max( MinAccelSpeed, wishSpeed ) * dt, add );
	}

	/// <summary>
	/// Deadlock's air acceleration: Source's, with the speed added along the keys capped at the air control speed
	/// (<see cref="AirControlSpeedSlow"/>, down to <see cref="AirControlSpeedFast"/> when going fast) or at the air speed
	/// max while a dash raises it, scaled by the air control percent; sv_airaccelerate times the wished speed a second.
	/// </summary>
	private static Vector3 AirAccelerateVelocity( Vector3 velocity, Vector3 wishDirection, float wishSpeed, float airSpeedMax, float controlScale, float accelerationScale, float dt )
	{
		if ( wishDirection.Length <= 0f )
			return velocity;

		var cap = airSpeedMax > 0f
			? airSpeedMax
			: MathX.Lerp( AirControlSpeedSlow, AirControlSpeedFast, InverseLerp( AirControlSlowUntilSpeed, AirControlFastFromSpeed, velocity.WithZ( 0f ).Length ) );

		var add = MathF.Min( wishSpeed, cap * controlScale ) - velocity.Dot( wishDirection );
		if ( add <= 0f )
			return velocity;

		return velocity + wishDirection * MathF.Min( add, AirAccelerate * accelerationScale * wishSpeed * dt );
	}

	/// <summary>
	/// Deadlock's air drag, friction in the air: horizontal speed drops by max(stop speed, speed) times the drag a
	/// second. The drag is <see cref="AirDragMin"/>, or more while something adds some (<see cref="AirDragBonus"/>).
	/// While a dash raises the air speed max, only speed over it drags, and the axes (relative to the camera) the keys
	/// don't push along.
	/// </summary>
	private Vector3 ApplyAirDrag( Vector3 velocity, float airSpeedMax, Vector2 move, float dt )
	{
		var horizontal = velocity.WithZ( 0f );
		var speed = horizontal.Length;
		if ( speed < 0.1f )
			return Vector3.Up * velocity.z;

		var drag = MathF.Max( AirDragMin, AirDragBonus( velocity ) );
		var scale = MathF.Max( 0f, speed - MathF.Max( StopSpeed, speed ) * drag * dt ) / speed;

		var forward = Rotation.FromYaw( EyeAngles.yaw ).Forward;
		var forwardPart = forward * horizontal.Dot( forward );
		var sidePart = horizontal - forwardPart;

		if ( speed > airSpeedMax || (move.x == 0f && airSpeedMax > 0f) )
			forwardPart *= scale;

		if ( speed > airSpeedMax || (move.y == 0f && airSpeedMax > 0f) )
			sidePart *= scale;

		return (forwardPart + sidePart).WithZ( velocity.z );
	}

	/// <summary>
	/// Air drag added for a moment by the dash and the slide (their MODIFIER_VALUE_AIR_DRAG). Right after an air dash,
	/// over its post drag duration, a hero still going faster than the min drag speed drags up to the post max drag
	/// (more the faster, growing over that time). Slide jumps in a row drag from the second, fading out over the
	/// slide's air drag time.
	/// </summary>
	private float AirDragBonus( Vector3 velocity )
	{
		var drag = 0f;

		var postDrag = timeSinceAirDash / MathF.Max( Data.DashPostDragDuration, 0.001f );
		var speed = velocity.Length;
		if ( postDrag > 0f && postDrag < 1f && speed > Data.DashAirSpeedForMinDrag )
			drag += MathX.Lerp( 0f, Data.DashPostMaxDrag, InverseLerp( Data.DashAirSpeedForMinDrag, Data.DashAirSpeedForMaxDrag, speed ) ) * postDrag;

		if ( MoveState != HeroMoveState.Slide && slideJumps >= 2 && timeSinceSlideEnd <= Data.SlideAirDragAfterJumpTime )
			drag += MathX.Lerp( Data.SlideAirDragAfterJump, 0f, InverseLerp( 0f, Data.SlideAirDragAfterJumpTime, timeSinceSlideEnd ) );

		return drag;
	}

	/// <summary>
	/// Source style ground friction on the horizontal velocity.
	/// </summary>
	private Vector3 ApplyFriction( Vector3 velocity, float friction, float dt )
	{
		var horizontal = velocity.WithZ( 0f );
		var speed = horizontal.Length;
		if ( speed < 0.1f )
			return Vector3.Up * velocity.z;

		var drop = MathF.Max( speed, StopSpeed ) * friction * dt;
		return (horizontal * (MathF.Max( 0f, speed - drop ) / speed)).WithZ( velocity.z );
	}

	private void MoveDash( float dt )
	{
		if ( MoveState == HeroMoveState.AirDash )
		{
			MoveAirDash( dt );
			return;
		}

		var previous = dashTime;
		dashTime = MathF.Min( dashTime + dt, dashDuration );

		// The dash moves the hero along its position curve; ground dashes follow the ground and fall off ledges.
		var curve = Data.GroundDashCurve;
		var moved = dashDistance * (curve.Evaluate( dashTime / dashDuration ) - curve.Evaluate( previous / dashDuration ));
		var vertical = controller.IsOnGround ? 0f : controller.Velocity.z - EffectiveGravity * dt;
		controller.Velocity = (dashDirection * (moved / dt)).WithZ( vertical );
		controller.Move();

		if ( dashTime < dashDuration )
			return;

		// It ends keeping its last speed: friction takes it back down from there.
		MoveState = HeroMoveState.Normal;
		timeSinceDash = 0f;
		StopEffect( ref dashEffect );
	}

	/// <summary>
	/// An air dash: no gravity, vertical speed all but cancelled, and air control toward the dash with its cap raised
	/// to the dash speed (its distance over its duration), falling to the end velocity scale over the dash, and weaker
	/// acceleration (the air dash acceleration percent). It ends after its duration or once it has covered its distance,
	/// and the momentum it built carries on.
	/// </summary>
	private void MoveAirDash( float dt )
	{
		dashTime += dt;
		var fraction = Math.Clamp( dashTime / dashDuration, 0f, 1f );
		var airSpeedMax = dashDistance / dashDuration * MathX.Lerp( 1f, Data.AirDashEndVelocityScale, fraction );

		var velocity = controller.Velocity;
		velocity.z = MathF.Max( StopSpeed, velocity.z ) * dt * Data.AirDashDuringDrag;

		if ( controller.IsOnGround )
		{
			// Landed mid dash: it runs on toward the dash.
			velocity = ApplyFriction( velocity.WithZ( 0f ), Friction, dt );
			velocity = Accelerate( velocity, dashDirection, GroundSpeed(), Data.MoveAcceleration, dt );
		}
		else
		{
			// The game holds the keys toward the dash, relative to the camera.
			var camera = Rotation.FromYaw( EyeAngles.yaw );
			var move = new Vector2( dashDirection.Dot( camera.Forward ), dashDirection.Dot( camera.Left ) );
			velocity = ApplyAirDrag( velocity, airSpeedMax, move, dt );
			velocity = AirAccelerateVelocity( velocity, dashDirection, MathF.Max( GroundSpeed(), airSpeedMax ), airSpeedMax, 1f, 1f + Data.AirDashAccelerationPercent / 100f, dt );
		}

		controller.Velocity = velocity;
		controller.Move();

		if ( fraction >= 1f || (WorldPosition - airDashStart).WithZ( 0f ).Length >= dashDistance )
			EndAirDash();
	}

	private void EndAirDash()
	{
		MoveState = HeroMoveState.Normal;
		timeSinceDash = 0f;
		timeSinceAirDash = 0f;
		StopEffect( ref dashEffect );
	}

	private void MoveSlide( float dt )
	{
		slideTime += dt;
		slideDashFrictionTime -= dt;

		var horizontal = controller.Velocity.WithZ( 0f );
		var speed = horizontal.Length;
		var moveYaw = speed > 1f ? YawOf( horizontal ) : bodyYaw;

		// The camera steers the slide.
		var steer = DeltaAngle( moveYaw, EyeAngles.yaw );
		if ( MathF.Abs( steer ) > Data.SlideTurnMinAngle )
			moveYaw += Math.Clamp( steer, -Data.SlideTurnSpeed * dt, Data.SlideTurnSpeed * dt );

		var direction = Rotation.FromYaw( moveYaw ).Forward;
		var normal = GroundNormal();
		var slope = Vector3.GetAngle( Vector3.Up, normal );
		var downhill = normal.WithZ( 0f ).Length > 0.001f ? normal.WithZ( 0f ).Normal : Vector3.Zero;
		var steepness = InverseLerp( Data.SlideAccMinSlopeDeg, Data.SlideAccMaxSlopeDeg, slope );

		float friction;
		if ( slideDashFrictionTime > 0f )
			friction = Data.SlideDashFriction;
		else if ( slope < Data.SlideMinAngleToConsiderASlope )
			friction = slideTime < slideGrace ? Data.SlideFrictionFlatGroundGrace : Data.SlideFrictionFlatGround;
		else if ( direction.Dot( downhill ) >= 0f )
			friction = MathX.Lerp( Data.SlideFrictionMinSlope, Data.SlideFrictionMaxSlope, steepness );
		else
			friction = MathX.Lerp( Data.SlideFrictionUphillMinSlope, Data.SlideFrictionUphillMaxSlope, steepness );

		var velocity = direction * (speed * MathF.Max( 0f, 1f - friction * dt ));

		// Slopes speed the slide up, to a limit.
		if ( slope >= Data.SlideAccMinSlopeDeg && downhill.Length > 0f )
		{
			var acceleration = MathX.Lerp( Data.SlideMinSlopeAcceleration, Data.SlideMaxSlopeAcceleration, steepness ) * MathX.Lerp( Data.SlideAccMinSlopeScale, 1f, steepness );
			var limit = MathX.Lerp( Data.SlideMinSlopeMaxAccSpeed, Data.SlideMaxSlopeMaxAccSpeed, steepness );
			var before = velocity.Length;
			velocity += downhill * acceleration * dt;
			velocity = velocity.ClampLength( MathF.Max( before, limit ) );
		}

		controller.Velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - EffectiveGravity * dt );
		controller.Move();

		if ( slideEffect.IsValid() && slideEffect.ControlPoints.Count > 2 && slideEffect.ControlPoints[2].IsValid() && velocity.Length > 1f )
			slideEffect.ControlPoints[2].WorldRotation = Rotation.LookAt( velocity.WithZ( 0f ) );

		if ( !controller.IsOnGround )
			EndSlide( false );
		else if ( !input.DuckHeld && slideTime >= Data.SlideMinDuration )
			EndSlide( true );
		else if ( controller.Velocity.WithZ( 0f ).Length < Data.SlideMinSustainSpeed )
			EndSlide( false );
	}

	private Vector3 GroundNormal()
	{
		var position = WorldPosition;
		var trace = Scene.Trace.Ray( position + Vector3.Up * 4f, position - Vector3.Up * 24f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		return trace.Hit ? trace.Normal : Vector3.Up;
	}

	/// <summary>
	/// Starts a mantle when the hero, in the air, keeps pushing into a wall with a ledge it can reach: the game's
	/// mantle types (by ledge height) rise for a set time and then move over the ledge.
	/// </summary>
	private bool TryMantle( Vector3 wishDirection, float dt )
	{
		if ( wishDirection.Length <= 0f || !FindLedge( wishDirection, out var top ) )
		{
			mantlePushTime = 0f;
			return false;
		}

		mantlePushTime += dt;
		if ( mantlePushTime < Data.AutoMantlePushTime )
			return false;

		var position = WorldPosition;
		var height = top.z - position.z;
		var type = Data.MantleTypes
			.Where( x => height >= x.MinHeight && height <= x.MaxHeight )
			.OrderBy( x => MathF.Abs( x.AnimHeight - height ) )
			.FirstOrDefault();

		if ( type.AnimHeight == 0 )
			return false;

		MoveState = HeroMoveState.Mantle;
		mantleType = type;
		mantleStart = position;
		mantleRise = height + 1f;
		mantleDirection = (top - position).WithZ( 0f ).Normal;
		mantleForward = (top - position).WithZ( 0f ).Length;
		mantleTime = 0f;
		mantleSpeed = recentSpeed;
		mantlePushTime = 0f;
		controller.Velocity = Vector3.Zero;

		// Mantling right after a jump hands that jump's stamina back, so climbing costs no stamina.
		RefundJumpStamina( Data.MantleRefundWindow );
		Trigger( $"mantle_{type.AnimHeight}" );
		return true;
	}

	/// <summary>
	/// Gives back the stamina the last air jump spent when a mantle or a zipline grab followed it within the window,
	/// and reopens the air jump: the climb never costs the jump that started it.
	/// </summary>
	private void RefundJumpStamina( float window )
	{
		if ( jumpStaminaSpent <= 0f || timeSinceJumpSpent > window )
			return;

		Stamina = MathF.Min( Data.Stamina + GearStamina + BridgeStat( "MODIFIER_VALUE_STAMINA" ), Stamina + jumpStaminaSpent );
		jumpStaminaSpent = 0f;
		timeSinceJumpSpent = float.MaxValue;
		airJumped = false;
	}

	/// <summary>
	/// A ledge in front of the hero it could stand on, with room to rise to it.
	/// </summary>
	private bool FindLedge( Vector3 direction, out Vector3 top )
	{
		top = default;

		var maxHeight = Data.MantleTypes.Max( x => x.MaxHeight );
		var hull = controller.BoundingBox;
		var position = WorldPosition;

		var wall = Scene.Trace.Box( hull, position, position + direction * 12f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		if ( !wall.Hit || wall.StartedSolid || MathF.Abs( wall.Normal.z ) > 0.3f || direction.Dot( -wall.Normal ) < 0.5f )
			return false;

		// Room to rise straight up along the wall.
		var rise = Scene.Trace.Box( hull, wall.EndPosition, wall.EndPosition + Vector3.Up * (maxHeight + 1f) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		var headroom = rise.Hit ? rise.EndPosition.z - wall.EndPosition.z : maxHeight + 1f;

		// Down onto the ledge, a hull's width past the wall.
		var over = wall.EndPosition - wall.Normal.WithZ( 0f ).Normal * (hull.Size.x + 4f);
		var down = Scene.Trace.Box( hull, over + Vector3.Up * headroom, over )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		if ( !down.Hit || down.StartedSolid || down.Normal.z < 0.7f )
			return false;

		var height = down.EndPosition.z - position.z;
		if ( height < 4f || height > maxHeight )
			return false;

		top = down.EndPosition;
		return true;
	}

	private void MoveMantle( float dt )
	{
		mantleTime += dt;

		Vector3 target;
		if ( mantleTime < mantleType.VerticalTime )
		{
			target = mantleStart + Vector3.Up * (mantleRise * mantleTime / mantleType.VerticalTime);
		}
		else
		{
			var t = Math.Clamp( (mantleTime - mantleType.VerticalTime) / MathF.Max( mantleType.HorizontalTime, 0.01f ), 0f, 1f );
			target = mantleStart + Vector3.Up * mantleRise + mantleDirection * (mantleForward * t);
		}

		controller.MoveTo( target, false );
		controller.Velocity = Vector3.Zero;

		if ( mantleTime < mantleType.VerticalTime + mantleType.HorizontalTime )
			return;

		// Over the ledge, the hero carries on at the speed it came at it with (and can slide on from there).
		MoveState = HeroMoveState.Normal;
		controller.IsOnGround = true;
		controller.Velocity = mantleDirection * mantleSpeed;
		jumpedSinceGrounded = false;
		timeSinceMantle = 0f;
	}

	/// <summary>
	/// How long after a mantle crouching still slides from the speed it carried over (like out of a dash).
	/// </summary>
	private const float MantleSlideWindow = 0.3f;

	/// <summary>
	/// Grabs the cable the hero looks at when it is within the ability's mount reach (MaxMountDistance2D) with a clear
	/// line to it. The ride pulls the hero in, so the grab itself spends no time.
	/// </summary>
	private bool TryZipLine()
	{
		if ( cableNetwork is null || !cableNetwork.IsValid() || !cableNetwork.Active )
			cableNetwork = Scene.GetAllComponents<DeadlockZiplines>().FirstOrDefault( x => x.Active );

		if ( cableNetwork is null ||
			!cableNetwork.TryFindCable( EyePoint, EyeAngles.ToRotation().Forward, SpawnTeam, out var track, out var along, out var direction ) )
			return false;

		// A cable behind a wall is not in reach, however close it is.
		var sight = Scene.Trace.Ray( EyePoint, cableNetwork.WorldPoint( track, along ) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		if ( sight.Hit || sight.StartedSolid )
			return false;

		cable = track;
		cableAlong = along;
		cableDirection = direction;
		cableSpeed = DeadlockHeroData.ZipLine.LatchEndSpeed;
		cableLatchTime = 0f;
		cableHealth = Health;
		MoveState = HeroMoveState.ZipLine;
		controller.Velocity = Vector3.Zero;
		StopEffect( ref slideEffect );
		StopEffect( ref dashEffect );

		// The game refunds the jump that carried the hero to the cable.
		RefundJumpStamina( Data.ZiplineRefundWindow );
		return true;
	}

	/// <summary>
	/// Rides the cable: the grab pulls the hero under it at LatchInitialSpeed up to LatchSpeed, then the ride runs
	/// along at a speed that builds at ZipAcc toward ZipSpeedInner at the start of a cable and ZipSpeedOuter at its
	/// end, times the lane's own bonus. The hero hangs a body below the cable and is steered, so it still collides and
	/// shoots; the end of the cable or a wall lets go.
	/// </summary>
	private void MoveZipLine( float dt )
	{
		// A hit on the cable knocks the hero off it. The health is the host's settled damage, so this reads the same
		// on the machine riding and on the host; the immunity a knockdown leaves is the entry's DamageCooldown.
		bool struck = Health < cableHealth;
		cableHealth = Health;
		if ( struck && Time.Now >= cableKnockOffUntil && KnockOffCable() ) return;

		var zip = DeadlockHeroData.ZipLine;
		var length = MathF.Max( cable.Length, 1f );
		var target = MathX.Lerp( zip.SpeedInner, zip.SpeedOuter, Math.Clamp( cableAlong / length, 0f, 1f ) );
		target *= cable.SpeedScale( cableAlong, cableDirection, SpawnTeam );
		target *= 1f + DeadlockBridgeBonus.For( GameObject, "MODIFIER_VALUE_ZIP_LINE_SPEED_PERCENTAGE" ) * .01f;
		cableSpeed = Approach( cableSpeed, target, zip.Acceleration * dt );

		var hanging = cableNetwork.WorldPoint( cable, cableAlong ) - Vector3.Up * (StandingHeight + 12f);
		var pull = hanging - WorldPosition;

		// Under the cable, the ride carries the hero along it; until then, the grab reels it in.
		var reeling = cableLatchTime < zip.LatchMaxTime && pull.Length > 24f;
		var speed = reeling ? MathX.Lerp( zip.LatchInitialSpeed, zip.LatchSpeed, cableLatchTime / MathF.Max( zip.LatchMaxTime, 0.01f ) ) : cableSpeed;
		cableLatchTime += dt;

		if ( !reeling )
		{
			cableAlong += cableDirection * cableSpeed * dt;
			if ( cableAlong <= 0f || cableAlong >= cable.Length || !cableNetwork.CanRide( cable, SpawnTeam, cableAlong ) )
			{
				cableAlong = Math.Clamp( cableAlong, 0f, cable.Length );
				EndZipLine( true );
				return;
			}
		}

		// A wall between the hero and the cable ends the ride where it stands rather than pushing through it.
		var step = pull.ClampLength( speed * dt );
		var sweep = Scene.Trace.Box( controller.BoundingBox, WorldPosition, WorldPosition + step )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		if ( sweep.Hit )
		{
			EndZipLine( false );
			return;
		}

		controller.Velocity = step / dt;
		controller.Move();
	}

	/// <summary>
	/// Lets go of the cable. A dismount at the end of the ride keeps the ride's speed along the cable, held between
	/// DismountHorizontalMinSpeedPercent and _MaxSpeedPercent of the ride speed and under m_flDismountSpeedMax, and
	/// falls at DismountVerticalSpeed; anything else (a wall, a lost cable) just drops the hero.
	/// </summary>
	private void EndZipLine( bool dismount )
	{
		var zip = DeadlockHeroData.ZipLine;
		MoveState = HeroMoveState.Normal;
		cableLatchTime = 0f;

		if ( dismount && cable is not null && cableNetwork.IsValid() )
		{
			var tangent = cableNetwork.WorldTangent( cable, cableAlong, cableDirection ).WithZ( 0f );
			var horizontal = tangent.Length > 0.01f ? tangent.Normal : Rotation.FromYaw( bodyYaw ).Forward;
			var lowest = MathF.Min( zip.DismountMinSpeedPercent, zip.DismountMaxSpeedPercent ) * .01f * zip.SpeedOuter;
			var highest = MathF.Min( zip.DismountMaxSpeedPercent * .01f * zip.SpeedOuter, zip.DismountSpeedMax );
			controller.Velocity = horizontal * Math.Clamp( cableSpeed, lowest, MathF.Max( lowest, highest ) ) - Vector3.Up * zip.DismountVerticalSpeed;
		}
		else
		{
			controller.Velocity = controller.Velocity.WithZ( MathF.Min( controller.Velocity.z, 0f ) );
		}

		// Off the line, the hero has its aerial moves again.
		jumpedSinceGrounded = true;
		airJumped = false;
		airDashed = false;
		wallJumps = 0;
		cable = null;
	}

	/// <summary>
	/// A hit takes the hero off the cable the way the game's knockdown does: the ride ends, the body is thrown up by
	/// the entry's m_flZiplineKnockdownUpImpulse (400) and the protection slow lands. False when the entry that
	/// names those numbers is not mounted, which leaves the ride running.
	/// </summary>
	private bool KnockOffCable()
	{
		if ( DeadlockZiplines.KnockOff is not { } spec ) return false;

		EndZipLine( false );
		controller.Velocity = controller.Velocity.WithZ( spec.UpImpulse );
		cableKnockOffUntil = Time.Now + spec.Immunity;
		// One percentage covers a status's whole length, so m_ZipLineSlowModifier's ramp reads as a flat slow.
		DeadlockStatus.Apply( GameObject, new DeadlockStatusSpec
		{
			Name = spec.SlowName,
			Duration = spec.SlowDuration,
			SlowPercent = spec.SlowPercent,
		} );
		return true;
	}

	private void UpdateFacing( Vector3 wishDirection, float dt )
	{
		var previous = bodyYaw;
		var aimYaw = EyeAngles.yaw;
		var horizontal = controller.Velocity.WithZ( 0f );

		// A fleeing body faces its travel, not where the player looks.
		if ( fearSteering )
		{
			bodyYaw = ApproachAngle( bodyYaw, fearYaw, BodyTurnSpeed * dt );
			turnTime = 0f;
			bodyYaw = NormalizeAngle( bodyYaw );
			bodyYawRate = DeltaAngle( previous, bodyYaw ) / dt;
			return;
		}

		switch ( MoveState )
		{
			case HeroMoveState.GroundDash:
				// One dash animation: the body turns to the dash.
				bodyYaw = ApproachAngle( bodyYaw, YawOf( dashDirection ), 1440f * dt );
				turnTime = 0f;
				break;

			case HeroMoveState.Slide:
				if ( horizontal.Length > 1f )
					bodyYaw = ApproachAngle( bodyYaw, YawOf( horizontal ), 1440f * dt );
				turnTime = 0f;
				break;

			case HeroMoveState.Normal when meleePhase is MeleePhase.Charging or MeleePhase.Attacking:
				bodyYaw = ApproachAngle( bodyYaw, YawOf( meleeDirection.Length > 0f ? meleeDirection : Rotation.FromYaw( aimYaw ).Forward ), 1440f * dt );
				turnTime = 0f;
				break;

			case HeroMoveState.Mantle:
				bodyYaw = ApproachAngle( bodyYaw, YawOf( mantleDirection ), 1440f * dt );
				turnTime = 0f;
				break;

			case HeroMoveState.ZipLine:
			{
				// Hanging under the cable, the body follows the ride but the gun still answers the camera.
				var tangent = cable is null ? Vector3.Zero : cableNetwork.WorldTangent( cable, cableAlong, cableDirection ).WithZ( 0f );
				bodyYaw = ApproachAngle( bodyYaw, tangent.Length > 0.01f ? YawOf( tangent ) : aimYaw, 720f * dt );
				turnTime = 0f;
				break;
			}

			default:
				var moving = wishDirection.Length > 0f || horizontal.Length > 30f || !controller.IsOnGround;
				if ( moving || !animator.IsValid() || !animator.IsPlaying )
				{
					bodyYaw = ApproachAngle( bodyYaw, aimYaw, BodyTurnSpeed * dt );
					turnTime = 0f;
				}
				else if ( turnTime > 0f )
				{
					// The turn animation turns the body.
					turnTime -= dt;
					bodyYaw += animator.RootMotion.Rotation.Yaw();
				}
				else if ( MathF.Abs( DeltaAngle( bodyYaw, aimYaw ) ) > TurnInPlaceAngle )
				{
					Trigger( DeltaAngle( bodyYaw, aimYaw ) > 0f ? "turn_left_90" : "turn_right_90" );
					turnTime = 0.55f;
				}
				break;
		}

		bodyYaw = NormalizeAngle( bodyYaw );
		bodyYawRate = DeltaAngle( previous, bodyYaw ) / dt;
	}

	/// <summary>The body's facing, for the possession layer's replicated animation state.</summary>
	internal float BodyYaw => bodyYaw;

	/// <summary>The move input the last simulated frame used, for the replicated animation state.</summary>
	internal Vector2 LastMoveInput => input.Move;

	/// <summary>The base action the graph played last update, replicated to drive a possessed hero's proxies.</summary>
	internal string LastBaseAction { get; private set; }

	private void Animate( Vector3 wishDirection, float dt )
	{
		if ( !animator.IsValid() || !body.IsValid() )
			return;

		var velocity = controller.Velocity;
		var horizontal = velocity.WithZ( 0f );
		var facing = Rotation.FromYaw( bodyYaw );
		var speed = horizontal.Length;
		var grounded = controller.IsOnGround;
		var moving = wishDirection.Length > 0f || speed > 30f;
		var crouched = IsCrouching || MoveState == HeroMoveState.Slide;

		crouchFraction = Approach( crouchFraction, crouched ? 1f : 0f, dt / 0.2f );

		var baseAction = pendingAction ?? HeldAction();
		pendingAction = null;
		LastBaseAction = baseAction;

		ApplyAnimation( new AnimFrame
		{
			BodyYaw = bodyYaw,
			Forward = horizontal.Dot( facing.Forward ),
			Strafe = horizontal.Dot( facing.Left ),
			MoveSpeed = speed,
			Vertical = velocity.z,
			CrouchFraction = crouchFraction,
			LookHeading = Math.Clamp( DeltaAngle( bodyYaw, EyeAngles.yaw ), -90f, 90f ),
			LookPitch = Math.Clamp( -EyeAngles.pitch, -90f, 90f ),
			TurnSpeed = bodyYawRate,
			InputForward = input.Move.x,
			InputRight = -input.Move.y,
			MovementType = !grounded ? "in_air" : moving ? "running" : speed > 5f ? "run_to_stop" : "",
			AimSet = !grounded ? "in_air"
				: MoveState == HeroMoveState.Slide ? "slide"
				: IsCrouching ? (moving ? "crouch_run" : "crouch")
				: moving ? "run" : "idle",
			BaseState = wallAttach.Length > 0 ? wallAttach : IsOutOfCombat ? "out_of_combat" : "",
			HeroActionSource = MoveState == HeroMoveState.Mantle ? "mantle" : "",
			BaseAction = baseAction,
		}, dt );
	}

	/// <summary>One frame of animation state, computed by whoever is driving the hero.</summary>
	internal struct AnimFrame
	{
		public float BodyYaw, Forward, Strafe, MoveSpeed, Vertical, CrouchFraction, LookHeading, LookPitch, TurnSpeed, InputForward, InputRight;
		public string MovementType, AimSet, BaseState, HeroActionSource, BaseAction;
	}

	/// <summary>
	/// Poses the body for one frame of animation state. The host drives it from its own simulation; a possessed
	/// hero's proxies drive it from the possession layer's replicated state (see HeroPossession).
	/// </summary>
	internal void ApplyAnimation( in AnimFrame frame, float dt )
	{
		if ( !animator.IsValid() || !body.IsValid() )
			return;

		body.WorldRotation = Rotation.FromYaw( frame.BodyYaw );

		animator.SetFloat( "forward_speed", frame.Forward );
		animator.SetFloat( "strafe_speed", frame.Strafe );
		animator.SetFloat( "move_speed", frame.MoveSpeed );
		animator.SetFloat( "vertical_speed", frame.Vertical );
		animator.SetFloat( "crouch_fraction", frame.CrouchFraction );
		animator.SetFloat( "look_heading", frame.LookHeading );
		animator.SetFloat( "look_pitch", frame.LookPitch );
		animator.SetFloat( "turn_speed", frame.TurnSpeed );
		animator.SetFloat( "input_forward", frame.InputForward );
		animator.SetFloat( "input_right", frame.InputRight );

		animator.SetId( "movement_type", frame.MovementType );
		animator.SetId( "aim_set", frame.AimSet );
		animator.SetId( "base_state", frame.BaseState );
		animator.SetId( "hero_action_source", frame.HeroActionSource );
		animator.SetId( "base_action", frame.BaseAction );

		animator.Step( dt );
	}

	/// <summary>
	/// Sets the graph's <c>base_action</c> for its next update. The game's graphs take actions (jumps, dashes,
	/// turns) for a single update and start them again while they stay set; states like sliding stay set.
	/// The abilities play their cast animations through it too.
	/// </summary>
	internal void Trigger( string action ) => pendingAction = action;

	/// <summary>
	/// Melee, as the game's hold melee does it: a press released quickly swings a light attack (alternating the two
	/// light swings); held, a heavy attack charges (slowing the hero to the charge move speed) and strikes by itself
	/// once charged. Attacks lunge where the camera looks along their movement speed curve, then slow the hero over
	/// their speed bonus curve, and have a cooldown.
	/// </summary>
	private void UpdateMelee( float dt )
	{
		parry.Update( dt, this );

		// The innate parry opens its own window and cancels a swing still winding up.
		if ( input.ParryPressed && parry.Press( this, meleePhase == MeleePhase.Attacking ) &&
			meleePhase is MeleePhase.Holding or MeleePhase.Charging )
		{
			meleePhase = MeleePhase.None;
			meleeTime = 0.0f;
			StopEffect( ref meleeChargeEffect );
		}

		switch ( meleePhase )
		{
			case MeleePhase.None:
				if ( input.MeleePressed && meleeCooldown <= 0f && !AbilitiesMoving && !DeadlockStatus.IsStunned( GameObject ) &&
					MoveState is HeroMoveState.Normal or HeroMoveState.Slide )
				{
					parry.MeleePressed( this );
					meleePhase = MeleePhase.Holding;
					meleeTime = 0f;
					combatTime = OutOfCombatDelay;
				}
				break;

			case MeleePhase.Holding or MeleePhase.Charging when DeadlockStatus.IsStunned( GameObject ):
				// A stun interrupts a swing still winding up.
				meleePhase = MeleePhase.None;
				meleeTime = 0f;
				StopEffect( ref meleeChargeEffect );
				break;

			case MeleePhase.Holding:
				meleeTime += dt;

				if ( !input.MeleeHeld )
				{
					StartMeleeAttack( false );
				}
				else if ( meleeTime >= Data.LightMeleeMaxHoldTime )
				{
					meleePhase = MeleePhase.Charging;
					meleeTime = 0f;
					meleeDirection = MeleeAim( false );
					if ( MoveState == HeroMoveState.Slide )
						EndSlide( false );

					meleeChargeEffect = PlayEffect( Data.MeleeHoldParticle, WorldPosition, Rotation.FromYaw( EyeAngles.yaw ), true, attachment: "palm_L" );
				}
				break;

			case MeleePhase.Charging:
				meleeTime += dt;
				meleeDirection = MeleeAim( false );

				// The heavy attack strikes once melee has been held its required hold time (from the press).
				if ( meleeTime >= Data.HeavyMeleeRequiredHoldTime - Data.LightMeleeMaxHoldTime )
					StartMeleeAttack( true );
				break;

			case MeleePhase.Attacking:
				meleeTime += dt;

				// A heavy attack hits as its lunge ends.
				var lungeEnd = meleeAttack?.MovementSpeed?.End ?? 0f;
				if ( meleeHeavy && !meleeHit && meleeTime >= lungeEnd )
				{
					meleeHit = true;
					StrikeMelee();
					Trigger( "melee_heavy" );
					PlayEffect( meleeAttack?.SwingParticle, WorldPosition + Vector3.Up * (StandingHeight * 0.6f), Rotation.LookAt( meleeDirection ), false );
				}

				if ( meleeTime >= MathF.Max( meleeAttack?.StateTime ?? 0.5f, lungeEnd + 0.05f ) )
					meleePhase = MeleePhase.None;
				break;
		}
	}

	private void StartMeleeAttack( bool heavy )
	{
		meleeHeavy = heavy;
		meleeAir = !controller.IsOnGround;
		meleeAttack = heavy ? (meleeAir ? Data.HeavyAirMelee : Data.HeavyMelee) : Data.LightMelee;
		meleePhase = MeleePhase.Attacking;
		DeadlockVents.Reveal( GameObject );
		meleeTime = 0f;
		meleeHit = false;
		meleeDirection = MeleeAim( heavy && meleeAir );
		// A light swing pays the item drawback whole: the boxing glove's 1.5x light cooldown.
		meleeCooldown = (meleeAttack?.Cooldown ?? 0.75f) * (meleeHeavy ? 1f : DeadlockItemActives.LightMeleeCooldownMult( GameObject ));
		combatTime = OutOfCombatDelay;

		StopEffect( ref meleeChargeEffect );
		if ( MoveState == HeroMoveState.Slide )
			EndSlide( false );

		var chest = WorldPosition + Vector3.Up * (StandingHeight * 0.6f);
		var facing = Rotation.LookAt( meleeDirection );
		DeadlockMapAudio.PlayEvent( meleeAttack?.DashSound, GameObject, chest );
		DeadlockVoice.Meleed( this, heavy );

		if ( heavy )
		{
			PlayEffect( meleeAttack?.AttackParticle, chest, facing, true );
		}
		else
		{
			StrikeMelee();
			Trigger( meleeSecondSwing ? "melee_light2" : "melee_light1" );
			meleeSecondSwing = !meleeSecondSwing;
			PlayEffect( meleeAttack?.SwingParticle, chest, facing, false );
		}
	}

	/// <summary>
	/// What a melee strike finds along its aim: practice objects take their contact (unchanged), anything else
	/// damageable the hero's own light or heavy melee damage (m_mapStartingStats ELightMeleeDamage /
	/// EHeavyMeleeDamage). No button behind a target is pressed when the strike hit something.
	/// </summary>
	private void StrikeMelee()
	{
		if ( Scene.IsEditor || IsProxy ) return;
		if ( !Networking.IsHost || !float.IsFinite( Data.MeleeReach ) || Data.MeleeReach <= 0 )
		{
			TryPracticeButton();
			return;
		}

		// Use full view pitch for floor props even when the lunge is horizontal.
		var eye = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
		var reach = Data.MeleeReach + MathF.Max( 0f, abilities?.MeleeReachBonus ?? 0f );
		var trace = Scene.Trace.Ray( eye, eye + EyeAngles.ToRotation().Forward * reach )
			.Radius( 8 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run();
		if ( !trace.Hit || trace.StartedSolid || !trace.GameObject.IsValid() )
		{
			TryPracticeButton();
			return;
		}

		var receiver = trace.GameObject.GetComponentInParent<Component.IDamageable>();
		if ( receiver is DeadlockCourtBall or DeadlockPracticeBall ||
			receiver is DeadlockPracticeTarget cabinet && cabinet.Sacrifice.IsValid() )
		{
			var contact = new DamageInfo { Attacker = GameObject, Position = trace.EndPosition, Damage = 1 };
			contact.Tags.Add( "melee" );
			if ( meleeHeavy ) contact.Tags.Add( "heavy" );
			receiver.OnDamage( contact );
			DeadlockMapAudio.PlayEvent( meleeAttack?.HitDebrisSound, trace.EndPosition );
			return;
		}

		// Practice targets between offerings stay props, and a miss still works the buttons.
		if ( receiver is not null && receiver is not (DeadlockCourtBall or DeadlockPracticeBall or DeadlockPracticeTarget) )
		{
			var damage = ((meleeHeavy ? Data.HeavyMeleeDamage : Data.LightMeleeDamage) + boonMeleeDamage) * (1 + GearMeleeDamage * .01f) *
				DeadlockStatus.DamageDealtScale( GameObject );
			var hit = new DamageInfo { Attacker = GameObject, Position = trace.EndPosition, Damage = damage };
			hit.Tags.Add( "melee" );
			if ( meleeHeavy ) hit.Tags.Add( "heavy" );
			if ( damage > 0 )
			{
				DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
				receiver.OnDamage( hit );
				DeadlockItemActives.NotifyHit( GameObject, trace.GameObject, damage, melee: true );
				NotifyMeleeDealt( meleeHeavy );
				abilities?.NotifyMeleeHit( trace.GameObject, meleeHeavy );
				StrikeRiders( receiver, trace.GameObject, trace.EndPosition, damage );
				DeadlockMapAudio.PlayEvent( MeleeImpact( receiver ), trace.EndPosition );
				return;
			}
		}
		TryPracticeButton();
	}

	/// <summary>
	/// What a running cast adds to the strike that just landed: its spirit melee damage as its own spirit hit, and
	/// its non-hero lifesteal as a heal on the hero. Both are the game's melee riders on Baba's Bench Run.
	/// </summary>
	private void StrikeRiders( Component.IDamageable receiver, GameObject victim, Vector3 at, float damage )
	{
		var spirit = abilities?.MeleeSpiritDamage( meleeHeavy ) ?? 0f;
		if ( spirit > 0f )
		{
			var rider = new DamageInfo { Attacker = GameObject, Position = at, Damage = spirit };
			rider.Tags.Add( "spirit" );
			rider.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( victim, rider );
			receiver.OnDamage( rider );
			NotifyAbilityHit( victim, rider.Damage );
		}

		var lifesteal = abilities?.MeleeLifestealNonHeroPercent ?? 0f;
		if ( lifesteal > 0f && victim.GetComponentInParent<DeadlockHero>() is null )
			Heal( damage * lifesteal * .01f );
	}

	/// <summary>
	/// The impact a strike is heard as, the game's own split: m_strHitHeroSound for a hero, m_strHitSound for an
	/// NPC, and the physics cue for everything else.
	/// </summary>
	private string MeleeImpact( Component.IDamageable receiver )
		=> receiver is DeadlockHero ? meleeAttack?.HitHeroSound
			: receiver is BaseCombatNpc or DeadlockMidbossDrop ? meleeAttack?.HitSound
			: meleeAttack?.HitDebrisSound;

	private DeadlockHideoutButton practiceFocus;
	private float nextPracticeScan;

	private DeadlockHideoutButton PracticeTarget( bool use )
	{
		DeadlockHideoutButton control = null;
		bool nearbyGift = false;
		foreach ( var button in Scene.GetAllComponents<DeadlockHideoutButton>() )
		{
			if ( button.CanTrain && button.FacingControl( this ) ) control ??= button;
			if ( use && !nearbyGift && button.Present.IsValid() && button.CanOpen( GameObject ) ) nearbyGift = true;
		}
		if ( nearbyGift )
		{
			var hit = Aim( 256 );
			if ( hit.Hit && !hit.StartedSolid && hit.GameObject.IsValid() &&
				hit.GameObject.GetComponentInParent<DeadlockHideoutButton>() is { } gift && gift.CanOpen( GameObject ) )
				return gift;
		}
		return control;
	}

	private string PracticeLabel( DeadlockHideoutButton target )
	{
		if ( !target.IsValid() || !target.Active ) return null;
		if ( target.Present.IsValid() ) return target.CanOpen( GameObject ) ? "Open present" : null;
		if ( !target.CanTrain ) return null;
		if ( input.DuckHeld && target.Practice.SupportsLaneTest )
			return target.Practice.LaneTestRunning ? "Stop lane drill" : "Start lane drill";
		return FastCooldowns ? "Restore normal cooldowns" : "Enable fast cooldowns";
	}

	private void DrawPracticeHint()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || KnockedOut || toggleDelay > 0 ||
			!Scene.Camera.IsValid() || Data is null || DeadlockHud.Covered( this ) ) return;
		// Limit idle queries. A press always resolves the current target again.
		if ( Time.Now >= nextPracticeScan )
		{
			nextPracticeScan = Time.Now + .1f;
			practiceFocus = PracticeTarget( true );
		}
		if ( PracticeLabel( practiceFocus ) is { } label )
			DeadlockInteractPrompt.Draw( practiceFocus, [new DeadlockInteractPrompt.Row( DeadlockHud.Key( this ), label )] );
	}

	// While a player possesses the hero, this draws on their machine instead of the host's.
	internal void DrawPossessedHint() => DrawPracticeHint();

	private void TryPracticeButton( bool use = false )
	{
		if ( toggleDelay > 0f || Scene.IsEditor || IsProxy ) return;
		if ( !use )
		{
			foreach ( var pickup in Scene.GetAllComponents<DeadlockTeamPickup>() )
			{
				if ( !pickup.TryPunch( this, meleeDirection ) ) continue;
				toggleDelay = .5f;
				return;
			}
		}
		var button = PracticeTarget( use );
		if ( !button.IsValid() ) return;
		if ( button.Present.IsValid() )
		{
			if ( button.TryOpen( GameObject ) ) toggleDelay = .5f;
			return;
		}
		if ( use && input.DuckHeld && button.Practice.SupportsLaneTest )
		{
			if ( button.TryDrill( this ) ) toggleDelay = .5f;
			return;
		}
		if ( !button.TryToggle( this, !FastCooldowns ) ) return;
		practiceButton = FastCooldowns ? null : button;
		toggleDelay = .5f;
	}

	/// <summary>
	/// Where a melee goes: flat along the camera, or with an air heavy attack, along the camera's pitch too.
	/// </summary>
	private Vector3 MeleeAim( bool withPitch )
	{
		var rotation = withPitch ? EyeAngles.ToRotation() : Rotation.FromYaw( EyeAngles.yaw );
		return rotation.Forward;
	}

	private bool MeleeLunging => meleePhase == MeleePhase.Attacking && meleeAttack?.MovementSpeed is { } curve && meleeTime < curve.End;

	private void MoveMeleeLunge( float dt )
	{
		// The attack moves at its movement speed curve plus its speed bonus curve (negative: the heavy lunge starts
		// slower), then hands the hero back its own control.
		var bonus = meleeAttack.SpeedBonus is { } bonusCurve && meleeTime <= bonusCurve.End ? bonusCurve.Evaluate( meleeTime ) : 0f;
		var speed = MathF.Max( 0f, meleeAttack.MovementSpeed.Evaluate( meleeTime ) + bonus );
		var velocity = meleeDirection * speed;

		// Ground lunges follow the ground; an air heavy attack flies where it aims.
		if ( !(meleeHeavy && meleeAir) )
			velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - EffectiveGravity * dt );

		controller.Velocity = velocity;
		controller.Move();

		// Out of the lunge, the hero keeps going at no more than its running speed.
		if ( meleeTime + dt >= meleeAttack.MovementSpeed.End )
			controller.Velocity = controller.Velocity.WithZ( 0f ).ClampLength( GroundSpeed() ).WithZ( controller.Velocity.z );
	}

	/// <summary>
	/// The graph's held <c>base_action</c>: a heavy melee's charge and lunge, or sliding.
	/// </summary>
	private string HeldAction()
	{
		if ( meleePhase == MeleePhase.Charging )
			return "melee_charging";

		if ( meleeHeavy && MeleeLunging )
			return meleeAir ? "melee_air_dashing" : "melee_ground_dashing";

		return MoveState == HeroMoveState.Slide ? "Sliding" : "";
	}

	private void FollowAttachment( MovementEffect playing )
	{
		if ( playing.Attachment is null || !playing.Body.IsValid() || !body.IsValid() )
			return;

		if ( body.GetAttachment( playing.Attachment ) is { } attachment )
			playing.Body.WorldTransform = attachment;
	}

	/// <summary>
	/// Plays one of the movement abilities' particle systems the way the game binds them: control point 0 at
	/// <paramref name="origin"/> (the feet), 1 at the body (or <paramref name="body"/>), 2 at the origin facing
	/// <paramref name="facing"/>, and 3 holding <paramref name="values"/>. With <paramref name="follow"/> they move
	/// with the hero; otherwise the effect stays where it started, or with <paramref name="parent"/> on it.
	/// </summary>
	// A VData particle name that resolves to no definition plays nothing. Named once per path: the same missing
	// effect fires on every dash, jump or shot, so an unguarded line would follow the frame rate.
	private static readonly HashSet<string> missingEffects = new( StringComparer.OrdinalIgnoreCase );
	private static readonly object missingEffectsLock = new();

	internal DeadlockParticleEffect PlayEffect( string path, Vector3 origin, Rotation facing, bool follow, Transform? body = null, Vector3? values = null, string attachment = null, GameObject parent = null )
	{
		if ( DeadlockParticleSystem.Load( path ) is not { } system )
		{
			if ( !string.IsNullOrWhiteSpace( path ) )
			{
				bool first;
				lock ( missingEffectsLock )
					first = missingEffects.Add( path );
				if ( first )
					Log.Warning( $"{Hero}: no mounted particle definition for '{path}', so this effect plays nothing." );
			}
			return null;
		}

		var root = new GameObject( true, "Effect" );
		root.WorldPosition = origin;
		root.WorldRotation = facing;
		if ( follow || parent.IsValid() )
			root.SetParent( parent.IsValid() ? parent : GameObject, true );

		var bodyPoint = new GameObject( true, "Body" );
		bodyPoint.SetParent( root, false );
		bodyPoint.WorldTransform = body ?? new Transform( origin + Vector3.Up * (StandingHeight * 0.55f), facing );

		var facingPoint = new GameObject( true, "Facing" );
		facingPoint.SetParent( root, false );
		facingPoint.WorldRotation = facing;

		var effect = root.Components.Create<DeadlockParticleEffect>();
		effect.ControlPoints = [root, bodyPoint, facingPoint];
		if ( values is { } value )
			effect.ControlPointValues = [new DeadlockControlPointValue { ControlPoint = 3, Value = value }];
		effect.Particle = system;

		movementEffects.Add( new MovementEffect { Effect = effect, Attachment = attachment, Body = bodyPoint } );
		FollowAttachment( movementEffects[^1] );
		return effect;
	}

	/// <summary>
	/// Stops a following effect emitting; what it already emitted plays out where it is.
	/// </summary>
	internal static void StopEffect( ref DeadlockParticleEffect effect )
	{
		if ( effect.IsValid() )
		{
			effect.StopEmission();
			effect.GameObject.SetParent( null, true );
		}

		effect = null;
	}

	/// <summary>
	/// Removes effects that have played out.
	/// </summary>
	private void UpdateEffects( float dt )
	{
		for ( var i = movementEffects.Count - 1; i >= 0; i-- )
		{
			var playing = movementEffects[i];
			playing.Age += dt;
			FollowAttachment( playing );

			if ( !playing.Effect.IsValid() )
			{
				movementEffects.RemoveAt( i );
				continue;
			}

			// Finished (it gets a moment to start), or going on far longer than any of them should.
			if ( (playing.Age > 0.5f && !playing.Effect.IsPlaying && playing.Effect != slideEffect && playing.Effect != dashEffect && playing.Effect != meleeChargeEffect) || playing.Age > 30f )
			{
				playing.Effect.GameObject.Destroy();
				movementEffects.RemoveAt( i );
			}
		}
	}

	private void UpdateCamera()
	{
		var camera = Camera ?? Scene.Camera;
		if ( !camera.IsValid() )
			return;

		var rotation = EyeAngles.ToRotation();
		var pivot = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );

		var shoulder = Scene.Trace.Ray( pivot, pivot + rotation.Right * CameraShoulder )
			.Radius( 8f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		var back = Scene.Trace.Ray( shoulder.EndPosition, shoulder.EndPosition + rotation.Backward * CameraDistance )
			.Radius( 8f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( PassableTag )
			.Run();

		camera.WorldPosition = back.EndPosition;
		camera.WorldRotation = rotation;

		// The weapon's own zoom (right click while it isn't the melee action) falls the FOV in and back out.
		camera.FieldOfView = ZoomFieldOfView( input.Zoom, Time.Delta );
	}

	/// <summary>
	/// The field of view a held zoom stands at: the camera falls from the hero's own FOV to the weapon's
	/// m_flZoomFOV over the weapon's own m_flIronSightsTime (the camera sequence's 0.1s lerp when it names none),
	/// and comes back out over that sequence's 0.12s. The overlay follows the same held state.
	/// </summary>
	internal float ZoomFieldOfView( bool held, float dt )
	{
		var weapon = Primary;
		var zooming = held && weapon is { CanZoom: true };
		var take = zooming ? weapon.ZoomInTime : weapon?.ZoomOutTime ?? .12f;
		zoomFraction = Math.Clamp( zoomFraction + (zooming ? dt : -dt) / MathF.Max( .01f, take ), 0f, 1f );
		return weapon is { CanZoom: true } zoomed ? MathX.Lerp( CameraFieldOfView, zoomed.ZoomFov, zoomFraction ) : CameraFieldOfView;
	}

	/// <summary>
	/// The cue a zoom makes as it goes in and as it comes back out (m_strZoomInSound, m_strZoomOutSound), played once
	/// per change of the held state on the weapon that was zoomed.
	/// </summary>
	private void TickZoomCue()
	{
		var weapon = Primary;
		var zooming = input.Zoom && weapon is { CanZoom: true };
		if ( zooming == zoomCued ) return;
		zoomCued = zooming;
		if ( zooming ) zoomCuedWeapon = weapon;
		DeadlockMapAudio.PlayEvent( zooming ? zoomCuedWeapon?.ZoomInSound : zoomCuedWeapon?.ZoomOutSound, GameObject, Muzzle );
	}

	private static float NormalizeAngle( float angle )
	{
		angle %= 360f;
		return angle > 180f ? angle - 360f : angle < -180f ? angle + 360f : angle;
	}

	/// <summary>
	/// The signed shortest turn from one angle to another, positive to the left.
	/// </summary>
	internal static float DeltaAngle( float from, float to ) => NormalizeAngle( to - from );

	internal static float ApproachAngle( float from, float to, float step )
	{
		var delta = DeltaAngle( from, to );
		return from + Math.Clamp( delta, -step, step );
	}

	private static float Approach( float from, float to, float step )
		=> from < to ? MathF.Min( from + step, to ) : MathF.Max( from - step, to );

	private static float InverseLerp( float a, float b, float value )
		=> b == a ? 0f : Math.Clamp( (value - a) / (b - a), 0f, 1f );
}

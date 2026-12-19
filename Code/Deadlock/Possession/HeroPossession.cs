using System;

namespace Deadlock;

/// <summary>
/// Makes a <see cref="DeadlockHero"/> playable in a hosted game like Sandbox: a player who presses use on it
/// possesses it. Their own pawn stays where it stood, frozen the way the drive tool freezes it (no input, no
/// pressing, its body physics off), the hero takes that connection's input on the host, and the possessor's own
/// machine drives the camera over the hero's shoulder from their pawn's eye angles. Hero death, an eject bind or
/// holding use hands the player back their pawn, exactly where they left it.
/// </summary>
/// <remarks>
/// Input reaches the host through the connection itself (<c>Connection.Down</c>/<c>Pressed</c>, the engine's
/// replicated user commands - the same source the Sandbox game's seats and weapons read), and look angles ride the
/// pawn's own synced <c>PlayerController.EyeAngles</c>, which keep following the mouse while the pawn is frozen.
/// </remarks>
[Title( "Deadlock Hero Possession" ), Category( "Deadlock" ), Icon( "sports_martial_arts" )]
public sealed partial class HeroPossession : Component, Component.IPressable, ICameraModifier
{
	/// <summary>How long use must be held to leave the hero, in seconds.</summary>
	private const float EjectHoldTime = 0.4f;

	/// <summary>The pawn playing the hero, set by the host. Invalid or null when nobody does.</summary>
	[Sync] public GameObject Possessor { get; private set; }

	public bool IsPossessed => Possessor.IsValid();

	// The host's animation state for the proxies: the graph's base action (its own repeat semantics apply, same
	// as the host's frame) plus the bits a proxy cannot derive from the interpolated transform.
	[Sync] public string AnimBaseAction { get; private set; } = "";
	[Sync] public float AnimBodyYaw { get; private set; }
	[Sync] public byte AnimMoveState { get; private set; }
	[Sync] public bool AnimOutOfCombat { get; private set; }
	[Sync] public float AnimInputForward { get; private set; }
	[Sync] public float AnimInputRight { get; private set; }

	// Per possession. The host's copy comes from the possessor's own binds, sent with the possess request;
	// the possessor's machine reads its own convars for the camera and the HUD.
	private HeroBinds.Table _hostBinds;
	private HeroBinds.Table _localBinds;
	private string _possessorBinds;
	private Connection _possessorConnection;
	private float _ejectHold;

	// Local application of the possession to this peer's pawn copy, driven off the synced possessor so late
	// joiners apply it too.
	private bool _applied;
	private GameObject _appliedPawn;
	private PawnFreeze _freeze;
	private DeadlockHero _hero;
	private string _tooltipTitle;
	private float _cameraFov = 90f;

	int ICameraModifier.CameraOrder => 100;

	protected override void OnStart()
	{
		_hero = GetComponent<DeadlockHero>();
	}

	protected override void OnUpdate()
	{
		if ( !IsProxy && Networking.IsHost )
		{
			HostTick();
			WriteAnimState();
		}

		ApplyWatch();

		if ( IsProxy && IsPossessed )
			ProxyAnimate();

		if ( IsPossessed && IsLocalPossessor( Possessor ) )
			PossessorTick();
	}

	protected override void OnDisabled()
	{
		// The hero going away (tool removal, scene change) hands the pawn back on every peer.
		if ( _applied )
			Restore( _appliedPawn );
	}

	// Host ------------------------------------------------------------------

	private void HostTick()
	{
		if ( !IsPossessed )
			return;

		var connection = PossessorConnection();
		if ( connection is null || !Possessor.IsValid() || _hero is not { IsValid: true } )
		{
			Release();
			return;
		}

		// A knocked out hero hands the player back; the hero keeps its own recovery.
		if ( _hero.KnockedOut )
		{
			Release();
			return;
		}

		_hostBinds ??= new HeroBinds.Table( _possessorBinds );

		// Hold use to leave, or press the eject bind.
		if ( _hostBinds.Down( connection, HeroBinds.Use ) )
		{
			_ejectHold += Time.Delta;
			if ( _ejectHold >= EjectHoldTime )
			{
				Release();
				return;
			}
		}
		else
		{
			_ejectHold = 0f;
		}

		if ( _hostBinds.Pressed( connection, HeroBinds.Eject ) )
			Release();
	}

	private void Release()
	{
		_ejectHold = 0f;
		_possessorConnection = null;
		_hostBinds = null;
		_possessorBinds = null;
		// Clearing the sync applies the restore on every peer, ours included.
		Possessor = null;
	}

	/// <summary>The host publishes the animation state its simulation just produced, for the proxies to pose with.</summary>
	private void WriteAnimState()
	{
		if ( !IsPossessed || _hero is not { IsValid: true } hero )
			return;

		AnimBaseAction = hero.LastBaseAction ?? "";
		AnimBodyYaw = hero.BodyYaw;
		AnimMoveState = (byte)hero.MoveState;
		AnimOutOfCombat = hero.IsOutOfCombat;
		AnimInputForward = hero.LastMoveInput.x;
		AnimInputRight = -hero.LastMoveInput.y;
	}

	/// <summary>The hero's input for one host update, read from the possessing connection.</summary>
	internal DeadlockHero.HeroInput BuildHostInput( DeadlockHero hero )
	{
		if ( !IsPossessed )
			return default;

		var connection = PossessorConnection();
		var controller = Possessor.GetComponent<PlayerController>();
		if ( connection is null || !controller.IsValid() )
			return default;

		// The pawn's eyes keep following the mouse while it is frozen, and its eye angles sync, so the host
		// aims where the possessor is looking.
		hero.EyeAngles = new Angles( controller.EyeAngles.pitch.Clamp( -89f, 89f ), controller.EyeAngles.yaw, 0f );

		_hostBinds ??= new HeroBinds.Table( _possessorBinds );
		var binds = _hostBinds;

		return new DeadlockHero.HeroInput
		{
			// Keys are full-throw bits; a stick rides the user command as analog axes (SDL: +X right, +Y down),
			// so a gamepad walks the hero at partial speed instead of snapping to full.
			Move = new Vector2(
				MathF.Max( connection.Down( "Forward" ) ? 1f : 0f, -Stick( connection.GetAnalog( InputAnalog.LeftStickY ) ) )
					- MathF.Max( connection.Down( "Backward" ) ? 1f : 0f, Stick( connection.GetAnalog( InputAnalog.LeftStickY ) ) ),
				MathF.Max( connection.Down( "Left" ) ? 1f : 0f, -Stick( connection.GetAnalog( InputAnalog.LeftStickX ) ) )
					- MathF.Max( connection.Down( "Right" ) ? 1f : 0f, Stick( connection.GetAnalog( InputAnalog.LeftStickX ) ) ) ),
			Look = default,
			Jump = binds.Pressed( connection, HeroBinds.Jump ),
			Dash = binds.Pressed( connection, HeroBinds.Dash ),
			DuckPressed = binds.Pressed( connection, HeroBinds.Duck ),
			DuckHeld = binds.Down( connection, HeroBinds.Duck ),
			Attack = binds.Pressed( connection, HeroBinds.Attack ),
			PrimaryHeld = binds.Down( connection, HeroBinds.Primary ),
			Reload = binds.Pressed( connection, HeroBinds.Reload ),
			MeleePressed = binds.Pressed( connection, HeroBinds.Melee ),
			MeleeHeld = binds.Down( connection, HeroBinds.Melee ),
			Use = binds.Pressed( connection, HeroBinds.Use ),
			Zoom = binds.Down( connection, HeroBinds.Zoom ),
			Signature = binds.Pressed( connection, HeroBinds.Ability1 ) ? 1
				: binds.Pressed( connection, HeroBinds.Ability2 ) ? 2
				: binds.Pressed( connection, HeroBinds.Ability3 ) ? 3
				: binds.Pressed( connection, HeroBinds.Ability4 ) ? 4 : 0,
			ActiveItems = (binds.Pressed( connection, HeroBinds.Item1 ) ? 1 : 0)
				| (binds.Pressed( connection, HeroBinds.Item2 ) ? 2 : 0)
				| (binds.Pressed( connection, HeroBinds.Item3 ) ? 4 : 0)
				| (binds.Pressed( connection, HeroBinds.Item4 ) ? 8 : 0),
		};
	}

	private Connection PossessorConnection()
	{
		if ( !IsPossessed )
			return null;

		if ( _possessorConnection is null || !_possessorConnection.IsActive )
			_possessorConnection = Possessor.Network.Owner ?? Connection.Local;

		return _possessorConnection;
	}

	// Possessing, from a press ------------------------------------------------

	bool IPressable.CanPress( IPressable.Event e ) => !IsPossessed && e.Source is PlayerController;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( e.Source is not PlayerController controller || IsPossessed )
			return false;

		RequestPossess( controller.GameObject, SerializeBinds() );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( IsPossessed )
			return null;

		if ( _tooltipTitle is null && _hero.IsValid() )
		{
			var match = DeadlockHero.AvailableHeroes?.Invoke().FirstOrDefault( x => string.Equals( x.Name, _hero.Hero, StringComparison.OrdinalIgnoreCase ) );
			_tooltipTitle = match?.Title is { Length: > 0 } title ? $"Play as {title}" : "Play as hero";
		}

		return new IPressable.Tooltip( _tooltipTitle ?? "Play as hero", "sports_martial_arts", null );
	}

	/// <summary>The possessor's own bind values, so the host resolves their verbs the way they set them.</summary>
	private static string SerializeBinds()
	{
		if ( HeroBinds.Read is null )
			return "";

		var parts = new List<string>();
		foreach ( var verb in HeroBinds.All )
		{
			var value = HeroBinds.Read( verb.ConVar )?.Trim();
			if ( !string.IsNullOrEmpty( value ) )
				parts.Add( $"{verb.Name}:{value}" );
		}

		return string.Join( ';', parts );
	}

	[Rpc.Host]
	private void RequestPossess( GameObject pawn, string binds )
	{
		if ( !pawn.IsValid() || pawn.Scene != Scene )
			return;

		// A locally spawned pawn may have no network owner; the local connection speaks for it.
		if ( Rpc.Caller != (pawn.Network.Owner ?? Connection.Local) )
			return;

		var controller = pawn.GetComponent<PlayerController>();
		if ( !controller.IsValid() || IsPossessed )
			return;

		// One pawn, one hero: possessing elsewhere lets go of the other hero first.
		foreach ( var other in Scene.GetAllComponents<HeroPossession>() )
		{
			if ( other != this && other.IsPossessed && other.Possessor == pawn )
				other.Release();
		}

		_possessorBinds = binds;
		_hostBinds = null;
		_ejectHold = 0f;
		Possessor = pawn;
	}

	// Every peer --------------------------------------------------------------

	private bool IsLocalPossessor( GameObject pawn )
		=> pawn.IsValid() && (pawn.Network.Owner ?? Connection.Local) == Connection.Local;

	/// <summary>Applies or undoes the local part of the possession as the synced possessor comes and goes.</summary>
	private void ApplyWatch()
	{
		var pawn = Possessor;

		if ( pawn.IsValid() && pawn.Scene == Scene )
		{
			if ( !_applied || _appliedPawn != pawn )
			{
				Apply( pawn );
				_applied = true;
				_appliedPawn = pawn;
			}
		}
		else if ( _applied )
		{
			Restore( _appliedPawn );
		}
	}

	private void Apply( GameObject pawn )
	{
		var controller = pawn.GetComponent<PlayerController>();
		if ( controller.IsValid() )
		{
			controller.UseInputControls = false;
			controller.EnablePressing = false;
			// The drive tool's treatment: no body physics, so nothing shoves the parked pawn around.
			if ( controller.Body.IsValid() )
				controller.Body.Enabled = false;
		}

		// Their own held weapons stay holstered while they play the hero.
		ParkWeapons( pawn );

		_proxyPosition = GameObject.WorldPosition;
		_proxyVelocity = default;

		// Only the possessor's own machine simulates the pawn, so only it needs the freeze.
		if ( IsLocalPossessor( pawn ) )
		{
			_freeze = PawnFreeze.Apply( pawn, this );
			ParkBody( pawn );
		}
	}

	private void Restore( GameObject pawn )
	{
		_applied = false;
		_appliedPawn = null;
		_freeze?.Release();
		_freeze = null;
		UnparkWeapons();
		UnparkBody();

		if ( Scene.Camera.IsValid() )
			Scene.Camera.RenderExcludeTags.Remove( ParkedBodyTag );

		if ( !pawn.IsValid() )
			return;

		var controller = pawn.GetComponent<PlayerController>();
		if ( controller.IsValid() )
		{
			// Player.OnControl re-asserts these every pass; the explicit restore covers a pawn nobody controls.
			controller.UseInputControls = true;
			controller.EnablePressing = true;
			if ( controller.Body.IsValid() )
				controller.Body.Enabled = true;
		}
	}

	// The possessor's own machine ---------------------------------------------

	private void PossessorTick()
	{
		if ( _hero is not { IsValid: true } hero )
			return;

		_localBinds ??= new HeroBinds.Table( "" );

		// The crosshair and the bars draw on the possessor's machine; the host's own HUD pass is skipped.
		hero.DrawPossessedHud();
		hero.DrawPossessedHint();
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !IsPossessed || !IsLocalPossessor( Possessor ) || Scene.Camera != camera )
			return;

		var controller = Possessor.GetComponent<PlayerController>();
		if ( !controller.IsValid() || _hero is not { IsValid: true } hero || hero.Data is null )
			return;

		_localBinds ??= new HeroBinds.Table( "" );
		var rotation = controller.EyeAngles.ToRotation();
		var pivot = hero.WorldPosition + Vector3.Up * (hero.IsCrouching ? hero.CameraCrouchingHeight : hero.CameraHeight);

		var shoulder = Scene.Trace.Ray( pivot, pivot + rotation.Right * hero.CameraShoulder )
			.Radius( 8f )
			.IgnoreGameObjectHierarchy( hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag )
			.Run();

		var back = Scene.Trace.Ray( shoulder.EndPosition, shoulder.EndPosition + rotation.Backward * hero.CameraDistance )
			.Radius( 8f )
			.IgnoreGameObjectHierarchy( hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag )
			.Run();

		view.Position = back.EndPosition;
		view.Rotation = rotation;
		view.FieldOfView = _cameraFov = _cameraFov.Approach( ZoomTarget( hero ), DeadlockHero.ZoomFovSpeed * Time.Delta );

		// The parked pawn keeps itself out of this view: its pieces are either viewer-tagged by the engine's own
		// first-person handling or tagged with ours below.
		camera.RenderExcludeTags.Add( "firstperson" );
		camera.RenderExcludeTags.Add( ParkedBodyTag );
	}

	private float ZoomTarget( DeadlockHero hero )
	{
		// Zoom rides the weapon's own FOV only when the weapon can zoom; otherwise the hero's standing FOV.
		var fov = hero.CameraFieldOfView;
		if ( _localBinds.LocalDown( HeroBinds.Zoom ) && hero.Data.Primary is { CanZoom: true, ZoomFov: var zoomFov } )
			fov = zoomFov;

		return fov;
	}

	// Proxy animation ---------------------------------------------------------

	private Vector3 _proxyPosition;
	private Vector3 _proxyVelocity;
	private float _proxyBodyYaw;
	private float _proxyTurnRate;
	private float _proxyCrouchFraction;

	/// <summary>
	/// Poses a possessed hero on a non-host peer: the synced base action drives the graph the same way the
	/// host's frame did, and the rest is derived from the interpolated transform and the synced bits.
	/// </summary>
	private void ProxyAnimate()
	{
		if ( _hero is not { IsValid: true } hero )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f )
			return;

		var position = hero.WorldPosition;
		var raw = (position - _proxyPosition) / dt;
		_proxyPosition = position;
		// Network transforms teleport; don't turn a snap into motion.
		var velocity = raw.Length > 4000f ? Vector3.Zero : Vector3.Lerp( _proxyVelocity, raw, MathF.Min( 1f, dt * 20f ) );
		_proxyVelocity = velocity;

		var previousYaw = _proxyBodyYaw;
		// The host's facing arrives at tick rate; ease toward it so the body doesn't step.
		_proxyBodyYaw += DeadlockHero.DeltaAngle( _proxyBodyYaw, AnimBodyYaw ) * MathF.Min( 1f, dt * 12f );
		_proxyTurnRate = DeadlockHero.DeltaAngle( previousYaw, _proxyBodyYaw ) / dt;

		var horizontal = velocity.WithZ( 0f );
		var facing = Rotation.FromYaw( _proxyBodyYaw );
		var speed = horizontal.Length;
		// A grounded host never carries vertical speed in its transform; falls and jumps do.
		var grounded = MathF.Abs( velocity.z ) < 1f;
		var moving = speed > 30f;
		var moveState = (DeadlockHero.HeroMoveState)AnimMoveState;
		var crouched = hero.IsCrouching || moveState == DeadlockHero.HeroMoveState.Slide;
		_proxyCrouchFraction = Approach( _proxyCrouchFraction, crouched ? 1f : 0f, dt / 0.2f );

		var controller = Possessor.GetComponent<PlayerController>();
		var look = controller.IsValid() ? controller.EyeAngles : default;

		hero.ApplyAnimation( new DeadlockHero.AnimFrame
		{
			BodyYaw = _proxyBodyYaw,
			Forward = horizontal.Dot( facing.Forward ),
			Strafe = horizontal.Dot( facing.Left ),
			MoveSpeed = speed,
			Vertical = velocity.z,
			CrouchFraction = _proxyCrouchFraction,
			LookHeading = Math.Clamp( DeadlockHero.DeltaAngle( _proxyBodyYaw, look.yaw ), -90f, 90f ),
			LookPitch = Math.Clamp( -look.pitch, -90f, 90f ),
			TurnSpeed = _proxyTurnRate,
			InputForward = AnimInputForward,
			InputRight = AnimInputRight,
			MovementType = !grounded ? "in_air" : moving ? "running" : speed > 5f ? "run_to_stop" : "",
			AimSet = !grounded ? "in_air"
				: moveState == DeadlockHero.HeroMoveState.Slide ? "slide"
				: hero.IsCrouching ? (moving ? "crouch_run" : "crouch")
				: moving ? "run" : "idle",
			BaseState = AnimOutOfCombat ? "out_of_combat" : "",
			HeroActionSource = moveState == DeadlockHero.HeroMoveState.Mantle ? "mantle" : "",
			BaseAction = AnimBaseAction,
		}, dt );
	}

	private static float Approach( float from, float to, float step )
		=> from < to ? MathF.Min( from + step, to ) : MathF.Max( from - step, to );

	// Parked pawn --------------------------------------------------------------

	/// <summary>A deadzone with rescale, for the stick axes riding the user command.</summary>
	private static float Stick( float value )
	{
		var magnitude = MathF.Abs( value );
		return magnitude < 0.2f ? 0f : MathF.Sign( value ) * MathF.Min( 1f, (magnitude - 0.2f) / 0.8f );
	}

	/// <summary>The tag the possessor's camera excludes to keep the parked pawn out of its view.</summary>
	private const string ParkedBodyTag = "citadel_possessed_body";
	private readonly List<ModelRenderer> _parkedBodies = [];
	private readonly List<BaseCombatWeapon> _parkedWeapons = [];

	/// <summary>
	/// Hides the parked pawn from the possessor only: SceneObject render tags are local to this machine, the
	/// same mechanism the engine uses to hide a first-person body from its owner.
	/// </summary>
	private void ParkBody( GameObject pawn )
	{
		_parkedBodies.Clear();
		foreach ( var renderer in pawn.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( !renderer.IsValid() || !renderer.SceneObject.IsValid() )
				continue;

			renderer.SceneObject.Tags.Add( ParkedBodyTag );
			_parkedBodies.Add( renderer );
		}
	}

	private void UnparkBody()
	{
		foreach ( var renderer in _parkedBodies )
			if ( renderer.IsValid() && renderer.SceneObject.IsValid() )
				renderer.SceneObject.Tags.Remove( ParkedBodyTag );

		_parkedBodies.Clear();
	}

	/// <summary>Disables the pawn's held weapons for the possession, so their control ticks can't fire them.</summary>
	private void ParkWeapons( GameObject pawn )
	{
		_parkedWeapons.Clear();
		var controller = pawn.GetComponent<PlayerController>();
		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( !weapon.IsValid() || !weapon.Enabled )
				continue;

			// Owner is the holding controller, derived from the hierarchy; the hierarchy check also catches
			// anything riding in the pawn that hasn't been marked as held yet.
			if ( weapon.Owner != controller && !weapon.GameObject.IsDescendant( pawn ) )
				continue;

			weapon.Enabled = false;
			_parkedWeapons.Add( weapon );
		}
	}

	private void UnparkWeapons()
	{
		foreach ( var weapon in _parkedWeapons )
			if ( weapon.IsValid() )
				weapon.Enabled = true;

		_parkedWeapons.Clear();
	}
}

/// <summary>
/// Lives on the possessing player's pawn while they play a hero, and keeps the pawn still: the game's own
/// <c>Player.OnControl</c> re-enables input every pass, so this answers it after it runs, and quiets the actions
/// that would fire the pawn's own weapons. Lets go by itself when the possession ends or the hero is gone.
/// </summary>
internal sealed partial class PawnFreeze : Component, PlayerController.IEvents
{
	private HeroPossession _possession;
	private PlayerController _controller;
	private bool _released;

	internal static PawnFreeze Apply( GameObject pawn, HeroPossession possession )
	{
		var existing = pawn.GetComponent<PawnFreeze>();
		if ( existing.IsValid() )
		{
			existing._possession = possession;
			existing._released = false;
			return existing;
		}

		var freeze = pawn.Components.Create<PawnFreeze>();
		freeze._possession = possession;
		freeze._controller = pawn.GetComponent<PlayerController>();
		return freeze;
	}

	internal void Release()
	{
		if ( _released )
			return;

		_released = true;
		RestorePawn();
	}

	void PlayerController.IEvents.PreInput()
	{
		AssertFrozen();
	}

	// Also asserted here: UpdateEyeAngles runs after every PreInput in the same pass, so the freeze holds even
	// if this component's PreInput runs before the game's own Player.OnControl re-enables input.
	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		AssertFrozen();
	}

	private void AssertFrozen()
	{
		_controller ??= GetComponent<PlayerController>();
		if ( !_controller.IsValid() )
			return;

		// The possession ended under us (hero removed, ejected elsewhere): hand the pawn back.
		if ( _possession is not { IsValid: true } possession || !possession.IsPossessed || possession.Possessor != GameObject )
		{
			Release();
			return;
		}

		_controller.UseInputControls = false;
		_controller.EnablePressing = false;
		// The pawn's own responses to these die with its input; clearing keeps held weapons from firing.
		// Use is left alone - the host reads it, held, as the eject.
		Input.Clear( "attack1" );
		Input.Clear( "attack2" );
	}

	private void RestorePawn()
	{
		if ( !_controller.IsValid() )
			return;

		_controller.EnablePressing = true;
		_controller.UseInputControls = true;
	}
}

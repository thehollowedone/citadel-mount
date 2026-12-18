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
			HostTick();

		ApplyWatch();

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
			Move = new Vector2(
				(connection.Down( "Forward" ) ? 1f : 0f) - (connection.Down( "Backward" ) ? 1f : 0f),
				(connection.Down( "Left" ) ? 1f : 0f) - (connection.Down( "Right" ) ? 1f : 0f) ),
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

		// Only the possessor's own machine simulates the pawn, so only it needs the freeze.
		if ( IsLocalPossessor( pawn ) )
			_freeze = PawnFreeze.Apply( pawn, this );
	}

	private void Restore( GameObject pawn )
	{
		_applied = false;
		_appliedPawn = null;
		_freeze?.Release();
		_freeze = null;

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

		camera.RenderExcludeTags.Add( "firstperson" );
		camera.RenderExcludeTags.Remove( "viewer" );
	}

	private float ZoomTarget( DeadlockHero hero )
	{
		// Zoom rides the weapon's own FOV only when the weapon can zoom; otherwise the hero's standing FOV.
		var fov = hero.CameraFieldOfView;
		if ( _localBinds.LocalDown( HeroBinds.Zoom ) && hero.Data.Primary is { CanZoom: true, ZoomFov: var zoomFov } )
			fov = zoomFov;

		return fov;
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

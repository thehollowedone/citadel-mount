using System;

namespace Deadlock;

/// <summary>
/// Makes a <see cref="DeadlockHero"/> playable in a hosted game like Sandbox: a player who presses use on it
/// possesses it. Their own pawn is a body in name only - no renderer, no contact, no trace, no damage - and it rides
/// the hero it possesses, so where the player is and what the player hears is the hero, while the hero takes that
/// connection's input on the host and the possessor's own machine drives the camera over the hero's shoulder from
/// the pawn's eye angles. Holding use hands the player back their pawn, exactly where they left it, with everything
/// the possession took put back on it.
/// </summary>
/// <remarks>
/// Input reaches the host through the connection itself (<c>Connection.Down</c>/<c>Pressed</c>, the engine's
/// replicated user commands - the same source the Sandbox game's seats and weapons read), and look angles ride the
/// pawn's own synced <c>PlayerController.EyeAngles</c>. Switching the pawn's input controls off stops the engine
/// reading the mouse into those angles - <c>PlayerController.UpdateEyeAngles</c> is the only writer of them and runs
/// only while <c>UseInputControls</c> does - so <see cref="PawnFreeze"/> applies the look itself.
/// <para>
/// <see cref="HeroBinds"/>'s keys (the game's own) drive the hero's gun, abilities, melee and movement, and the
/// host game's actions on those same keys are cleared so the sandbox answers to nothing while a hero is played -
/// weapon selection, the spawn menu, the tool menu, noclip and the rest. Possessing a hero is the whole of the
/// mode: the sandbox's tools come back when the player ejects.
/// </para>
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
	// joiners apply it too. The fields under it are the record of what this peer took from the pawn and from the
	// camera; Restore hands each one back, so every exit - eject, hero removed, component disabled, scene change -
	// leaves both as it found them.
	private bool _applied;
	private GameObject _appliedPawn;
	private bool _riding;
	private Vector3 _parkedPosition;
	private bool _bodyParked;
	private bool _bodyMotion;
	private bool _bodySolid;
	// Every collider on the pawn's own body, with the trace flags it had before the possession took them off.
	private readonly List<(Collider Collider, ColliderFlags Flags)> _parkedColliders = [];
	private CameraComponent _parkedCamera;
	private bool _parkedFirstPerson;
	private PawnFreeze _freeze;
	private DeadlockHero _hero;
	private string _actionLabel;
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

		// The local tick runs on the copy this peer parked: the synced reference can be another instance of
		// the same object, and the applied pawn is the one whose eye and weapons this machine drives.
		var localPawn = _appliedPawn.IsValid() ? _appliedPawn : Possessor;
		if ( IsPossessed && IsLocalPossessor( Possessor ) && Holds( localPawn ) )
			PossessorTick( localPawn );
	}

	protected override void OnDisabled()
	{
		// The hero going away (tool removal, scene change) hands the pawn back on every peer.
		Restore();
		// A disabled possession still answers IsPossessed through its synced possessor, and the pawn's freeze
		// reads exactly that to take the keys: without this the restore runs and the freeze takes them back on
		// the next pass, leaving the player holding nothing.
		if ( IsPossessed )
			Possessor = null;
	}

	protected override void OnDestroy()
	{
		// A destroyed hero reaches OnDisabled first, but a component destroyed without ever being enabled reaches
		// only this one. Restore is idempotent, so both paths hand the pawn back.
		Restore();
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

		_hostBinds ??= new HeroBinds.Table( _possessorBinds );

		// Hold use to leave, or press the eject bind. Nothing else ends a live possession: a knockout is not an exit,
		// because the pawn takes no damage and rides the hero, so the player goes down with the body and comes back
		// with its respawn rather than standing up somewhere the hero is not.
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
		var controller = Pawn.GetComponent<PlayerController>();
		if ( connection is null || !controller.IsValid() )
			return default;

		// The pawn's eyes keep following the mouse while it is frozen, and its eye angles sync, so the host
		// aims where the possessor is looking.
		hero.EyeAngles = new Angles( controller.EyeAngles.pitch.Clamp( -89f, 89f ), controller.EyeAngles.yaw, 0f );

		_hostBinds ??= new HeroBinds.Table( _possessorBinds );
		var binds = _hostBinds;

		var input = new DeadlockHero.HeroInput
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
		};

		// These read the game's own keys through the command's physical buttons; the sandbox actions on the same
		// keys are cleared on the possessor's machine, which the buttons do not answer to.
		input.Attack = binds.Pressed( connection, HeroBinds.Attack );
		input.PrimaryHeld = binds.Down( connection, HeroBinds.Primary );
		input.Reload = binds.Pressed( connection, HeroBinds.Reload );
		input.MeleePressed = binds.Pressed( connection, HeroBinds.Melee );
		input.MeleeHeld = binds.Down( connection, HeroBinds.Melee );
		input.ParryPressed = binds.Pressed( connection, HeroBinds.Parry );
		input.Use = binds.Pressed( connection, HeroBinds.Use );
		input.Zoom = binds.Down( connection, HeroBinds.Zoom );
		input.Signature = binds.Signature( connection );
		input.SignatureUpgrade = binds.Upgrade( connection );
		// The upgrade key is ALT plus the ability's own key, so that press is also the cast verb; the game
		// reads it as the upgrade alone, and a trained slot would otherwise cast on the way to its rank.
		if ( input.SignatureUpgrade == input.Signature )
			input.Signature = 0;
		input.ActiveItems = (binds.Pressed( connection, HeroBinds.Item1 ) ? 1 : 0)
			| (binds.Pressed( connection, HeroBinds.Item2 ) ? 2 : 0)
			| (binds.Pressed( connection, HeroBinds.Item3 ) ? 4 : 0)
			| (binds.Pressed( connection, HeroBinds.Item4 ) ? 8 : 0);

		return input;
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

	bool IPressable.CanPress( IPressable.Event e ) => !IsPossessed && InReach( e );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !((IPressable)this).CanPress( e ) || e.Source is not PlayerController controller )
			return false;

		RequestPossess( controller.GameObject, SerializeBinds() );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		IsPossessed || !InReach( e ) ? null
			: DeadlockHud.Tooltip( this, e, new IPressable.Tooltip( ActionLabel(), "sports_martial_arts", null ) );

	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, ActionLabel() );

	/// <summary>
	/// Whether the presser stands within its own reach of the hero, the distance the game's use trace covers:
	/// closer than that the hero is a thing to pick up, further it is scenery.
	/// </summary>
	private bool InReach( IPressable.Event e ) =>
		e.Source is PlayerController controller && controller.IsValid() && _hero is { IsValid: true } hero &&
		controller.EyePosition.DistanceSquared( hero.EyePoint ) <= controller.ReachLength * controller.ReachLength;

	/// <summary>What pressing use does, naming the hero it would put the player in.</summary>
	private string ActionLabel()
	{
		if ( _actionLabel is null && _hero.IsValid() )
		{
			var match = DeadlockHero.AvailableHeroes?.Invoke().FirstOrDefault( x => string.Equals( x.Name, _hero.Hero, StringComparison.OrdinalIgnoreCase ) );
			_actionLabel = match?.Title is { Length: > 0 } title ? $"Play as {title}" : "Play as hero";
		}

		return _actionLabel ?? "Play as hero";
	}

	/// <summary>The possessor's own bind values, so the host resolves their verbs the way they set them.</summary>
	private static string SerializeBinds()
	{
		var parts = new List<string>();
		foreach ( var verb in HeroBinds.All )
		{
			var value = HeroBinds.Value( verb )?.Trim();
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
			if ( other != this && other.IsPossessed && other.Holds( pawn ) )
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

	/// <summary>
	/// Whether this possession plays <paramref name="pawn"/>. The synced reference does not have to be the
	/// local copy of that object - a peer's copy, or one the sync layer reinstantiates, arrives as a different
	/// instance - so identity falls back to the object's id before the possession is called gone. A possession
	/// dropped over a reference that only differs by instance would hand the pawn back and let the sandbox's
	/// keys through while the player is still playing the hero.
	/// </summary>
	internal bool Holds( GameObject pawn )
		=> pawn.IsValid() && (Possessor == pawn || (Possessor.IsValid() && Possessor.Id == pawn.Id));

	/// <summary>
	/// The possessor's local copy: the pawn this peer applied, when it has one. The synced reference can be a
	/// different instance of the same object, and every read this machine makes of the pawn has to land on the
	/// copy it parked rather than on that reference.
	/// </summary>
	private GameObject Pawn => _appliedPawn.IsValid() ? _appliedPawn : Possessor;

	/// <summary>Applies or undoes the local part of the possession as the synced possessor comes and goes.</summary>
	private void ApplyWatch()
	{
		var pawn = Possessor;

		if ( pawn.IsValid() && pawn.Scene == Scene )
		{
			if ( !_applied || _appliedPawn != pawn )
				Apply( pawn );
		}
		else
		{
			Restore();
		}
	}

	private void Apply( GameObject pawn )
	{
		// A possessor that changes under us hands the previous one back first: the record below holds one pawn.
		Restore();

		var controller = pawn.GetComponent<PlayerController>();
		if ( controller.IsValid() )
		{
			controller.UseInputControls = false;
			controller.EnablePressing = false;
			// The pawn's body stays in the world but takes part in nothing: motion off, so the walk mode's own step
			// is inert (MoveModeWalk.PrePhysicsStep, PostPhysicsStep, AddVelocity and BeginPhysicsStep each return
			// without it) and nothing can push it; solid collisions off, the world's contact switch, so it cannot
			// push anything; and out of every trace, so nothing that aims by ray can find it either. Flags rather
			// than the colliders themselves, because PlayerController.UpdateBody rewrites FeetCollider.Enabled on
			// every physics step and would put a disabled collider straight back.
			// Disabling the body - what this used to do - deletes its PhysicsBody, and MoveModeWalk reads
			// Controller.Body.PhysicsBody every frame: that NullReferenceException is what took the session down.
			if ( controller.Body.IsValid() )
			{
				_bodyParked = true;
				_bodyMotion = controller.Body.MotionEnabled;
				controller.Body.MotionEnabled = false;
				controller.Body.Velocity = Vector3.Zero;
				controller.Body.AngularVelocity = Vector3.Zero;
				if ( controller.Body.PhysicsBody is { } body )
				{
					_bodySolid = body.EnableSolidCollisions;
					body.EnableSolidCollisions = false;
				}
			}

			// Every collider the pawn's body is made of, not just the two the engine names: the controller's body is
			// the child its two colliders live on (PlayerController.EnsureComponentsCreated), and anything else that
			// binds to the same rigidbody is the pawn's hull too. Colliders riding in the pawn that belong to other
			// bodies - a held prop, a parked weapon - are left alone: they are not the thing being hidden.
			foreach ( var collider in pawn.GetComponentsInChildren<Collider>( true ) )
			{
				if ( !collider.IsValid() || collider.Rigidbody != controller.Body )
					continue;

				_parkedColliders.Add( ( collider, collider.ColliderFlags ) );
				collider.ColliderFlags |= ColliderFlags.IgnoreTraces;
			}
		}

		// Their own held weapons stay holstered while they play the hero.
		ParkWeapons( pawn );

		// The spot the possession caught the pawn on, which is where its player is handed back to.
		_parkedPosition = pawn.WorldPosition;

		_proxyPosition = GameObject.WorldPosition;
		_proxyVelocity = default;

		// Every peer hides the body: the pawn is not the thing being played, and a second player must not see it
		// standing where it was left. Each machine turns its own copy's renderers off from the same synced state.
		ParkBody( pawn );

		// Only the possessor's own machine simulates the pawn, so only it needs the freeze.
		if ( IsLocalPossessor( pawn ) )
		{
			// The freeze's hook first runs in the next frame's opening stage, and the panels that answer to these
			// keys are drawn at the end of this one: take them here so the frame possession begins is covered too.
			HeroBinds.SuppressSandboxInput();
			_freeze = PawnFreeze.Apply( pawn, this );

			// The engine builds its own view of a player from the pawn's eye and writes the camera's transform from
			// it, which is where the scene takes the player's ears - so a pawn left standing is a view and a pair of
			// ears at the spot the hero was possessed from. The ride below puts it on the hero; only the possessor's
			// machine has those ears, and a peer that does not control the pawn has its write refused by the network.
			_riding = true;
			RideHero( pawn );
		}

		// The host is the only peer whose word on damage counts, so the shield lives there and nowhere else.
		ShieldPawn( pawn );

		_applied = true;
		_appliedPawn = pawn;

		Announce( _parkedPosition, _hero.IsValid() ? _hero.WorldPosition : GameObject.WorldPosition );
	}

	// A possession steps the player out of the pawn and into the hero, and an eject steps them back, so both
	// ends carry the teleporter's own cue rather than cutting: the pad's charge where they leave, its arrival
	// burst where they land, and Teleport.Enter - the one sound the install ships for a teleport - on the way
	// out. Each peer plays its own copy, as the mount's other one-shots do.
	private void Announce( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		DeadlockTeleport.Play( DeadlockTeleport.ChargeParticle, from );
		DeadlockMapAudio.PlayEvent( "Teleport.Enter", from );
		DeadlockTeleport.Play( DeadlockTeleport.ArrivalParticle, to );
	}

	/// <summary>
	/// The floor under the hero, which is where the player last stood. The hero can be airborne over a drop,
	/// so the trace looks below it and its own spot stands when there is nothing under that.
	/// </summary>
	/// <remarks>
	/// The pawn is a parameter rather than read back from the possession: while it is parked it rides the hero's
	/// transform, so its own hull stands on the line this traces, and <see cref="Restore"/> has already put that
	/// hull's trace flags back by the time the landing runs. Left in, the trace meets the pawn instead of the floor.
	/// </remarks>
	private Vector3 Landing( DeadlockHero hero, GameObject pawn )
	{
		var at = hero.WorldPosition;
		var trace = Scene.Trace.Ray( at + Vector3.Up * 16f, at - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( hero.GameObject );
		if ( pawn.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( pawn );
		var floor = trace.WithoutTags( DeadlockHero.PassableTag ).Run();
		return floor.Hit && !floor.StartedSolid ? floor.EndPosition : at;
	}

	/// <summary>
	/// Hands back everything <see cref="Apply"/> took, in the reverse order it took it. Does nothing when nothing
	/// is applied, so the eject path, the hero going away, this component being disabled, a scene change and an
	/// immediate re-possession can all run it without enabling anything twice.
	/// </summary>
	private void Restore()
	{
		if ( !_applied )
			return;

		var pawn = _appliedPawn;
		_applied = false;
		_appliedPawn = null;

		UnshieldPawn();

		_freeze?.Release();
		_freeze = null;
		_riding = false;

		if ( _parkedCamera.IsValid() )
		{
			_parkedCamera.RenderExcludeTags.Remove( ParkedBodyTag );
			// Only the tag this possession put there comes off: a camera that already excluded first-person
			// pieces was not ours to change back.
			if ( _parkedFirstPerson )
				_parkedCamera.RenderExcludeTags.Remove( FirstPersonTag );
		}
		_parkedCamera = null;
		_parkedFirstPerson = false;

		UnparkBody();
		UnparkWeapons();

		foreach ( var ( collider, flags ) in _parkedColliders )
			if ( collider.IsValid() )
				collider.ColliderFlags = flags;
		_parkedColliders.Clear();

		if ( pawn.IsValid() )
		{
			// The pawn is handed back where the player stands, not where the possession caught it: the hero may
			// have crossed the map since. A peer that does not drive the pawn keeps the spot it was caught on.
			var landing = _parkedPosition;
			if ( _hero is { IsValid: true } hero && hero.Active && hero.Scene == Scene )
			{
				if ( IsLocalPossessor( pawn ) )
					landing = Landing( hero, pawn );
				Announce( hero.WorldPosition, landing );
			}
			if ( pawn.WorldPosition.DistanceSquared( landing ) > 0.0001f )
			{
				pawn.WorldPosition = landing;
				pawn.Transform.ClearInterpolation();
			}

			var controller = pawn.GetComponent<PlayerController>();
			if ( controller.IsValid() )
			{
				if ( _bodyParked && controller.Body.IsValid() )
				{
					if ( controller.Body.PhysicsBody is { } body )
						body.EnableSolidCollisions = _bodySolid;
					controller.Body.MotionEnabled = _bodyMotion;
				}

				// Player.OnControl re-asserts these every pass; the explicit restore covers a pawn nobody controls.
				controller.UseInputControls = true;
				controller.EnablePressing = true;
			}
		}

		_bodyParked = false;
	}

	// The possessor's own machine ---------------------------------------------

	private void PossessorTick( GameObject pawn )
	{
		if ( _hero is not { IsValid: true } hero )
			return;

		RideHero( pawn );

		// A weapon picked up mid-possession would fire on the hero's own attack keys, so the pawn's stay
		// parked for as long as it is not the thing being played.
		ParkWeapons( pawn );

		// The practice hint draws on the possessor's machine; the host's own HUD pass is skipped.
		hero.DrawPossessedHint();
	}

	/// <summary>
	/// Puts the pawn's eye on the hero and keeps it there: it is where the scene reads the player's ears and every
	/// effect that starts from their view.
	/// </summary>
	/// <remarks>
	/// The ride is a transform copy and never a parent. A pawn parented into the hero is destroyed with it:
	/// <c>GameObject.Term</c> queues the child's own teardown while it walks the hero's children, which happens
	/// before the hero's components get their <c>OnDestroy</c>, so no teardown callback can take the pawn back out
	/// of a hero that is already on its way out. The copy is safe where walking the hull onto the hero was not -
	/// the body has no motion, no solid collision and no traces - and the network keeps its own transform on any
	/// copy of the pawn this machine does not own.
	/// </remarks>
	private void RideHero( GameObject pawn )
	{
		if ( !_riding || !pawn.IsValid() || _hero is not { IsValid: true } hero )
			return;

		pawn.WorldPosition = hero.WorldPosition;
		pawn.WorldRotation = hero.WorldRotation;
	}

	/// <summary>
	/// The shot the possessor sees, and the only thing that writes it: the engine's own player camera runs at
	/// order 0 and this runs at 100, after it, so nothing else moves the view while a hero is played. The look
	/// comes from the pawn's <see cref="PlayerController.EyeAngles"/>, which is the input direction and does not
	/// depend on where the pawn's body is; the place comes from the hero, whose own transform is the one authority
	/// the player's surroundings are read from. The camera's own transform is written with the shot because the
	/// scene reads the player's sound listener from it and the engine's player pass leaves it on the pawn.
	/// </summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !IsPossessed || !IsLocalPossessor( Possessor ) || Scene.Camera != camera )
			return;

		var controller = Pawn.GetComponent<PlayerController>();
		if ( !controller.IsValid() || _hero is not { IsValid: true } hero || hero.Data is null )
			return;

		_localBinds ??= new HeroBinds.Table( "" );
		var rotation = controller.EyeAngles.ToRotation();
		// The eye the hero shoots and hears from, which follows the crouch over the 0.2 s it takes and a slide
		// as well; its own camera uses the same point, so the shot does not step between the two.
		var pivot = hero.EyePoint;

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
		// The weapon's own zoom: the hero carries the state, so the host's camera and the possessor's agree.
		view.FieldOfView = _cameraFov = hero.ZoomFieldOfView( _localBinds.LocalDown( HeroBinds.Zoom ), Time.Delta );

		// Scene.UpdateDefaultListener takes the player's ears from the camera component's transform, and the engine's
		// player pass is what writes it - from the pawn's eye. Handing it the shot is what puts the hearing where the
		// looking is; the hero's own camera does the same when nobody plays it.
		camera.WorldPosition = view.Position;
		camera.WorldRotation = view.Rotation;

		// The parked pawn keeps itself out of this view: its pieces are either viewer-tagged by the engine's own
		// first-person handling or tagged with ours below. The camera is recorded with the possession, and a tag
		// this possession adds is taken off again when it ends, so the sandbox's own view comes back as it was.
		_parkedCamera = camera;
		_parkedFirstPerson |= !camera.RenderExcludeTags.Has( FirstPersonTag );
		camera.RenderExcludeTags.Add( FirstPersonTag );
		camera.RenderExcludeTags.Add( ParkedBodyTag );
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

		var controller = Pawn.GetComponent<PlayerController>();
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

	/// <summary>The engine's tag for first-person pieces, added to the possessed camera and taken off again.</summary>
	private const string FirstPersonTag = "firstperson";
	// The renderers' own enable state is kept beside them: a weapon's world model or a body group the sandbox had
	// already switched off is not one of this possession's to switch back on.
	private readonly List<(ModelRenderer Renderer, bool Enabled)> _parkedBodies = [];
	private readonly List<BaseCombatWeapon> _parkedWeapons = [];
	private GameObject _parkedTagRoot;

	/// <summary>
	/// Hides the parked pawn from everyone. Every peer runs this from the same synced possessor, so each machine
	/// switches off its own copy of the body rather than relying on a view tag only the possessor's camera would
	/// honour: a second player must not see the pawn standing where it was left.
	/// </summary>
	private void ParkBody( GameObject pawn )
	{
		_parkedBodies.Clear();
		// The pawn's own tag as well as each renderer's: a renderer that something else re-enables still does not
		// draw to the possessor, because the tag rides the object rather than the renderer's own state.
		_parkedTagRoot = pawn;
		pawn.Tags.Add( ParkedBodyTag );
		foreach ( var renderer in pawn.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( !renderer.IsValid() )
				continue;

			if ( renderer.SceneObject.IsValid() )
				renderer.SceneObject.Tags.Add( ParkedBodyTag );
			_parkedBodies.Add( (renderer, renderer.Enabled) );
			renderer.Enabled = false;
		}
	}

	private void UnparkBody()
	{
		if ( _parkedTagRoot.IsValid() )
			_parkedTagRoot.Tags.Remove( ParkedBodyTag );
		_parkedTagRoot = null;

		foreach ( var (renderer, wasEnabled) in _parkedBodies )
			if ( renderer.IsValid() )
			{
				if ( renderer.SceneObject.IsValid() )
					renderer.SceneObject.Tags.Remove( ParkedBodyTag );
				renderer.Enabled = wasEnabled;
			}

		_parkedBodies.Clear();
	}

	// The pawn cannot be hurt while it plays a hero: its body is out of every contact and every trace, and
	// whatever could still reach it is taken off it. The host applies this and no one else, it holds only while
	// the synced possession does, and everything it took is handed back the moment the possession ends - by
	// ejecting, by the hero dying, by the hero going away or by this component going with the scene - so nothing
	// leaves a player invulnerable, or a pawn inert, past the possession that did it.
	private readonly List<Component.IDamageable> _shielded = [];

	private void ShieldPawn( GameObject pawn )
	{
		UnshieldPawn();

		if ( !Networking.IsHost || !pawn.IsValid() )
			return;

		foreach ( var damageable in pawn.GetComponentsInChildren<Component.IDamageable>( true ) )
		{
			if ( damageable is not Component component || !component.IsValid() || !component.Enabled )
				continue;

			component.Enabled = false;
			_shielded.Add( damageable );
		}
	}

	private void UnshieldPawn()
	{
		foreach ( var damageable in _shielded )
			if ( damageable is Component component && component.IsValid() )
				component.Enabled = true;

		_shielded.Clear();
	}

	/// <summary>
	/// Disables the pawn's held weapons for the possession, so their control ticks can't fire them. Called on every
	/// one of the possessor's ticks to catch what they pick up while they play, so the record only ever grows:
	/// clearing it each pass would forget the weapons an earlier pass took and leave them off after the eject.
	/// </summary>
	private void ParkWeapons( GameObject pawn )
	{
		var controller = pawn.GetComponent<PlayerController>();
		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( !weapon.IsValid() || !weapon.Enabled || _parkedWeapons.Contains( weapon ) )
				continue;

			// Owner is the holding controller, derived from the hierarchy; the hierarchy check also catches
			// anything riding in the pawn that hasn't been marked as held yet.
			if ( weapon.Owner != controller && !pawn.IsDescendant( weapon.GameObject ) )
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
/// Lives on the possessing player's pawn while they play a hero, and keeps the pawn still under the mouse: the
/// game's own <c>Player.OnControl</c> re-enables input every pass, so this answers it after it runs, takes the
/// sandbox's own binds off the keys the hero is holding, and applies the look the pawn's own input controls no
/// longer carry. Lets go by itself when the possession ends or the hero is gone.
/// </summary>
internal sealed partial class PawnFreeze : Component, PlayerController.IEvents
{
	private HeroPossession _possession;
	private PlayerController _controller;
	private IDisposable _hook;
	private IDisposable _lookHook;
	// Whether the engine's own pass read the mouse into the eye angles this frame.
	private bool _engineLooked;
	private bool _released;

	internal static PawnFreeze Apply( GameObject pawn, HeroPossession possession )
	{
		var existing = pawn.GetComponent<PawnFreeze>();
		if ( existing.IsValid() )
		{
			existing._possession = possession;
			existing._released = false;
			existing.Hook();
			return existing;
		}

		var freeze = pawn.Components.Create<PawnFreeze>();
		freeze._possession = possession;
		freeze._controller = pawn.GetComponent<PlayerController>();
		freeze.Hook();
		return freeze;
	}

	/// <summary>
	/// Takes the keys once at the very start of the scene update, the way the shop takes them, so nothing that
	/// reads input in Update can act on them first.
	/// </summary>
	private void Hook()
	{
		_hook ??= Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -300, HoldKeys,
			nameof( PawnFreeze ), "Possessed hero keys" );
		// After every update, so a delta the engine read on its own is already known to _engineLooked, and before
		// the cameras compose, so the shot this frame carries the look of this frame.
		_lookHook ??= Scene.AddHook( GameObjectSystem.Stage.UpdateBones, 0, KeepLook,
			nameof( PawnFreeze ), "Possessed hero look" );
	}

	internal void Release()
	{
		if ( _released )
			return;

		_released = true;
		_hook?.Dispose();
		_hook = null;
		_lookHook?.Dispose();
		_lookHook = null;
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
		_engineLooked = true;
		AssertFrozen();
	}

	/// <summary>
	/// Turns the pawn's eye by this frame's mouse the way the engine does when it reads the mouse at all: the same
	/// delta, the same sensitivity, the same pitch clamp, no roll. The engine's own pass runs before this one and
	/// only while input controls are on, so a frame it did get through is left to it rather than counted twice.
	/// </summary>
	private void KeepLook()
	{
		if ( _released || !IsValid )
			return;

		var engineLooked = _engineLooked;
		_engineLooked = false;
		if ( engineLooked )
			return;

		_controller ??= GetComponent<PlayerController>();
		if ( !_controller.IsValid() )
			return;

		var angles = _controller.EyeAngles + Input.AnalogLook * _controller.LookSensitivity;
		angles.roll = 0f;
		if ( _controller.PitchClamp > 0f )
			angles.pitch = angles.pitch.Clamp( -_controller.PitchClamp, _controller.PitchClamp );
		_controller.EyeAngles = angles;
	}

	private void AssertFrozen()
	{
		_controller ??= GetComponent<PlayerController>();
		if ( !_controller.IsValid() )
			return;

		// The possession ended under us (hero removed, ejected elsewhere): hand the pawn back.
		if ( _possession is not { IsValid: true } possession || !possession.IsPossessed || !possession.Holds( GameObject ) )
		{
			Release();
			return;
		}

		_controller.UseInputControls = false;
		_controller.EnablePressing = false;
		HoldKeys();
	}

	/// <summary>
	/// Takes the sandbox's binds off the keys the hero is holding. Its own components read these actions in their
	/// input pass and in Update - the hotbar on 1-4, the spawn menu on Q, the tool gun's menu on mouse3, noclip on
	/// V - and clearing the action is the handle the engine gives a mount on them. The hero reads the same keys as
	/// physical buttons, so nothing it wants is in here.
	/// </summary>
	private void HoldKeys()
	{
		if ( _released || !IsValid )
			return;

		HeroBinds.SuppressSandboxInput();
	}

	private void RestorePawn()
	{
		if ( !_controller.IsValid() )
			return;

		_controller.EnablePressing = true;
		_controller.UseInputControls = true;
	}
}

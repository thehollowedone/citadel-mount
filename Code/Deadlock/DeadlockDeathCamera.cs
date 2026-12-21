using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The camera a player looks through between dying and respawning, and the spectator camera it hands over to.
///
/// The game's death camera is an orbit on the corpse: <c>citadel_camera_ragdoll_camera_distance</c> registers
/// -300 — "How far forward/back to offset the camera, in camera rotation space, from the camera pivot.
/// -Backwards/+Forwards" — so the camera stands 300 behind the hero's own pivot, where the living camera
/// stands 135. It holds for <c>citadel_death_return_to_spawn_delay</c> (4 s), the convar whose help text is
/// "How long after dying we are moved back to our spawn point, which is also how long the death camera
/// watches our ragdoll and our killer for", and it frames the killer: the pivot keeps the hero's own death
/// spot and the yaw lands on the line from the corpse to whoever landed the kill. At the end of that hold the
/// game has moved the body back to its spawn point (the same convar), so the death camera stops writing and
/// the hero's own camera stands at spawn for the rest of the clock.
///
/// The hero stops looking when it dies (<see cref="DeadlockHero.Simulate"/> returns on a knockout, so its
/// <c>Look()</c> never runs), so the death camera owns its own angles from here and reads the same
/// <c>Input.AnalogLook</c> the hero's input carries.
///
/// Spectating is the shipped spectator camera rather than a second death cam: <c>citadel_camera_spectator_dist</c>
/// 250 and <c>citadel_camera_spectator_fov</c> 90, with <c>citadel_camera_spectator_auto_target_view</c>
/// defaulting to 1 — "Spectator camera automatically try to match target view after no input for sometime" —
/// which is why nothing here orbits the target: the camera stands behind the observed hero along that hero's
/// own eye angles and looks where it looks. The keys are the game's own from <c>cfg/citadel_keys.lst</c>
/// (Templates/DEFAULT): ToggleSpectatorCamera is C (<c>+in_spec_mode</c>), SpectatorNextTarget and
/// SpectatorPrevTarget are MOUSE1 and MOUSE2 (<c>spec_next</c>, <c>spec_prev</c>).
///
/// The target is never "the first hero found": the game switches with
/// <c>CitadelSwitchSpectatorCameraToTopBarIndex</c>, so the ring walked is one team's roster, and the mount
/// orders that roster by how far each teammate stands from the corpse — the fight that killed the viewer is
/// the one worth watching. Dead teammates are skipped, because a dead hero has no view to take.
/// </summary>
public sealed class DeadlockDeathCamera : GameObjectSystem<DeadlockDeathCamera>, Component.IDamageable.IEvents
{
	// citadel_camera_ragdoll_camera_distance: -300 in camera rotation space, so 300 behind the pivot.
	private const float RagdollDistance = 300f;
	// citadel_death_return_to_spawn_delay: 4.
	private const float RagdollHold = 4f;
	// citadel_camera_spectator_dist 250, citadel_camera_spectator_fov 90.
	private const float SpectatorDistance = 250f, SpectatorFov = 90f;
	// The hero's own camera traces at an 8-unit radius (DeadlockHero.UpdateCamera).
	private const float TraceRadius = 8f;
	// The pitch clamp the hero's own Look() applies.
	private const float PitchLimit = 89f;

	private const string SpectateKey = "c", NextTargetKey = "attack1", PrevTargetKey = "attack2";

	// The hero's intake applies hits on the host only, so the killer is known there — which is the machine a
	// non-proxy hero's camera runs on, the same gate DeadlockHudLayer uses to find its local hero.
	private GameObject killer;

	private Vector3 pivot, deathSpot;
	private Angles look;
	private float diedAt;
	private bool dead;
	private bool spectating;
	private DeadlockHero target;
	private readonly List<DeadlockHero> ring = [];
	private float ringAt = -1f;

	private readonly DeadlockSceneList<DeadlockHero> heroes;

	public DeadlockDeathCamera( Scene scene ) : base( scene )
	{
		heroes = new( scene, .25f );
		Listen( Stage.FinishUpdate, 0, Update, "DeadlockDeathCamera" );
	}

	void Update()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor )
			return;

		var hero = LocalHero();
		if ( !hero.IsValid() || !hero.KnockedOut )
		{
			Alive();
			return;
		}

		var camera = hero.Camera ?? Scene.Camera;
		if ( !camera.IsValid() )
			return;

		if ( !dead ) Begin( hero );

		// The death replay's rig owns the camera while its clip plays. This keeps its own angles in the meantime,
		// so the view it puts back is the one the clip found.
		if ( Scene.GetSystem<DeadlockReplay>() is { Playing: true } ) return;

		// The shop can be opened from the death screen, and its cursor is not a camera: hud.vcss moves
		// #respawn_timer to the top-left under .gShopOpen for exactly that window.
		bool shopping = DeadlockHud.Covered( hero );
		if ( !shopping ) Turn();
		// The convar's four seconds, and the body's own departure: whichever comes first ends the watch, so a
		// body returned sooner (or held longer by a passive) is never watched past its own move.
		if ( Time.Now - diedAt < RagdollHold && hero.WorldPosition.DistanceSquared( deathSpot ) < 1f )
		{
			Corpse( camera, hero );
			return;
		}

		if ( !shopping && Input.Keyboard.Pressed( SpectateKey ) )
		{
			spectating = !spectating;
			target = null;
			ringAt = -1f;
		}
		if ( spectating )
		{
			if ( !shopping && Input.Keyboard.Pressed( NextTargetKey ) ) Cycle( hero, 1 );
			else if ( !shopping && Input.Keyboard.Pressed( PrevTargetKey ) ) Cycle( hero, -1 );
			if ( !target.IsValid() || target.KnockedOut || !target.Active ) target = Nearest( hero );
			if ( target.IsValid() ) { Spectate( camera ); return; }
			// Nobody left on the roster to watch, so the view falls back to the hero's own camera rather than
			// freezing on a teammate that just fell.
			spectating = false;
		}

		// Past the hold the hero's body is back at its spawn point (ReturnToSpawnDelay) and the hero's own camera
		// is already standing there; the death camera stops writing instead of leaving the view on a corpse the
		// player has left.
	}

	void Begin( DeadlockHero hero )
	{
		dead = true;
		spectating = false;
		target = null;
		ringAt = -1f;
		diedAt = Time.Now;
		pivot = hero.EyePoint;
		deathSpot = hero.WorldPosition;
		// The yaw lands on the line from the corpse to the killer, so the opening frame carries both: the
		// ragdoll under the camera and the killer down the view. The pitch is the one the player died at.
		float yaw = hero.EyeAngles.yaw;
		if ( killer.IsValid() && killer.Scene == Scene && killer != hero.GameObject )
		{
			var line = (killer.WorldPosition - pivot).WithZ( 0f );
			if ( line.Length > 1f ) yaw = Rotation.LookAt( line ).Yaw();
		}
		look = new Angles( hero.EyeAngles.pitch, yaw, 0f );
	}

	// The player's own look, which the hero is not reading any more.
	void Turn()
	{
		var delta = Input.AnalogLook;
		if ( delta.pitch == 0f && delta.yaw == 0f && delta.roll == 0f ) return;
		look += delta;
		look.pitch = float.IsFinite( look.pitch ) ? Math.Clamp( look.pitch, -PitchLimit, PitchLimit ) : 0f;
		look.roll = 0f;
	}

	// The death camera: the pivot is the spot the hero fell at, the distance is the convar's 300, and the look
	// is whatever the player has turned it to since.
	void Corpse( CameraComponent camera, DeadlockHero hero )
	{
		var rotation = look.ToRotation();
		var back = Scene.Trace.Ray( pivot, pivot + rotation.Backward * RagdollDistance )
			.Radius( TraceRadius )
			.IgnoreGameObjectHierarchy( hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag )
			.Run();

		camera.WorldPosition = back.EndPosition;
		camera.WorldRotation = rotation;
		camera.FieldOfView = hero.CameraFieldOfView;
	}

	// The spectator camera: 250 behind the watched hero along its own eye angles, at the spectator FOV, traced
	// so a wall behind it does not put the camera inside the wall.
	void Spectate( CameraComponent camera )
	{
		var rotation = target.EyeAngles.ToRotation();
		var eye = target.EyePoint;
		var back = Scene.Trace.Ray( eye, eye + rotation.Backward * SpectatorDistance )
			.Radius( TraceRadius )
			.IgnoreGameObjectHierarchy( target.GameObject )
			.WithoutTags( DeadlockHero.PassableTag )
			.Run();

		camera.WorldPosition = back.EndPosition;
		camera.WorldRotation = rotation;
		camera.FieldOfView = SpectatorFov;
	}

	// One step round the roster, wrapping. The ring is rebuilt from the corpse at each press, so a teammate
	// that died or spawned since the last press does not leave a slot behind.
	void Cycle( DeadlockHero hero, int step )
	{
		var roster = Roster( hero );
		if ( roster.Count == 0 ) return;
		int index = target.IsValid() ? roster.IndexOf( target ) : -1;
		if ( index < 0 ) index = step > 0 ? -1 : 0;
		target = roster[((index + step) % roster.Count + roster.Count) % roster.Count];
	}

	DeadlockHero Nearest( DeadlockHero hero )
	{
		var roster = Roster( hero );
		return roster.Count > 0 ? roster[0] : null;
	}

	// The watched team's living heroes, nearest the corpse first. The roster cannot change inside one frame,
	// so it is scanned once a frame at most.
	List<DeadlockHero> Roster( DeadlockHero hero )
	{
		if ( ringAt == Time.Now ) return ring;
		ringAt = Time.Now;
		ring.Clear();
		int team = DeadlockLaneRoutes.TeamFor( hero.GameObject );
		var found = heroes.Items;
		for ( var i = 0; i < found.Count; i++ )
		{
			var other = found[i];
			if ( !other.IsValid() || !other.Active || other == hero || other.KnockedOut || other.Data is null ) continue;
			if ( DeadlockLaneRoutes.TeamFor( other.GameObject ) != team ) continue;
			ring.Add( other );
		}
		if ( ring.Count > 1 )
			ring.Sort( ( a, b ) => a.WorldPosition.DistanceSquared( pivot ).CompareTo( b.WorldPosition.DistanceSquared( pivot ) ) );
		return ring;
	}

	void Alive()
	{
		dead = false;
		spectating = false;
		target = null;
		killer = null;
		ringAt = -1f;
	}

	// The replay's recorder walks the same hero, from the same rule.
	DeadlockHero LocalHero() => DeadlockReplay.LocalPawn( Scene, heroes );

	// The killer the death camera frames. The hero's own intake remembers the same attacker, but keeps it
	// private, and the scene's accepted-hit event carries the same GameObject to every listener.
	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || e.Victim is null || e.Instigator is null || e.Instigator == e.Victim ) return;
		if ( dead ) return;
		var hero = LocalHero();
		if ( !hero.IsValid() || !hero.KnockedOut || hero.GameObject != e.Victim ) return;
		killer = e.Instigator;
	}
}

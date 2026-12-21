using System;

namespace Deadlock;

/// <summary>
/// The death replay: the last <c>citadel_death_replay_pre_death_time</c> (12 s) of the local hero's own view,
/// played back through a camera rig after it falls, then held on the death view for
/// <c>citadel_death_replay_post_death_time</c> (2 s).
///
/// The game's own replay is a recorded demo, not a camera: the client downloads one from the match server in
/// chunks (<c>CitadelReplayManager</c>, <c>CitadelReplayDownloadRequested</c>/<c>Complete</c>/<c>Progress</c>,
/// <c>citadel_pending_replay_num_retries</c>) and plays it through the demo system. The mount has no demo
/// recorder or player and the engine exposes neither, so a clip here is the local hero's eye point and eye
/// angles, sampled while it is alive. A body's transform is state the hero already writes every frame, and the
/// death camera already holds the corpse while this reads the same hero, so no frame is captured anywhere: the
/// rig replays the pose and flies through the world as it stands now.
/// That is the honest limit. The clip shows where you stood and where you looked, not where anyone else was.
///
/// Ownership is the machine showing the view. The hero this samples is the one whose camera this client owns
/// (<see cref="DeadlockHero.IsLocalPlayerPawn"/> with no possessor), so the ring is machine-local and nothing
/// about the clip is networked.
///
/// The key is the game's own: <c>cfg/citadel_keys.lst</c> (Templates/DEFAULT) binds ReplayDeath to R over
/// <c>+in_replay_death</c> and allows the duplicate with Reload, so this reads R only while the hero is down.
/// <c>citadel_death_replay_pre_death_time_quick</c> is 8 there; no ability data, convar or stylesheet searched
/// names which deaths take the short clip, so the mount records one window rather than guessing the selector.
/// </summary>
public sealed class DeadlockReplay : GameObjectSystem<DeadlockReplay>
{
	// citadel_death_replay_pre_death_time: 12, and citadel_death_replay_post_death_time: 2. The clip is the
	// pre-death window and then the same two seconds on the death view.
	internal const float PreDeath = 12f, PostDeath = 2f;
	// 60 samples a second: a camera path needs no more, and the ring costs the same at 30 fps as at 300.
	const int Rate = 60;
	const float Step = 1f / Rate;
	// The pitch clamp the hero's Look() and the death camera both apply.
	const float PitchLimit = 89f;

	// The two labels the death screen draws for this, and the key the DEFAULT template gives the bind.
	internal const string Caption = "Citadel_Dead_ReplayDeath", CaptionPlaying = "Citadel_Hud_DeathCam";
	internal const string KeyName = "r", KeyLabel = "R";

	// One sample of the view: the eye point, the two angles the hero's camera turns by, and the field of view it
	// drew at. A pose is 28 bytes, and the ring holds one pre-death window — 721 of them at 60 Hz, 20,188 bytes,
	// allocated once and never grown.
	struct Pose
	{
		public Vector3 Eye;
		public float Pitch, Yaw, Fov, At;
	}

	readonly Pose[] ring = new Pose[(int)(Rate * PreDeath) + 1];
	int head, count;
	float sampledAt = float.NegativeInfinity;

	// A clip is on offer from the frame the hero is first seen down, and lives until it respawns.
	bool down, clipped;
	float fellAt;

	// Playback. The camera the clip found is put back when it stops: past the death camera's own hold no other
	// writer runs, so the frame a clip ends on would otherwise keep its last sample.
	bool playing;
	float playFrom, clipStart;
	// The player's own turn once the clip is past the fall, which the stored poses have no answer for.
	Angles postLook;
	CameraComponent heldCamera;
	Vector3 heldPosition;
	Rotation heldRotation;
	float heldFov;

	readonly DeadlockSceneList<DeadlockHero> heroes;

	public DeadlockReplay( Scene scene ) : base( scene )
	{
		heroes = new( scene, .25f );
		// After the death camera's own listener, which is the writer this steps in front of.
		Listen( Stage.FinishUpdate, 1, Update, "DeadlockReplay" );
	}

	/// <summary>Whether the death screen can offer a clip, and whether one is playing.</summary>
	internal bool OnOffer => clipped;
	internal bool Playing => playing;

	/// <summary>The hero whose camera this machine shows, or null. An empty answer is confirmed by a rescan:
	/// it hands the keys and the camera to a hero placed later.</summary>
	internal static DeadlockHero LocalPawn( Scene scene, DeadlockSceneList<DeadlockHero> list )
	{
		var found = list.Items;
		for ( var i = 0; i < found.Count; i++ )
			if ( found[i].IsValid() && found[i].Active && found[i].IsLocalPlayerPawn ) return found[i];
		if ( !scene.IsValid() || scene.Get<PlayerController>() is null ) return null;
		list.Refresh();
		var again = list.Items;
		for ( var i = 0; i < again.Count; i++ )
			if ( again[i].IsValid() && again[i].Active && again[i].IsLocalPlayerPawn ) return again[i];
		return null;
	}

	void Update()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor )
			return;

		var hero = LocalPawn( Scene, heroes );
		if ( !hero.IsValid() )
		{
			Stop( true );
			Forget();
			return;
		}

		// A possessed hero's camera is its possessor's: this machine harvests only the view it shows, and drops a
		// clip rather than fight for a camera that is no longer here.
		if ( hero.GetComponent<HeroPossession>() is { IsPossessed: true } )
		{
			Stop( false );
			return;
		}

		if ( !hero.KnockedOut )
		{
			// The clip belongs to the life that ended, so a respawn starts a fresh window. The hero's own camera has
			// already written this frame, so the clip steps out without putting its last frame back over it.
			if ( down ) { down = false; clipped = false; Stop( false ); Forget(); }
			Record( hero );
			return;
		}

		if ( !down )
		{
			down = true;
			fellAt = Time.Now;
			clipped = count > 1;
		}

		if ( clipped && !DeadlockHud.Covered( hero ) && Input.Keyboard.Pressed( KeyName ) )
		{
			if ( playing ) Stop( true );
			else Start( hero );
			return;
		}

		if ( playing )
			Play();
	}

	// The clip's clock is world time, so a clip that outlives the respawn clock is ended by the respawn rather
	// than by its own length.
	void Play()
	{
		var camera = heldCamera;
		if ( !camera.IsValid() )
		{
			Stop( true );
			return;
		}

		float moment = clipStart + (Time.Now - playFrom);
		if ( !(moment < fellAt + PostDeath) )
		{
			Stop( true );
			return;
		}

		var pose = Blend( moment );
		camera.WorldPosition = pose.Eye;
		camera.FieldOfView = pose.Fov;

		// Past the last sample the clip holds the death pose: the frames after the fall are the world's, not the
		// hero's, so the post window turns on the mouse from where the view ended, as the death camera does.
		if ( moment >= fellAt )
		{
			postLook += Input.AnalogLook;
			postLook.pitch = float.IsFinite( postLook.pitch ) ? Math.Clamp( postLook.pitch, -PitchLimit, PitchLimit ) : 0f;
			postLook.roll = 0f;
			camera.WorldRotation = new Angles( pose.Pitch + postLook.pitch, pose.Yaw + postLook.yaw, 0f ).ToRotation();
			return;
		}

		camera.WorldRotation = new Angles( pose.Pitch, pose.Yaw, 0f ).ToRotation();
	}

	void Start( DeadlockHero hero )
	{
		var camera = hero.Camera ?? Scene.Camera;
		if ( !camera.IsValid() )
			return;

		heldCamera = camera;
		heldPosition = camera.WorldPosition;
		heldRotation = camera.WorldRotation;
		heldFov = camera.FieldOfView;
		// A death inside the first twelve seconds of a life has a short clip, not a frozen lead-in: the clip
		// starts at the oldest pose the machine recorded.
		clipStart = MathF.Max( fellAt - PreDeath, Sample( 0 ).At );
		postLook = default;
		playing = true;
		playFrom = Time.Now;
	}

	// <paramref name="restore"/> is false when a live writer has already taken the camera back this frame.
	void Stop( bool restore )
	{
		if ( !playing ) return;
		playing = false;

		// The writers this stepped in front of never stopped running, so their next frame takes the view back;
		// this puts back the frame the clip ended on.
		if ( restore && heldCamera.IsValid() )
		{
			heldCamera.WorldPosition = heldPosition;
			heldCamera.WorldRotation = heldRotation;
			heldCamera.FieldOfView = heldFov;
		}
		heldCamera = null;
	}

	void Record( DeadlockHero hero )
	{
		float now = Time.Now;
		if ( now - sampledAt < Step )
			return;

		sampledAt = now;
		// The hero's own camera ran earlier this frame, so its field of view is what the player saw, zoom included.
		float fov = hero.Camera.IsValid() ? hero.Camera.FieldOfView : hero.CameraFieldOfView;
		ring[head] = new Pose { Eye = hero.EyePoint, Pitch = hero.EyeAngles.pitch, Yaw = hero.EyeAngles.yaw, Fov = fov, At = now };
		head = (head + 1) % ring.Length;
		if ( count < ring.Length ) count++;

		// Only the pre-death window is ever played, so a sample older than it is dropped as it is recorded.
		while ( count > 0 && now - Sample( 0 ).At > PreDeath ) count--;
	}

	void Forget()
	{
		count = 0;
		head = 0;
		sampledAt = float.NegativeInfinity;
	}

	Pose Sample( int index ) => ring[((head - count + index) % ring.Length + ring.Length) % ring.Length];

	// The sample the clip shows at a moment: the pair around it, interpolated. Yaw takes the short way round, so
	// a turn across the seam does not spin the view.
	Pose Blend( float moment )
	{
		if ( count == 0 ) return default;
		if ( moment <= Sample( 0 ).At ) return Sample( 0 );
		if ( moment >= Sample( count - 1 ).At ) return Sample( count - 1 );

		int low = 0, high = count - 1;
		while ( high - low > 1 )
		{
			int mid = (low + high) / 2;
			if ( Sample( mid ).At <= moment ) low = mid;
			else high = mid;
		}

		var a = Sample( low );
		var b = Sample( high );
		float span = b.At - a.At;
		float t = span > 0f ? Math.Clamp( (moment - a.At) / span, 0f, 1f ) : 1f;
		return new Pose
		{
			Eye = Vector3.Lerp( a.Eye, b.Eye, t ),
			Pitch = a.Pitch + (b.Pitch - a.Pitch) * t,
			Yaw = a.Yaw + DeadlockHero.DeltaAngle( a.Yaw, b.Yaw ) * t,
			Fov = a.Fov + (b.Fov - a.Fov) * t,
			At = moment
		};
	}
}

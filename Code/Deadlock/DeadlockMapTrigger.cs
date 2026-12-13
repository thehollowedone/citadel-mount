using System;

namespace Deadlock;

/// <summary>Player contacts on the map's shop, launch and teleport brushes.</summary>
[Hide]
public sealed partial class DeadlockMapTrigger : Component
{
	[Property] public ModelCollider Volume { get; set; }
	[Property] public bool IsShop { get; set; }
	[Property] public int ShopTeam { get; set; }
	[Property] public DeadlockShopAudio ShopAudio { get; set; }
	[Property] public DeadlockParticleEffect ShopEffect { get; set; }
	[Property] public string ShopEffectTarget { get; set; }

	/// <summary>Bind a local effect spawned by a mode, including during an active visit.</summary>
	public bool BindShopEffect( DeadlockEntity receiver )
	{
		if ( !IsShop || string.IsNullOrEmpty( ShopEffectTarget ) || !receiver.IsValid() || receiver.Scene != Scene ||
			!string.Equals( ShopEffectTarget, receiver.TargetName, StringComparison.OrdinalIgnoreCase ) ||
			receiver.GetComponent<DeadlockParticleEffect>() is not { Active: true } effect ) return false;
		if ( effect == ShopEffect ) return true;
		if ( Inside && ShopEffect.IsValid() ) ShopEffect.StopEmission();
		ShopEffect = effect;
		if ( Inside ) effect.Play();
		else effect.Stop();
		return true;
	}
	[Property] public GameObject Destination { get; set; }
	[Property] public float LaunchSpeed { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public DeadlockTeleportAudio TeleportAudio { get; set; }
	[Property] public string ChargeParticle { get; set; }
	[Property] public string ArrivalParticle { get; set; }
	private DeadlockParticleEffect chargeEffect, arrivalEffect;
	private bool showingCharge;
	/// <summary>
	/// Local notification for a mode that supplies Midtown's missing relay receivers.
	/// Carries the arriving player and the map's exact Trigger target after movement.
	/// </summary>
	public event Action<GameObject, string> OnTeleport;
	[Property] public GameObject Talker { get; set; }
	[Property] public DeadlockMapAudioSource[] Headlines { get; set; } = [];
	[Property] public float Wait { get; set; }
	private SoundHandle voice;
	private float nextLine;
	private int lastLine = -1;
	public bool Speaking => voice is { IsPlaying: true, IsStopped: false };
	public bool Inside { get; private set; }

	private readonly List<Collider> contacts = new();
	private Dictionary<GameObject, float> previous = new(), current = new();

	protected override void OnDisabled()
	{
		previous.Clear();
		current.Clear();
		contacts.Clear();
		SetInside( false );
		if ( TeleportAudio.IsValid() ) TeleportAudio.Stop();
		showingCharge = false;
		if ( chargeEffect.IsValid() ) chargeEffect.GameObject.Destroy();
		if ( arrivalEffect.IsValid() ) arrivalEffect.GameObject.Destroy();
		chargeEffect = arrivalEffect = null;
		voice?.Stop();
		voice = null;
	}

	// Keep one local emitter per phase. A shared booth can still be charging for
	// a second visitor when the first reaches the exit.
	private void PlayPad( ref DeadlockParticleEffect effect, string path, Vector3 position, Rotation rotation )
	{
		if ( string.IsNullOrEmpty( path ) ) return;
		if ( !effect.IsValid() )
		{
			if ( DeadlockParticleSystem.Load( path ) is not { } particle ) return;
			var go = new GameObject( GameObject, false, "Teleport pad" );
			go.NetworkMode = NetworkMode.Never;
			effect = go.Components.Create<DeadlockParticleEffect>();
			effect.Particle = particle;
			effect.StartActive = false;
			go.Enabled = true;
		}
		effect.WorldPosition = position;
		effect.WorldRotation = rotation;
		effect.Play();
	}

	private void SetInside( bool inside )
	{
		if ( Inside == inside ) return;
		Inside = inside;
		if ( inside && Talker.IsValid() && Talker.Enabled && !Speaking && Time.Now >= nextLine &&
			Headlines.Length > 0 && !Application.IsDedicatedServer && !Scene.IsEditor )
		{
			var index = Random.Shared.Next( Headlines.Length );
			if ( index == lastLine ) index = (index + 1) % Headlines.Length;
			var line = Headlines[index];
			var files = line.Tracks.Select( SoundFile.Load ).Where( f => f is { IsValid: true } ).ToList();
			if ( files.Count > 0 )
			{
				voice = DeadlockMapAudio.Play( line, files, Talker.WorldPosition, line.Volume, 0 );
				if ( voice is not null ) voice.DistanceAttenuation = true;
				nextLine = Time.Now + Math.Max( 0, Wait );
				lastLine = index;
			}
		}
		if ( ShopAudio.IsValid() ) ShopAudio.SetInside( inside );
		if ( !ShopEffect.IsValid() ) return;
		if ( inside ) ShopEffect.Play();
		else ShopEffect.StopEmission();
	}

	protected override void OnUpdate()
	{
		contacts.Clear();
		if ( Volume.IsValid() && Volume.Active && Volume.IsTrigger )
			Volume.GetTouching( contacts );
		current.Clear();
		bool inside = false;
		bool charging = false;
		var padOrigin = WorldPosition;
		bool arrived = false;
		List<GameObject> arrivals = null;
		foreach ( var collider in contacts )
		{
			if ( !collider.IsValid() || collider.IsTrigger || collider.IsProxy ) continue;
			var player = collider.GetComponentInParent<PlayerController>();
			if ( player?.IsProxy == true ) continue;
			if ( IsShop || Talker.IsValid() )
			{
				if ( !player.IsValid() && !collider.GameObject.Tags.Has( "player" ) ) continue;
				inside = true;
				break;
			}
			if ( !player.IsValid() || !player.Active || !player.Body.IsValid() || !player.Body.MotionEnabled
				|| player.IsClimbing || player.Body.Tags.Has( "noclip" ) ) continue;
			Visit( player.GameObject, player, null );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( hero.IsProxy || !hero.TouchesVolume( Volume ) ) continue;
			if ( IsShop || Talker.IsValid() ) { inside = true; break; }
			Visit( hero.GameObject, null, hero );
		}

		void Visit( GameObject owner, PlayerController player, DeadlockHero hero )
		{
			if ( !Destination.IsValid() || current.ContainsKey( owner ) ) return;

			// Count a body once per update even if several colliders touch. A negative
			// time marks a completed contact until that body leaves the brush.
			inside = true;
			var elapsed = previous.TryGetValue( owner, out var last ) ? last : 0f;
			if ( elapsed >= 0 && (elapsed += Time.Delta) >= Delay )
			{
				if ( !Activate( owner, player, hero ) )
				{
					current[owner] = Delay;
					return;
				}
				elapsed = -1;
				if ( LaunchSpeed == 0 )
				{
					arrived = true;
					if ( OnTeleport is not null ) (arrivals ??= []).Add( owner );
				}
			}
			if ( elapsed >= 0 && !charging )
			{
				padOrigin = owner.WorldPosition;
				charging = true;
			}
			current[owner] = elapsed;
		}
		(previous, current) = (current, previous);
		SetInside( inside );
		if ( TeleportAudio.IsValid() && TeleportAudio.Active )
			TeleportAudio.UpdateContact( charging, arrived ? Destination : null );
		if ( LaunchSpeed == 0 && !Application.IsDedicatedServer && !Scene.IsEditor )
		{
			if ( charging != showingCharge )
			{
				showingCharge = charging;
				if ( charging ) PlayPad( ref chargeEffect, ChargeParticle, padOrigin, WorldRotation );
				else if ( chargeEffect.IsValid() )
				{
					if ( arrived ) chargeEffect.StopEmission();
					else chargeEffect.Stop();
				}
			}
			if ( arrived ) PlayPad( ref arrivalEffect, ArrivalParticle, Destination.WorldPosition, Destination.WorldRotation );
		}
		// A receiver can disable this brush, clearing its contacts. Dispatch after enumeration.
		if ( arrivals is null || GetComponent<DeadlockEntity>() is not { } source ) return;
		var wire = source.Outputs.Find( x => x.Output == "OnTeleport" && x.Input == "Trigger" &&
			x.Delay == 0 && x.TimesToFire == -1 && !string.IsNullOrEmpty( x.Target ) );
		if ( wire is null ) return;
		foreach ( var owner in arrivals )
			if ( Active && owner.IsValid() ) OnTeleport?.Invoke( owner, wire.Target );
	}

	private bool Activate( GameObject owner, PlayerController player, DeadlockHero hero )
	{
		var velocity = Vector3.Zero;
		if ( LaunchSpeed > 0 )
		{
			float gravity = player.IsValid() ? -Scene.PhysicsWorld.Gravity.z * player.Body.GravityScale : hero.EffectiveGravity;
			if ( !TryLaunch( Destination.WorldPosition - owner.WorldPosition, LaunchSpeed, gravity, out velocity ) ) return false;
		}
		else
		{
			owner.WorldPosition = Destination.WorldPosition;
			// The exit marker faces away from the paired box. Apply its yaw to the
			// view rather than rotating the controller's upright collision hull.
			var view = player.IsValid() ? player.EyeAngles : hero.EyeAngles;
			view.yaw = Destination.WorldRotation.Yaw();
			if ( player.IsValid() ) player.EyeAngles = view;
			else hero.EyeAngles = view;
			owner.Transform.ClearInterpolation();
		}

		if ( player.IsValid() )
		{
			if ( LaunchSpeed > 0 ) player.PreventGrounding( 0.3f );
			player.Body.Velocity = velocity;
		}
		else
		{
			hero.Controller.Velocity = Vector3.Zero;
			if ( LaunchSpeed > 0 ) hero.Controller.Punch( velocity );
		}
		return true;
	}

	// Interpret the map's speed as horizontal travel. Solve the vertical component
	// with the player's actual gravity and the target's height relative to the feet.
	public static bool TryLaunch( Vector3 delta, float speed, float gravity, out Vector3 velocity )
	{
		velocity = Vector3.Zero;
		if ( !(speed > 0 && gravity > 0) || !float.IsFinite( gravity ) || !float.IsFinite( delta.z ) ) return false;
		float flight = delta.WithZ( 0 ).Length / speed;
		if ( !(flight is >= 0.1f and <= 8f) ) return false;
		velocity = delta / flight + Vector3.Up * (0.5f * gravity * flight);
		return float.IsFinite( velocity.LengthSquared );
	}
}

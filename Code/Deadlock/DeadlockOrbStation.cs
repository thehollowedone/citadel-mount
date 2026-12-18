using System;

namespace Deadlock;

/// <summary>Map practice markers also supply the local orb profile for lane rewards.</summary>
[Hide]
public sealed partial class DeadlockOrbStation : Component
{
	public sealed class PracticeProfile
	{
		[Property] public float Radius { get; set; }
		[Property] public float VisualRadius { get; set; }
		[Property] public float LaunchSpeed { get; set; }
		[Property] public float Offset { get; set; }
		[Property] public float Speed { get; set; }
		[Property] public float SideSpeed { get; set; }
		[Property] public float SideDuration { get; set; }
		[Property] public float BurstMultiplier { get; set; }
		[Property] public float BurstDuration { get; set; }
		[Property] public float ClaimWindow { get; set; }
		[Property] public string FriendlyGlow { get; set; }
		[Property] public string EnemyGlow { get; set; }
		[Property] public string FriendlyHit { get; set; }
		[Property] public string EnemyHit { get; set; }
		[Property] public string FriendlyDenied { get; set; }
		[Property] public string EnemyDenied { get; set; }
		[Property] public string FriendlyEarned { get; set; }
		[Property] public string EnemyEarned { get; set; }
		[Property] public string Processing { get; set; }
		[Property] public DeadlockMapAudioSource Hit { get; set; }
		[Property] public DeadlockMapAudioSource Claim { get; set; }
		[Property] public DeadlockMapAudioSource Deny { get; set; }

		internal bool Valid => VisualRadius is > 0 and <= 5 && LaunchSpeed is > 0 and <= 300 &&
			Radius is > 0 and <= 32 && Offset is >= 0 and <= 128 &&
			Speed is > 0 and <= 300 && SideSpeed is >= 0 and <= 300 && SideDuration is >= 0 and <= 2 &&
			BurstMultiplier is > 0 and <= 5 && BurstDuration is >= 0 and <= 2 && ClaimWindow is >= 0 and <= 1;
	}

	[Property] public PracticeProfile Practice { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float PracticeLifetime { get; set; }
	[Property] public float PracticeImmunity { get; set; }
	[Property] public float PracticeDelayMin { get; set; }
	[Property] public float PracticeDelayMax { get; set; }
	[Property] public int PracticeValue { get; set; } = 10;
	[Property] public float Interval { get; set; } = 2;
	[Property] public GameObject Vent { get; set; }
	[Property] public string Ambient { get; set; }
	[Property] public string SpawnEffect { get; set; }
	[Property] public float[] TrooperShares { get; set; } = [];
	[Property] public float[] HeroShares { get; set; } = [];
	[Property] public float Immunity { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float SideSpeed { get; set; }
	[Property] public float SideDuration { get; set; }
	[Property] public float BurstMultiplier { get; set; } = 1;
	[Property] public float BurstDuration { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public DeadlockMapAudioSource Hit { get; set; }
	[Property] public float DelayMin { get; set; }
	[Property] public float DelayMax { get; set; }
	// Give the practice target the station's complete cycle. Keep the shorter
	// inherited profile as a lower bound and leave competitive lane clocks alone.
	internal float PracticeCycle( float delay ) => Math.Max( delay + PracticeLifetime, Interval );

	private float next;
	private int direction = 1;
	private DeadlockSouls current;
	private GameObject burst;
	private float clearBurst;

	private void Particle( GameObject anchor, string path, bool loop )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ||
			DeadlockParticleSystem.Load( path ) is not { Definition: not null } asset ) return;
		var fx = anchor.Components.Create<DeadlockParticleEffect>( false );
		fx.Particle = asset;
		fx.Loop = loop;
		fx.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Practice is not { Valid: true } ) return;
		bool practice = Scene.GetSystem<DeadlockSoulLedger>() is { InRound: false } &&
			GetComponentInParent<DeadlockLaneRoutes>() is not { RoundLive: true };
		if ( Vent.IsValid() && Vent.Enabled != practice )
		{
			if ( practice && !Vent.GetComponent<DeadlockParticleEffect>( true ).IsValid() ) Particle( Vent, Ambient, true );
			Vent.Enabled = practice;
		}
		if ( burst.IsValid() && (!practice || Time.Now >= clearBurst) ) burst.Destroy();
		if ( !practice || !Networking.IsHost || Time.Now < next || current.IsValid() ) return;
		next = Time.Now + .25f;
		bool Nearby( Component p ) => p.Active && p.WorldPosition.DistanceSquared( WorldPosition ) < 550 * 550;
		if ( !Scene.GetAllComponents<PlayerController>().Any( Nearby ) && !Scene.GetAllComponents<DeadlockHero>().Any( Nearby ) ) return;
		current = DeadlockSouls.LaunchPractice( this, WorldRotation.Right * direction, direction > 0 ? 2 : 3 );
		if ( !current.IsValid() ) return;
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( SpawnEffect ) )
		{
			if ( burst.IsValid() ) burst.Destroy();
			burst = new GameObject( GameObject, true, "Orb launch" ) { NetworkMode = NetworkMode.Never, LocalPosition = Vector3.Zero };
			Particle( burst, SpawnEffect, false );
			clearBurst = Time.Now + 1;
		}
		direction *= -1;
		next = Time.Now + Interval;
	}

	protected override void OnDisabled()
	{
		if ( current.IsValid() ) current.GameObject.Destroy();
		if ( Vent.IsValid() ) Vent.Enabled = false;
		if ( burst.IsValid() ) burst.Destroy();
		next = 0;
		direction = 1;
	}
}

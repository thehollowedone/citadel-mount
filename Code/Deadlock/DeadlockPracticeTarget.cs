using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>A reusable Sandbox target. Only the host can knock it down or restore it.</summary>
[Hide]
public sealed partial class DeadlockPracticeTarget : Component, Component.IDamageable
{
	[Property] public ModelRenderer Body { get; set; }
	[Property] public DeadlockMidboss Midboss { get; set; }
	internal void ResetMidboss( float health )
	{
		Capacity = health;
		DamageTaken = flash = 0;
		displayed = -1;
	}

	internal void RegenerateMidboss( float amount )
	{
		if ( DamageTaken < TotalHealth ) DamageTaken = Math.Max( 0, DamageTaken - amount );
	}
	[Property] public GameObject ObjectiveAmbient { get; set; }
	[Property] public Collider Hull { get; set; }
	[Property] public GameObject BlockingBrush { get; set; }
	[Property] public ModelCollider Shield { get; set; }
	[Property] public ModelCollider Detector { get; set; }
	[Property] public int DefendingTeam { get; set; }
	[Property] public float ProtectionRange { get; set; }
	[Property] public float Mitigation { get; set; }
	[Property] public float ProtectedRegen { get; set; }
	[Property] public float ProtectionDelay { get; set; }
	[Property] public float RestRegen { get; set; }
	[Property] public float RestDelay { get; set; }
	private float protectionRemaining, restRemaining, healElapsed, presenceRemaining;

	// Named base detectors cover several structures. Outer defenses use their own radius.
	public bool Protected() => CheckProtection( false );

	private bool CheckProtection( bool observe )
	{
		if ( !Active || DamageTaken >= TotalHealth || DefendingTeam is not (2 or 3) ||
			(ProtectionRange <= 0 && (!Detector.IsValid() || !Detector.Active || !Detector.IsTrigger)) ) return false;
		foreach ( var unit in Scene.GetAllComponents<MountedLaneTrooper>() )
		{
			if ( !unit.Active || unit.Health <= 0 ) continue;
			int team = unit.EscortSource.IsValid() ? unit.EscortSource.EscortTeam :
				unit.Faction == Factions.Ally ? 2 : unit.Faction == Factions.Enemy ? 3 : 0;
			if ( team == 0 || team == DefendingTeam ) continue;
			if ( ProtectionRange > 0 ? WorldPosition.DistanceSquared( unit.WorldPosition ) <= ProtectionRange * ProtectionRange
				: DeadlockRegions.Detects( Detector, unit ) )
			{
				if ( observe ) protectionRemaining = ProtectionDelay;
				return false;
			}
		}
		return protectionRemaining <= 0;
	}

	private void Recover()
	{
		// Read-only queries can run outside the scene tick. Keep the timers on the host's simulation clock.
		protectionRemaining = Math.Max( 0, protectionRemaining - Time.Delta );
		restRemaining = Math.Max( 0, restRemaining - Time.Delta );
		presenceRemaining = Math.Max( 0, presenceRemaining - Time.Delta );
		// Never undo a phase transition or resurrect a defeated objective.
		float floor = PhaseTwo ? Capacity : 0;
		if ( DamageTaken >= TotalHealth || DamageTaken <= floor || (ProtectedRegen <= 0 && RestRegen <= 0) )
		{
			// An undamaged tower can still have a delay after an enemy wave passes.
			if ( ProtectionDelay > 0 && DamageTaken < TotalHealth && presenceRemaining <= 0 )
			{
				presenceRemaining = .2f;
				CheckProtection( true );
			}
			healElapsed = 0;
			return;
		}
		healElapsed += Time.Delta;
		if ( healElapsed < .2f ) return;
		float rate = CheckProtection( true ) ? ProtectedRegen : 0;
		if ( restRemaining <= 0 ) rate = Math.Max( rate, RestRegen );
		if ( rate > 0 ) DamageTaken = Math.Max( floor, DamageTaken - rate * healElapsed );
		healElapsed = 0;
	}

	// The mid objective uses its volume throughout. Base objectives expose
	// their protected core only after the first health pool is depleted.
	public bool ShieldActive => Active && DamageTaken < TotalHealth && (PhaseTwoHealth <= 0 || PhaseTwo) &&
		Shield.IsValid() && Shield.Active && Shield.IsTrigger;

	public bool InsideShield( GameObject source )
	{
		if ( !source.IsValid() || source.Scene != Scene || !source.Active ) return false;
		if ( !ShieldActive ) return true;
		if ( source.GetComponentInParent<DeadlockHero>() is { } hero ) return hero.TouchesVolume( Shield );
		var origin = source.GetComponentInParent<PlayerController>()?.WorldPosition ?? source.WorldPosition;
		return float.IsFinite( origin.LengthSquared ) && Shield.FindClosestPoint( origin ).DistanceSquared( origin ) < .01f;
	}
	[Property] public float Capacity { get; set; }
	[Property] public bool Vault { get; set; }
	[Property] public DeadlockSacrifice Sacrifice { get; set; }
	[Property] public bool DefendsArea { get; set; }
	[Property] public float Sight { get; set; } = 400;
	[Property] public float TrooperDps { get; set; } = 10;
	[Property] public float PhaseTwoHealth { get; set; }
	[Property] public float PhaseTwoSight { get; set; }
	[Property] public string PhaseTwoEffect { get; set; }
	public bool PhaseTwo => PhaseTwoHealth > 0 && DamageTaken >= Capacity;
	public float TotalHealth => Capacity + PhaseTwoHealth;
	private GameObject core;
	[Property] public float ResetDelay { get; set; } = 60;
	[Sync( SyncFlags.FromHost )] public float DamageTaken { get; private set; }
	private Color normal;
	private float remaining;
	private float displayed = -1;
	private GameObject gift;
	private bool pendingSoul;
	private GameObject opener;
	private float nextPayment;
	private float nextPulse;
	private float flash;

	protected override void OnStart()
	{
		if ( Body.IsValid() ) normal = Body.Tint;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Sacrifice.IsValid() )
		{
			if ( Sacrifice.Strike( this, damage ) )
				DamageTaken = Capacity * Sacrifice.Hits / 8f;
			return;
		}
		if ( !Networking.IsHost || !Active || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ||
			Capacity <= 0 || DamageTaken >= TotalHealth )
			return;
		if ( Match.IsValid() && !Match.AllowsHit( this, damage.Attacker ) ) return;
		if ( Midboss.IsValid() && !Midboss.AcceptsHits ) return;
		// Ownerless scripted changes still work, including practice reset.
		if ( damage.Attacker is not null && damage.Attacker != GameObject && ShieldActive && !InsideShield( damage.Attacker ) ) return;
		// Crossing the first threshold opens the authored brush. A single hit
		// cannot consume the health of a phase that has not yet begun.
		if ( !Vault && damage.Attacker != GameObject ) DeadlockVents.Reveal( damage.Attacker );
		float amount = damage.Damage;
		if ( Mitigation > 0 && damage.Attacker.IsValid() &&
			(damage.Attacker.GetComponentInParent<DeadlockHero>().IsValid() ||
			 damage.Attacker.GetComponentInParent<PlayerController>().IsValid()) && CheckProtection( true ) )
		{
			amount *= 1 - Mitigation * .01f;
			if ( !string.IsNullOrEmpty( ImpactPath ) && impactCooldown <= 0 )
			{
				impactCooldown = .08f;
				var center = Body.IsValid() ? Body.WorldTransform.PointToWorld( Body.Model.Bounds.Center ) : WorldPosition;
				var at = damage.Position;
				if ( !float.IsFinite( at.LengthSquared ) || at.DistanceSquared( center ) > 1024 * 1024 ) at = center;
				var direction = damage.Attacker.WorldPosition - at;
				ShowProtectionImpact( at, float.IsFinite( direction.LengthSquared ) && direction.LengthSquared > .001f
					? direction.Normal : Vector3.Up );
			}
		}
		restRemaining = RestDelay;
		DamageTaken = Math.Min( PhaseTwo ? TotalHealth : Capacity, DamageTaken + amount );
		if ( Midboss.IsValid() ) Midboss.Hit();
		if ( DamageTaken < TotalHealth ) return;
		if ( Match.IsValid() ) Match.ObjectiveDown( this );
		remaining = Math.Clamp( ResetDelay, 1, 120 );
		if ( Vault )
		{
			DropGift();
			if ( GetComponent<DeadlockHideoutButton>() is { ClaimParticle.Length: > 0 } button && button.Present == this )
			{
				opener = damage.Attacker;
				pendingSoul = true;
				TryPay();
			}
		}
	}

	private void TryPay()
	{
		nextPayment = Time.Now + .25f;
		if ( !DeadlockSouls.Emit( GameObject, opener.IsValid() ? opener : null, 1 ) ) return;
		pendingSoul = false;
		opener = null;
	}

	private void DropGift()
	{
		const string path = "mount://deadlock/entities/breakables/giftbox.prefab";
		if ( PrefabFile.Load( path ) is not { } prefab )
			return;
		var drop = GameObject.Clone( prefab, new CloneConfig
		{
			StartEnabled = false,
			Transform = new Transform( WorldPosition + Vector3.Up * 48 ),
		} );
		if ( !drop.IsValid() ) return;
		if ( drop.NetworkSpawn( true, null ) )
			gift = drop;
		else
			drop.Destroy();
	}

	protected override void OnDisabled()
	{
		SetShrineLights( false );
		protectionRemaining = restRemaining = healElapsed = presenceRemaining = 0;
		ClearProtectionEffects();
		if ( Networking.IsHost && gift.IsValid() ) gift.Destroy();
		if ( core.IsValid() ) core.Destroy();
		displayed = -1;
	}

	// Captured escorts and deployed troops retain their map teams.
	internal bool HostileTo( BaseCombatNpc npc )
	{
		if ( npc is MountedLaneTrooper unit )
		{
			int team = unit.EscortSource.IsValid() ? unit.EscortSource.EscortTeam : unit.LaneTeam;
			if ( team is 2 or 3 ) return GetComponent<DeadlockEntity>()?.Get( "teamnumber" ) == (team == 2 ? "3" : "2");
		}
		return npc.Faction == Factions.Enemy;
	}

	internal void Defend( List<BaseCombatNpc> visitors )
	{
		if ( !DefendsArea || !Active || !Networking.IsHost || DamageTaken >= TotalHealth || Time.Now < nextPulse )
			return;
		var start = WorldPosition + Vector3.Up * 72;
		var range = PhaseTwo ? PhaseTwoSight : Sight;
		foreach ( var npc in visitors )
		{
			if ( !npc.IsValid() || !npc.Active || npc.Health <= 0 ||
				start.DistanceSquared( npc.EyePosition ) > range * range || !HostileTo( npc ) )
				continue;
			var sight = Scene.Trace.Ray( start, npc.EyePosition ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run();
			if ( sight.Hit ) continue;
			nextPulse = Time.Now + 1.5f;
			flash = 0.16f;
			float resist = npc is MountedLaneTrooper unit ? unit.Against( this )?.Resistance ?? 0 : 0;
			((IDamageable)npc).OnDamage( new DamageInfo { Attacker = GameObject, Position = npc.EyePosition,
				Damage = TrooperDps * 1.5f * (1 - Math.Clamp( resist, 0, 100 ) * .01f) } );
			break;
		}
	}

	protected override void OnUpdate()
	{
		if ( !Body.IsValid() || Capacity <= 0 )
			return;
		if ( Midboss.IsValid() && Midboss.Waiting )
		{
			Body.Enabled = false;
			if ( Hull.IsValid() ) Hull.Enabled = false;
			displayed = -1;
			return;
		}
		if ( Sacrifice.IsValid() )
		{
			if ( Sacrifice.Tick( this, normal ) ) DamageTaken = 0;
			return;
		}
		if ( Networking.IsHost && pendingSoul && Time.Now >= nextPayment ) TryPay();
		if ( Networking.IsHost && DefendingTeam != 0 ) Recover();
		if ( DefendingTeam != 0 ) UpdateProtectionEffects();
		if ( Networking.IsHost && !Match.IsValid() && DamageTaken >= TotalHealth && (remaining -= Time.Delta) <= 0 && !pendingSoul )
		{
			if ( gift.IsValid() ) gift.Destroy();
			DamageTaken = 0;
		}
		if ( flash > 0 && DamageTaken < TotalHealth && displayed == DamageTaken )
		{
			flash -= Time.Delta;
			Body.Tint = new Color( 1.8f, 1.55f, 1.1f );
			if ( flash <= 0 ) displayed = -1;
			return;
		}
		if ( displayed == DamageTaken ) return;
		displayed = DamageTaken;
		var up = DamageTaken < TotalHealth;
		if ( ObjectiveAmbient.IsValid() ) ObjectiveAmbient.Enabled = up && !PhaseTwo;
		// The full animation envelope includes outstretched arms. During
		// phase two it would fill the pit and block entry to the shield.
		if ( PhaseTwoHealth > 0 && Hull is BoxCollider box && ObjectiveAmbient.IsValid() &&
			ObjectiveAmbient.GetComponent<ModelRenderer>( true ) is { Model: { } pedestal } )
		{
			var bounds = Body.Model.Bounds;
			box.Center = bounds.Center;
			box.Scale = PhaseTwo
				? new Vector3( Math.Min( bounds.Size.x, pedestal.Bounds.Size.x ),
					Math.Min( bounds.Size.y, pedestal.Bounds.Size.y ), bounds.Size.z )
				: bounds.Size;
		}
		SetShrineLights( !up );
		var fraction = PhaseTwo ? (DamageTaken - Capacity) / PhaseTwoHealth : DamageTaken / Capacity;
		Body.Tint = Color.Lerp( normal, new Color( 1, 0.18f, 0.08f ), fraction * 0.75f );
		Body.Enabled = up;
		if ( Hull.IsValid() ) Hull.Enabled = up;
		if ( BlockingBrush.IsValid() ) BlockingBrush.Enabled = DamageTaken < Capacity;
		if ( !up || !PhaseTwo )
		{
			if ( core.IsValid() ) core.Destroy();
		}
		else if ( !core.IsValid() && !Application.IsDedicatedServer && !string.IsNullOrEmpty( PhaseTwoEffect ) &&
			DeadlockParticleSystem.Load( PhaseTwoEffect ) is { } particle )
		{
			core = new GameObject( GameObject, true, "Exposed core" );
			core.NetworkMode = NetworkMode.Never;
			core.LocalPosition = Body.Model.Bounds.Center;
			var fx = core.Components.Create<DeadlockParticleEffect>( false );
			fx.Particle = particle;
			fx.Enabled = true;
		}
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Deadlock;

/// <summary>
/// The statuses one target carries, put there by <see cref="DeadlockStatus.Apply"/> and ticked until the last falls
/// off. Host only. Enforces what a component on the victim reaches by itself: an NPC's movement layer carries the
/// slow, a stun or a root disables its movement (a stun its senses and weapon too), damage-taken amplification
/// rides the damage events NPCs raise, and over-time effects tick through the target's own damageable. A hero's own
/// movement and actions, and the troopers' own march speeds, read <see cref="DeadlockStatus"/> from one-line hooks
/// in their files instead.
/// </summary>
public sealed class DeadlockStatusHost : Component, Component.IDamageable.IEvents
{
	private sealed class Entry
	{
		public DeadlockStatusSpec Spec;
		public float TimeLeft;
		public float TickCarry;
		public DeadlockParticleEffect Effect;
	}

	private readonly List<Entry> entries = [];
	private Component.IDamageable damageable;
	private BaseNpc npc;

	// The strongest of each effect over the live entries, recomputed as they come and go.
	private float slow;
	private float amp;
	private bool stun;
	private bool root;

	// The NPC state a hold takes and puts back when it ends.
	private MovementLayer heldMovement;
	private SensesLayer heldSenses;
	private Component heldWeapon;
	private bool movementWasEnabled, sensesWasEnabled, weaponWasEnabled;

	// The movement layer a slow has scaled, its unscaled speeds, and the slow it's scaled by.
	private MovementLayer slowLayer;
	private float slowWalk, slowRun, slowApplied = -1f;

	/// <summary>How much of its speed the target keeps while slowed (the strongest slow wins, as slows don't stack).</summary>
	public float MovementScale => slow > 0f ? Math.Clamp( 1f - slow / 100f, 0f, 1f ) : 1f;

	/// <summary>What is live on this target right now, for the HUD's buff pills: each status with its seconds left.</summary>
	public IEnumerable<(DeadlockStatusSpec Spec, float TimeLeft)> Snapshot()
		=> entries.Select( e => (e.Spec, e.TimeLeft) );

	/// <summary>How much damage the target takes while amplified; amplifications add up.</summary>
	public float DamageTakenScale => 1f + amp / 100f;

	/// <summary>Whether a stun is holding the target.</summary>
	public bool Stunned => stun;

	/// <summary>Whether the target can't move at all: stunned or rooted.</summary>
	public bool Held => stun || root;

	internal void Apply( DeadlockStatusSpec spec )
	{
		damageable ??= GameObject.GetComponentInParent<Component.IDamageable>();
		npc ??= damageable as BaseNpc;

		// The game refreshes a modifier of the same name instead of stacking a second.
		foreach ( var entry in entries )
		{
			if ( entry.Spec.Name != spec.Name ) continue;
			entry.Spec = spec;
			entry.TimeLeft = spec.Duration;
			if ( !entry.Effect.IsValid() )
				PlayParticle( entry );
			Refresh();
			return;
		}

		var added = new Entry { Spec = spec, TimeLeft = spec.Duration };
		entries.Add( added );
		PlayParticle( added );
		Refresh();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || entries.Count == 0 ) return;

		var dt = Time.Delta;
		for ( var i = entries.Count - 1; i >= 0; i-- )
		{
			var entry = entries[i];
			entry.TimeLeft -= dt;
			if ( entry.TimeLeft <= 0f )
			{
				StopParticle( entry );
				entries.RemoveAt( i );
				continue;
			}
			TickOverTime( entry, dt );
		}

		Refresh();
	}

	protected override void OnDisabled()
	{
		// Put back whatever the statuses held: a ragdoll can outlive them on this object.
		if ( heldMovement.IsValid() ) heldMovement.Enabled = movementWasEnabled;
		if ( heldSenses.IsValid() ) heldSenses.Enabled = sensesWasEnabled;
		if ( heldWeapon.IsValid() ) heldWeapon.Enabled = weaponWasEnabled;
		RestoreSlow();
		entries.Clear();
		heldMovement = null;
		heldSenses = null;
		heldWeapon = null;
		slow = amp = 0f;
		stun = root = false;
	}

	private void Refresh()
	{
		float strongestSlow = 0f, summedAmp = 0f;
		bool anyStun = false, anyRoot = false;
		foreach ( var entry in entries )
		{
			strongestSlow = MathF.Max( strongestSlow, entry.Spec.SlowPercent );
			summedAmp += entry.Spec.DamageTakenPercent;
			anyStun |= entry.Spec.Stunned;
			anyRoot |= entry.Spec.Root;
		}

		slow = strongestSlow;
		amp = summedAmp;
		stun = anyStun;
		root = anyRoot;

		if ( npc.IsValid() )
		{
			UpdateHold( npc );
			UpdateSlow( npc );
		}
	}

	/// <summary>
	/// Takes and puts back the layers a stun or a root holds. A stun drops the senses too and ends the schedule it
	/// was running; what its own schedules do from there is the victim file's hook.
	/// </summary>
	private void UpdateHold( BaseNpc npc )
	{
		if ( !stun && !root )
		{
			if ( heldMovement.IsValid() ) heldMovement.Enabled = movementWasEnabled;
			if ( heldSenses.IsValid() ) heldSenses.Enabled = sensesWasEnabled;
			if ( heldWeapon.IsValid() ) heldWeapon.Enabled = weaponWasEnabled;
			heldMovement = null;
			heldSenses = null;
			heldWeapon = null;
			return;
		}

		if ( !heldMovement.IsValid() && npc.Movement.IsValid() )
		{
			heldMovement = npc.Movement;
			movementWasEnabled = heldMovement.Enabled;
			heldMovement.Enabled = false;
		}
		if ( stun && !heldSenses.IsValid() && npc.Senses.IsValid() )
		{
			heldSenses = npc.Senses;
			sensesWasEnabled = heldSenses.Enabled;
			heldSenses.Enabled = false;
		}
		// A stun also puts the weapon away, so a stale last-sighting can't keep it firing with nothing sensing.
		if ( stun && !heldWeapon.IsValid() && (npc as BaseCombatNpc)?.Weapon as Component is { } weapon )
		{
			heldWeapon = weapon;
			weaponWasEnabled = weapon.Enabled;
			weapon.Enabled = false;
		}
	}

	/// <summary>Rides the movement layer's own speeds with the slow, putting them back when it ends or the layer changes.</summary>
	private void UpdateSlow( BaseNpc npc )
	{
		if ( slow <= 0f )
		{
			RestoreSlow();
			return;
		}

		var layer = heldMovement.IsValid() ? heldMovement : npc.Movement;
		if ( !layer.IsValid() )
		{
			RestoreSlow();
			return;
		}
		if ( slowLayer != layer )
		{
			RestoreSlow();
			slowLayer = layer;
			slowWalk = layer.WalkSpeed;
			slowRun = layer.RunSpeed;
			slowApplied = -1f;
		}
		if ( slowApplied == slow ) return;

		slowApplied = slow;
		var scale = MovementScale;
		layer.WalkSpeed = slowWalk * scale;
		layer.RunSpeed = slowRun * scale;
	}

	private void RestoreSlow()
	{
		if ( slowLayer.IsValid() && slowApplied > 0f )
		{
			slowLayer.WalkSpeed = slowWalk;
			slowLayer.RunSpeed = slowRun;
		}
		slowLayer = null;
		slowApplied = -1f;
	}

	private void TickOverTime( Entry entry, float dt )
	{
		var spec = entry.Spec;
		if ( spec.DamagePerSecond <= 0f && spec.HealPerSecond <= 0f ) return;

		entry.TickCarry += dt;
		var interval = MathF.Max( spec.TickInterval, 0.05f );
		var due = (int)(entry.TickCarry / interval);
		if ( due <= 0 ) return;
		entry.TickCarry -= due * interval;

		var amount = due * interval;
		if ( spec.DamagePerSecond > 0f && damageable is Component alive && alive.IsValid() )
		{
			var hit = new DamageInfo
			{
				Attacker = spec.Attacker.IsValid() ? spec.Attacker : GameObject,
				Position = GameObject.WorldPosition,
				Damage = amount * spec.DamagePerSecond
			};
			hit.Tags.Add( "status" );
			damageable.OnDamage( hit );
		}
		if ( spec.HealPerSecond > 0f )
			Heal( amount * spec.HealPerSecond );
	}

	private void Heal( float amount )
	{
		if ( amount <= 0f ) return;
		if ( damageable is DeadlockHero hero )
		{
			hero.Heal( amount );
			return;
		}
		if ( damageable is BaseNpc { Health: > 0 } living )
			living.Health = MathF.Min( living.MaxHealth, living.Health + amount );
	}

	private void PlayParticle( Entry entry )
	{
		if ( entry.Effect.IsValid() || string.IsNullOrWhiteSpace( entry.Spec.Particle ) ) return;
		if ( DeadlockParticleSystem.Load( entry.Spec.Particle ) is not { } system ) return;

		var root = new GameObject( true, "Status Effect" );
		root.WorldPosition = GameObject.WorldPosition;
		root.SetParent( GameObject, true );
		entry.Effect = root.Components.Create<DeadlockParticleEffect>();
		entry.Effect.Particle = system;
	}

	private void StopParticle( Entry entry )
	{
		if ( !entry.Effect.IsValid() ) return;
		entry.Effect.StopEmission();
		entry.Effect.GameObject.Destroy();
		entry.Effect = null;
	}

	// Damage events the victim raises (every NPC hit goes through them): scale the ones on this host's own target,
	// skipping hits an applicator already scaled through DeadlockStatus.ScaleIncoming.
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( amp <= 0f || !Networking.IsHost || e.DamageInfo?.Tags.Has( DeadlockStatus.AmplifiedTag ) == true ) return;
		if ( IsOwnHit( e.Victim ) )
			e.AcceptedDamage *= DamageTakenScale;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e ) { }

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e ) { }

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e ) { }

	// The event's victim is whatever is being hurt; only hits on this host's own target count.
	private bool IsOwnHit( object victim ) => victim switch
	{
		Component component => component.GameObject == GameObject,
		GameObject gameObject => gameObject == GameObject,
		_ => false
	};
}

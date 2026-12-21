using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Boss's Shakedown (yakuza_shakedown_target): a thrown marker at the aimed point that grabs every enemy
/// within Radius (6m) and holds them - the game's root modifier - for AbilityChannelTimeDisplay (5), dragging DPS
/// (45) out of each one every TickTime (0.5). Each pulse also runs a share of ShareDamagePercent (33) of its damage
/// through the other enemies within Radius of the victim it came off, on the pulse chains the entry's own pulse
/// modifier marks, and only once a pulse reaches ShareDamageThreshold (20): the game shares the big tugs, not the
/// small ones. The first tier's WeaponPowerDebuff (a weapon-power cut) rides no stat this package's statuses carry.
/// </summary>
public sealed class DeadlockAbilityShakedown : DeadlockAbilityProjectile
{
	private GameObject hold;
	private DeadlockParticleEffect mark;
	private readonly List<GameObject> grabbed = [];
	private readonly List<GameObject> chained = [];
	private float remaining;
	private float carry;
	private bool landed;

	public DeadlockAbilityShakedown( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Shakedown";

	// The entry has no Damage of its own: what it deals is the DPS it pours out once it lands.
	protected override bool HasPayload => true;


	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		landed = true;
		remaining = MathF.Max( Property( "AbilityChannelTimeDisplay", 5f ), 0.1f );
		carry = 0f;
		grabbed.Clear();
		chained.Clear();

		hold = new GameObject( true, "Shakedown" );
		hold.WorldPosition = at;
		mark = Play( Slot.Data?.GetSubCollection( "m_RootModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			at, Rotation.Identity, false, parent: hold );

		if ( projectile.IsValid() )
			projectile.Destroy();
		projectile = null;

		Grab( at );
	}

	public override void Tick( float dt )
	{
		if ( !landed )
		{
			base.Tick( dt );
			return;
		}

		remaining -= dt;
		if ( remaining <= 0f || !hold.IsValid() )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickTime", 0.5f ), 0.05f );
		Pulse();
	}

	// What the marker grabs: everything hostile inside its radius, held for as long as the shakedown runs.
	private void Grab( Vector3 at )
	{
		var radius = Property( "Radius" );
		if ( radius <= 0f ) return;

		var root = Slot.Data?.GetSubCollection( "m_RootModifier" );
		var spec = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = root?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = remaining,
			Root = true,
			Particle = root?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			grabbed.Add( unit );
			DeadlockStatus.Apply( unit, spec );
		}
	}

	// One shake: the damage each grabbed body owes this tick, and the share of it the chain carries to its neighbours.
	private void Pulse()
	{
		var pulse = Scaled( "DPS", Property( "DPS", 45f ) ) * MathF.Max( Property( "TickTime", 0.5f ), 0.05f );
		var radius = Property( "Radius" );
		var share = Property( "ShareDamagePercent" );
		var threshold = Property( "ShareDamageThreshold" );
		var pulseInfo = Slot.Data?.GetSubCollection( "m_PulseModifier" );
		var shake = pulseInfo?.GetStringProperty( "m_ShakeParticle" );
		var chain = pulseInfo?.GetStringProperty( "m_ChainParticle" );

		for ( var i = grabbed.Count - 1; i >= 0; i-- )
		{
			var victim = grabbed[i];
			if ( !victim.IsValid() )
			{
				grabbed.RemoveAt( i );
				continue;
			}

			Hit( victim, pulse );
			Play( shake, victim.WorldPosition, Rotation.Identity, false );
			if ( share <= 0f || pulse < threshold )
				continue;

			Chain( victim, radius, pulse * share * 0.01f, chain );
		}
	}

	// The share off one victim: what stands near it that the marker has not already grabbed.
	private void Chain( GameObject victim, float radius, float damage, string particle )
	{
		if ( radius <= 0f || damage <= 0f ) return;

		chained.Clear();
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( victim.WorldPosition, radius ) ) )
		{
			if ( !unit.IsValid() || unit == victim || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			if ( grabbed.Contains( unit ) ) continue;
			chained.Add( unit );
		}

		foreach ( var unit in chained )
		{
			Hit( unit, damage );
			Play( particle, unit.WorldPosition, Rotation.Identity, false );
		}
	}

	private void Hit( GameObject target, float damage )
	{
		if ( damage <= 0f || target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;

		damage *= Hero.ResourceDamageScale;
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		receiver.OnDamage( hit );
		Hero.NotifyAbilityHit( target, damage );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref mark );
		if ( hold.IsValid() )
			hold.Destroy();
		hold = null;
		grabbed.Clear();
		landed = false;
		base.End();
	}
}

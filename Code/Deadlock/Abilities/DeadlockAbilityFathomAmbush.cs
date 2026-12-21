using System;

namespace Deadlock;

/// <summary>
/// Fathom's Lurker's Ambush (fathom_lurkers_ambush), the ability's active half: the hero holds the spit for
/// ChannelTimeForMaxDebuff (1.5), moving no faster than ChannelMoveSpeed (5m), and then throws it down the aim at the
/// weapon's bullet speed (4000). What it strikes is slowed by EnemySlowPct (48) and takes DPS (60) a second for
/// DebuffMaxDuration (3.5), ticking every TickRate (0.25). The game ramps the spit from DebuffMinDuration (1) to
/// DebuffMaxDuration with the hold; this package reads no held key, so every spit here is the full charge.
/// NonLatchedDurationPct (50), which halves the debuff for a spit thrown from anywhere but a wall latch, is not
/// applied: the mount has no wall-latch state.
/// <para>
/// The ability's other half - Passive: health regen while unseen, invisibility after standing still StandStillMinTime
/// (0.5), invulnerability while fully invisible - is not modelled. It is a passive on a slot the game activates, so it
/// carries no cast of its own and this class never runs while the key is up. The invisibility itself would also read
/// SpottedRadius (999m), which names the hero to every observer in its own rule.
/// </para>
/// </summary>
public sealed class DeadlockAbilityFathomAmbush : DeadlockAbility
{
	private GameObject spit;
	private DeadlockParticleEffect trail;
	private Vector3 velocity;
	private float charge;
	private float life;
	private bool thrown;

	public DeadlockAbilityFathomAmbush( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private float ChargeTime => MathF.Max( Property( "ChannelTimeForMaxDebuff", 1.5f ), 0.1f );

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );

	/// <summary>The hold, drawn the way a channel is: the entry's own name over the charge's length.</summary>
	internal override (string Name, float Elapsed, float Total, bool Channeling)? CastProgress =>
		thrown ? null : (CastName, charge, ChargeTime, true);

	/// <summary>The entry's ChannelMoveSpeed, a cap on the run while the spit is charged.</summary>
	public override float MoveSpeedBonus
	{
		get
		{
			if ( thrown ) return 0f;
			var cap = Property( "ChannelMoveSpeed", -1f );
			return cap < 0f ? 0f : MathF.Min( 0f, cap - (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed) );
		}
	}

	public override bool Cast( SceneTraceResult aim )
	{
		if ( ChargeTime <= 0f ) return false;
		charge = 0f;
		thrown = false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !thrown )
		{
			charge += dt;
			if ( charge < ChargeTime ) return;
			Throw();
			return;
		}

		if ( !spit.IsValid() )
		{
			Finish();
			return;
		}

		life -= dt;
		var from = spit.WorldPosition;
		velocity = velocity.WithZ( velocity.z - Hero.EffectiveGravity * dt );
		var to = from + velocity * dt;

		var trace = Hero.Scene.Trace.Ray( from, to ).Radius( 8f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		spit.WorldPosition = trace.Hit ? trace.EndPosition : to;

		if ( trace.Hit || life <= 0f || to.z < -500f )
			Strike( trace.Hit ? trace.GameObject : null, spit.WorldPosition );
	}

	private void Throw()
	{
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var aim = Hero.Aim( Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter ) );
		var across = aim.EndPosition - from;
		if ( across.Length < 16f ) across = Rotation.From( Hero.EyeAngles ).Forward * 64f;

		spit = new GameObject( true, "Ambush Spit" );
		spit.WorldPosition = from;
		velocity = across.Normal * MathF.Max( WeaponInfo?.GetFloatProperty( "m_flBulletSpeed", 4000f ) ?? 4000f, 100f );
		life = 1.5f;
		thrown = true;
		trail = Play( Slot.Data?.GetStringProperty( "m_ShootParticle" ), from, Rotation.LookAt( velocity.Normal ), false, parent: spit );
		PlaySound( Slot.CastSound, from );
	}

	private void Strike( GameObject hit, Vector3 at )
	{
		Play( Slot.ImpactParticle ?? Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strExplodeSound" ) ?? Slot.ImpactSound, at );

		if ( hit.IsValid() && hit.GetComponentInParent<Component.IDamageable>() is not null && IsEnemy( hit ) )
			DeadlockStatus.Apply( hit, Bite );

		Finish();
	}

	// What the spit leaves: the slow and the bite, both over the charge's full debuff.
	private DeadlockStatusSpec Bite => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = Property( "DebuffMaxDuration", 3.5f ),
		SlowPercent = Property( "EnemySlowPct", 48f ),
		DamagePerSecond = Scaled( "DPS", Property( "DPS", 60f ) ),
		TickInterval = MathF.Max( Property( "TickRate", 0.25f ), 0.05f ),
	};

	public override void End()
	{
		if ( spit.IsValid() )
			spit.Destroy();
		spit = null;
		DeadlockHero.StopEffect( ref trail );
	}
}

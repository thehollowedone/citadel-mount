using System;

namespace Deadlock;

/// <summary>
/// Warden's Riot Protocol (ability_warden_riot_protocol): an instant-cast ultimate. Warden stands the game's
/// cast delay (2s) - immovable, BulletResist and TechResist (50 each) in front of him, the game's channel charging
/// around him - then holds the buff for AbilityDuration (6), firing the game's cone (ConeAngle 115) out to Radius
/// (11m) every PulseInterval (0.5) for its PulseDPS (65, spirit-scaled) per second, stealing HealthStealPctHero (70)
/// of the damage from heroes and HealthStealPct (15) from the rest. The windup's fear immunity and its unstoppable
/// state ride modifier states the status host doesn't reach; DurationPerKill is an upgrade this mount doesn't roll.
/// </summary>
public sealed class DeadlockAbilityRiotProtocol : DeadlockAbility
{
	public DeadlockAbilityRiotProtocol( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private DeadlockParticleEffect buff;
	private float windupUntil, pulseAt, buffUntil;
	private float damageCarry;
	private bool winding;

	// The hero stands through the windup; the pulses then run while it moves freely.
	public override bool ClaimsMovement => winding;

	private KVObject BuffModifier => Slot.Data?.GetSubCollection( "m_WardenBuffModifier" );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "PulseDPS" ) <= 0f || Property( "Radius" ) <= 0f ) return false;

		winding = true;
		windupUntil = Time.Now + Property( "AbilityCastDelay", 2f );
		pulseAt = windupUntil;
		buffUntil = windupUntil + Property( "AbilityDuration", 6f );
		damageCarry = 0f;

		// The windup's resists are the entry's own conditional pair (BulletResist 50, TechResist 50): a bullet or a
		// cast into him meets the cut, a melee strike the game doesn't resist here does not.
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_AutoCastDelayModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "AbilityCastDelay", 2f ),
			TechResistPercent = Property( "TechResist", 50f ),
			BulletDamageTakenPercent = -Property( "BulletResist", 50f ),
		} );
		Play( Slot.Data?.GetStringProperty( "m_ChargeUpParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( winding )
		{
			if ( Time.Now < windupUntil ) return;
			winding = false;
			BeginPulses();
		}

		if ( Time.Now >= buffUntil )
		{
			Finish();
			return;
		}

		damageCarry -= dt;
		if ( damageCarry > 0f ) return;
		damageCarry = MathF.Max( Property( "PulseInterval", 0.5f ), 0.05f );
		Pulse();
	}

	private void BeginPulses()
	{
		buff = Play( BuffModifier?.GetStringProperty( "m_strParticleEffect" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
	}

	// The cone sweeps with the hero's facing, the way the game's pulses follow Warden's aim.
	private void Pulse()
	{
		var facing = Hero.EyeAngles.yaw;
		var radius = Property( "Radius", 11f * DeadlockHeroData.UnitsPerMeter );
		var half = Property( "ConeAngle", 115f ) * 0.5f;
		Play( BuffModifier?.GetStringProperty( "m_LaserParticle" ), Hero.WorldPosition, Rotation.FromYaw( facing ), false );

		var perPulse = Scaled( "PulseDPS", Property( "PulseDPS", 65f ) ) * damageCarry;
		var healed = 0f;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, radius + 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			var toVictim = (target.WorldPosition + Vector3.Up * 32f) - (Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f));
			if ( toVictim.Length > radius + 64f ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toVictim ), facing ) ) > half ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = perPulse };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			healed += perPulse * (target.GetComponentInParent<DeadlockHero>() is { Active: true } ? Property( "HealthStealPctHero", 70f ) : Property( "HealthStealPct", 15f )) * 0.01f;
			Play( BuffModifier?.GetStringProperty( "m_PulseHitEnemyParticle" ), target.WorldPosition, Rotation.FromYaw( facing ), false );
		}

		if ( healed > 0f )
		{
			Hero.Heal( healed );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref buff );
		PlaySound( BuffModifier?.GetStringProperty( "m_sExpiredSound" ) );
		winding = false;
	}
}

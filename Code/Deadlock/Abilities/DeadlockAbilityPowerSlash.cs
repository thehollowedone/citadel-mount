using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Yamato's Power Slash (citadel_ability_power_slash): after the game's own windup (AbilityCastDelay 1.4) the hero
/// cuts a line ahead: the game's SlashLength (22m) long and its SlashRadius (41) wide, taking FullChargeDamage
/// (145, spirit-scaled) per unit, wearing the game's own slash, impact and hit-confirm effects. The windup carries
/// his BulletResist (60) with the unstoppable state it names. The game charges the damage up over three held
/// stages; nothing here reads the hero's buttons, so a cast always swings at full charge.
/// </summary>
public sealed class DeadlockAbilityPowerSlash : DeadlockAbility
{
	private float pending;
	private DeadlockParticleEffect charge;

	public DeadlockAbilityPowerSlash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "FullChargeDamage" ) <= 0f || Property( "SlashLength" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 1.4f );
		charge = Play( Slot.CastParticle, Hero.WorldPosition, Hero.WorldRotation, true );
		PlaySound( StartSound);
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_UnstoppableWhileCastingModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = pending,
			BulletDamageTakenPercent = -Property( "BulletResist", 60f ),
		} );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( pending > 0f )
		{
			pending -= dt;
			if ( pending > 0f ) return;
			DeadlockHero.StopEffect( ref charge );
			Swing();
		}
		Finish();
	}

	// The game creeps the hero forward through its windup at ChannelMoveSpeed; after the swing the hero is free.
	public override float MoveSpeedBonus
	{
		get
		{
			if ( pending <= 0f ) return 0f;
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			var cap = Property( "ChannelMoveSpeed", -1f );
			return cap >= 0f ? Math.Min( 0f, cap - run ) : 0f;
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref charge );

	private void Swing()
	{
		var direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var end = from + direction * Property( "SlashLength" );
		Play( SlashParticle, from, Rotation.LookAt( direction ), false );
		PlaySound( SlashSound, from );

		// The entry declares a cone and states no angle, so the cut is the line its radii describe: the blade,
		// SlashCollisionRadius thick, sweeping the slash's own SlashRadius, at the hero's chest height. That field is
		// the blade's thickness rather than an area because a slash a third this wide carries the same 4 units.
		var damage = Scaled( "FullChargeDamage", Property( "FullChargeDamage" ) );
		var width = Property( "SlashRadius", 41f ) + Property( "SlashCollisionRadius", 4f ) + Hero.Radius;
		var facing = Rotation.LookAt( direction );
		foreach ( var target in Hero.Scene.FindInPhysics( new BBox( Vector3.Min( from, end ) - Vector3.One * 64f, Vector3.Max( from, end ) + Vector3.One * 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;
			if ( SegmentDistance( target.WorldPosition + Vector3.Up * 32f, from, end ) > width ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			Play( Slot.ImpactParticle, target.WorldPosition, facing, false );
			PlaySound( HitConfirmSound, target.WorldPosition );
		}
	}

	private string SlashParticle => Slot.Data?.GetStringProperty( "m_PowerSlashFullParticle" );

	private string SlashSound => Slot.Data?.GetStringProperty( "m_strSlashFullSound" );

	private string StartSound => Slot.Data?.GetStringProperty( "m_strStartSound" );

	private string HitConfirmSound => Slot.Data?.GetStringProperty( "m_strHitConfirmSound" );
}

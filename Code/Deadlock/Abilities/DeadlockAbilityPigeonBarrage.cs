using System;

namespace Deadlock;

/// <summary>
/// Baba's Pigeon Assault (ability_baba_ultimate_2): a channel of AbilityChannelTime (6.5) that keeps the caster's run
/// (ChannelMoveSpeed 99m), barraging every enemy in the game's cone (m_flTargetingConeAngle 110) out to AbilityCastRange
/// (20m) for BarrageMaxDamage (650, spirit-scaled) spread over the channel on TickInterval (0.15), each victim slowed up
/// to MaxSlow (32). The game's lock-on stacks, its ramp and the hex the barrage leaves ride states this package's
/// statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityPigeonBarrage : DeadlockAbilityChannel
{
	private float carry;
	private DeadlockParticleEffect barrage;

	public DeadlockAbilityPigeonBarrage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 6.5f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "BarrageMaxDamage" ) <= 0f ) return false;

		carry = 0f;
		barrage = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), true );
		Play( Slot.Data?.GetStringProperty( "m_CastDelayParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;

		carry = MathF.Max( Property( "TickInterval", 0.15f ), 0.05f );
		Fire();
	}

	private void Fire()
	{
		var facing = Hero.EyeAngles.yaw;
		var caught = ConeTargets( facing, DataFloat( "m_flTargetingConeAngle", 110f ),
			Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter ) );

		// The channel's whole barrage is the damage it names, paid out a tick at a time over its length.
		var damage = Scaled( "BarrageMaxDamage", Property( "BarrageMaxDamage" ) ) * (carry / MathF.Max( ChannelTime, 0.05f ));
		if ( caught.Count == 0 ) return;

		var each = damage / caught.Count;
		var slow = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = carry * 2f,
			SlowPercent = Property( "MaxSlow", 32f ),
		};

		foreach ( var target in caught )
		{
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = each };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( target, slow );
			Play( Slot.Data?.GetStringProperty( "m_LaunchParticle" ), target.WorldPosition, Rotation.Identity, false );
		}
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref barrage );
		carry = 0f;
	}

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}

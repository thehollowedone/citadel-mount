using System;

namespace Deadlock;

/// <summary>
/// Cadence's third ability (cadence_ability_lullaby): the hero sings for AbilityDuration (6), and every enemy inside
/// Radius (12m) falls asleep - held here as the game's own asleep state, a stun - for as long as the song has left to
/// run plus its LingerDuration (0.25), and never less than MinimumSleepTime (2), so a body that walks into the song
/// late still sleeps. The sleepers mend at ExternalBonusHealthRegen (15) a second while they sleep, which is the
/// property the entry's own modifier_cadence_sleeping registers, and they wear its particle.
/// <para>
/// SleepWakeUpDelay (0.25) times the game's wake-up after a sleeper is hit; nothing here reports what hits a sleeping
/// body, so a sleeper sleeps its length, as the Familiar's Naptime does.
/// </para>
/// </summary>
public sealed class DeadlockAbilityLullaby : DeadlockAbility
{
	private float left;
	private float carry;
	private DeadlockParticleEffect aura;

	public DeadlockAbilityLullaby( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "AbilityDuration" ) <= 0f ) return false;

		left = Property( "AbilityDuration", 6f );
		carry = 0f;
		aura = Play( AuraParticle, Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = 0.5f;

		var sleep = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = SleeperModifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = MathF.Max( left + Property( "LingerDuration", 0.25f ), Property( "MinimumSleepTime", 2f ) ),
			Stunned = true,
			HealPerSecond = Property( "ExternalBonusHealthRegen", 15f ),
			Particle = SleeperModifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Property( "Radius", 12f * DeadlockHeroData.UnitsPerMeter ) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			DeadlockStatus.Apply( unit, sleep );
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref aura );

	private KVObject AuraModifier => Slot.Data?.GetSubCollection( "m_SleepAOEModifier" );

	private KVObject SleeperModifier => AuraModifier?.GetSubCollection( "m_modifierProvidedByAura" );

	private string AuraParticle => AuraModifier?.GetStringProperty( "m_AuraParticle" );
}

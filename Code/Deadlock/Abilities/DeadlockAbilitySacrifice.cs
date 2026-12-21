using System;

namespace Deadlock;

/// <summary>
/// Abrams' Sinner's Sacrifice (citadel_ability_bull_heal): bleeds the hero's own health over the game's channel
/// duration and heals every allied hero in reach for the game's share of what was given up. Bots and troopers are
/// not heroes, so they can't be healed yet.
/// </summary>
public sealed class DeadlockAbilitySacrifice : DeadlockAbility
{
	private DeadlockParticleEffect aura;
	private float time;
	private float nextTick;

	public DeadlockAbilitySacrifice( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "DPS" ) <= 0f ) return false;

		time = 0f;
		nextTick = 0f;
		aura = Play( AuraParticle, Hero.WorldPosition, Hero.WorldRotation, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		if ( time >= Slot.Duration || Hero.KnockedOut )
		{
			Finish();
			return;
		}

		nextTick -= dt;
		if ( nextTick > 0f ) return;
		nextTick = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );

		// The bite the hero gives up this tick, and the game's share of it each ally in the radius gets back.
		// The game scales the DPS with spirit too (scale_function_tech_damage), so a spirit-built Abrams
		// gives up more and heals more by the same share.
		var bite = Scaled( "DPS", Property( "DPS" ) ) * nextTick;
		((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = Hero.WorldPosition, Damage = bite } );

		var share = bite * Property( "HealingFactor", 70f ) * 0.01f;
		if ( share <= 0f ) return;

		var reach = Property( "Radius", 8f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		foreach ( var ally in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !ally.IsValid() || ally == Hero || ally.KnockedOut ) continue;
			if ( !IsEnemy( ally.GameObject ) ) continue;
			if ( ally.WorldPosition.Distance( Hero.WorldPosition ) > reach ) continue;
			ally.Heal( share );
		}
	}

	public override void End() => DeadlockHero.StopEffect( ref aura );

	private string AuraParticle => Slot.Data?.GetSubCollection( "m_AuraModifier" )?.GetStringProperty( "m_strParticleEffect" );
}

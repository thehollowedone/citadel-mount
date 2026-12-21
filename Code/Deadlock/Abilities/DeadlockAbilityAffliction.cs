using System;

namespace Deadlock;

/// <summary>
/// Synth's Affliction (synth_affliction): after the game's AbilityCastDelay (0.6) everything enemy within Radius (9m)
/// of the hero takes DPS (32, spirit-scaled) over DebuffDuration (10), ticked every DamageInterval (0.5), wearing the
/// cast and aura particles and the affliction modifier's own particle. The game's heal-receive and regeneration
/// penalties (HealAmpReceivePenaltyPercent, HealAmpRegenPenaltyPercent) and its healing cut ride modifier stats this
/// package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityAffliction : DeadlockAbility
{
	private float pending;
	private bool landed;

	public DeadlockAbilityAffliction( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "DebuffDuration" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 0.6f );
		landed = false;
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( landed ) return;

		pending -= dt;
		if ( pending > 0f ) return;

		landed = true;
		var at = Hero.WorldPosition;
		Play( Slot.Data?.GetStringProperty( "m_AoEParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitSound" ), at );

		StatusArea( at, Property( "Radius", 9f * DeadlockHeroData.UnitsPerMeter ), new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "DebuffDuration", 10f ),
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = Property( "DamageInterval", 0.5f ),
			Particle = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
		Finish();
	}
}

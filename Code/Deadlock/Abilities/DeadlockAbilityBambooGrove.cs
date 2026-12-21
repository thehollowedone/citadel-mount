using System;

namespace Deadlock;

/// <summary>
/// The Artist's Landscape (citadel_ability_artist_bamboogrove): the grove blooms where the hero stands after its
/// AbilityChannelTime (0.6) for the ability's AbilityDuration (6) and reaches GroveRadius (18m). What the bloom
/// catches takes Damage (100, spirit-scaled); through the grove everything on the other side is slowed by
/// SlowPercent (30). The game's SilenceDuration (2) is a silence this project's statuses don't carry, so the grove's
/// hold on its enemies is the slow.
/// </summary>
public sealed class DeadlockAbilityBambooGrove : DeadlockAbility
{
	private float pending;
	private float left;
	private float carry;
	private bool bloomed;

	public DeadlockAbilityBambooGrove( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "Damage", Slot.Damage ) <= 0f || Slot.Duration <= 0f ) return false;

		pending = Property( "AbilityChannelTime", 0.6f );
		left = Slot.Duration;
		carry = 0f;
		bloomed = false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !bloomed )
		{
			pending -= dt;
			if ( pending > 0f ) return;
			Bloom();
			bloomed = true;
			return;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = 0.5f;
		StatusArea( Hero.WorldPosition, Radius, Slow );
	}

	public override void End() => bloomed = false;

	private void Bloom()
	{
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		Play( Slot.Data?.GetSubCollection( "m_deploymentInfo" )?.GetStringProperty( "m_previewParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, Hero.WorldPosition );
		DamageArea( Hero.WorldPosition, Radius, Scaled( "Damage", Slot.Damage ) );
	}

	private float Radius => Property( "GroveRadius", 18f * DeadlockHeroData.UnitsPerMeter );

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key,
		Duration = 0.5f,
		SlowPercent = Property( "SlowPercent", 30f ),
	};
}

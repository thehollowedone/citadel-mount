using System;

namespace Deadlock;

/// <summary>
/// Dynamo's Self Vacuum (citadel_ability_self_vacuum): a channel of AbilityChannelTime (2.75) that burns everything
/// in VacuumRadius (7m) for DPS (75, spirit-scaled), re-applied on TickRate (0.25). The game's pull toward the
/// caster rides a movement rule on the victims nothing here applies, so the burn is what the channel carries.
/// </summary>
public sealed class DeadlockAbilitySelfVacuum : DeadlockAbilityChannel
{
	private float carry;

	public DeadlockAbilitySelfVacuum( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 2.75f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "VacuumRadius" ) <= 0f ) return false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );

		var burn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = carry,
		};
		StatusArea( Hero.WorldPosition, Property( "VacuumRadius" ), burn );
	}
}

using System;

namespace Deadlock;

/// <summary>
/// Frank's Pain Aura (ability_frank_painaura): a toggle the game holds for AbilityDuration (8), burning everything
/// in Radius (8m) every TickRate (0.25) for the damage its own charge has climbed to - MinDPS (13, spirit-scaled)
/// at the start rising to MaxDPS (58, spirit-scaled) - through the aura's debuff modifier, and taking SelfDPS (15)
/// a second off Frank for as long as it burns. The game starts the cooldown when the toggle goes off and lets an
/// upgrade carry the aura on; with no toggle to read, the cast runs the aura's full length.
/// </summary>
public sealed class DeadlockAbilityPainAura : DeadlockAbility
{
	private float left;
	private float carry;
	private float elapsed;
	private DeadlockParticleEffect aura;

	public DeadlockAbilityPainAura( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "MaxDPS" ) <= 0f || Property( "Radius" ) <= 0f || Slot.Duration <= 0f ) return false;

		left = Slot.Duration;
		carry = 0f;
		elapsed = 0f;
		aura = Play( AuraModifier?.GetStringProperty( "m_AuraParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		elapsed += dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		// Frank pays the aura's own share of the pain while it runs.
		var self = Property( "SelfDPS" ) * dt;
		if ( self > 0f )
			((Component.IDamageable)Hero).OnDamage( new DamageInfo { Attacker = Hero.GameObject, Position = Hero.WorldPosition, Damage = self } );

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );
		StatusArea( Hero.WorldPosition, Property( "Radius", 8f * DeadlockHeroData.UnitsPerMeter ), Burn );
	}

	public override void End()
	{
		left = 0f;
		DeadlockHero.StopEffect( ref aura );
	}

	/// <summary>The burn the aura leaves, climbing from the game's MinDPS to its MaxDPS over the aura's length.</summary>
	private DeadlockStatusSpec Burn => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 0.5f ),
		DamagePerSecond = MathX.Lerp( Scaled( "MinDPS", Property( "MinDPS", 13f ) ), Scaled( "MaxDPS", Property( "MaxDPS", 58f ) ),
			Math.Clamp( elapsed / MathF.Max( Slot.Duration, 0.01f ), 0f, 1f ) ),
		TickInterval = MathF.Max( Property( "TickRate", 0.25f ), 0.05f ),
	};

	private KVObject AuraModifier => Slot.Data?.GetSubCollection( "m_AuraModifier" );

	private KVObject DebuffModifier => AuraModifier?.GetSubCollection( "m_DebuffModifier" );
}

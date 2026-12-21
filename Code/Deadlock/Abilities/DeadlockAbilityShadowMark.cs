using System;

namespace Deadlock;

/// <summary>
/// Drifter's Stalker's Mark (drifter_shadow_mark): a claw thrown at the weapon's 3900 speed that leaves the mark on
/// the first thing it strikes for AbilityDuration (5), taking DotHealthPercent (2, spirit-scaled) of the victim's
/// whole health every TickRate (0.5) and wearing the mark's own debuff effect. The game lets the Drifter recast
/// inside the mark to step behind its victim; the mount has no recast verb, so the mark is the whole cast, and its
/// bullet-resist shred carries a zero at level one.
/// </summary>
public sealed class DeadlockAbilityShadowMark : DeadlockAbilityProjectile
{
	public DeadlockAbilityShadowMark( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Stalker's Mark";

	protected override bool HasPayload => true;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );

		var duration = Slot.Duration;
		if ( trace.GameObject.IsValid() && IsEnemy( trace.GameObject ) &&
			trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } receiver && duration > 0f )
		{
			PlaySound( trace.GameObject.GetComponentInParent<DeadlockHero>().IsValid()
				? Slot.Data?.GetStringProperty( "m_strHitHeroSound" )
				: Slot.Data?.GetStringProperty( "m_strHitNPCSound" ), at );

			DeadlockStatus.Apply( trace.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = TargetModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = duration,
				DamagePerSecond = receiver.MaxHealth * Property( "DotHealthPercent", 2f ) * 0.01f,
				TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
				Particle = TargetModifier?.GetStringProperty( "m_DebuffParticle" ),
			} );
		}

		Finish();
	}

	private KVObject TargetModifier => Slot.Data?.GetSubCollection( "m_TargetModifier" );
}

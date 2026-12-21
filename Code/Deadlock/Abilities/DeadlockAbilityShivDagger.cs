using System;

namespace Deadlock;

/// <summary>
/// Shiv's Serrated Knives (citadel_ability_shiv_dagger): a thrown knife at the game's own projectile speed (650) that
/// sticks in the body it strikes and bleeds it BleedDPSPerStack (10, spirit-scaled) a second for BleedDuration (5),
/// slowed MovementSlow (28) for the same, wearing the thrown knife's impact, stuck and bleed effects. At full rage
/// the knife is also worth FullRageCurrentHealthDamagePct (4) of the victim's current health, the property the
/// ability's own max-rage text names. The knife's second charge is the ability's own charge rule, which the slot
/// already carries.
/// </summary>
public sealed class DeadlockAbilityShivDagger : DeadlockAbilityProjectile
{
	public DeadlockAbilityShivDagger( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Serrated Knife";

	// The knife's payload is the bleed it leaves, not an impact hit; the ability's VData carries no Damage property.
	protected override bool HasPayload => true;

	protected override float LifeTime => 2f;

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.Data?.GetStringProperty( "m_DaggerImpactParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strDaggerHitSound" ), at );

		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } receiver )
		{
			Play( Slot.Data?.GetStringProperty( "m_DaggerStuckParticle" ), at, Rotation.Identity, true, null, trace.GameObject );
			RageCut( receiver, at, trace.GameObject );
			DeadlockStatus.Apply( trace.GameObject, Bleed );
		}
		Finish();
	}

	/// <summary>
	/// What the knife is worth at full rage: FullRageCurrentHealthDamagePct of the victim's current health, as the
	/// ability's own hit. A hero's health is the one this mount exposes, so a trooper takes the knife and its bleed
	/// without the cut.
	/// </summary>
	private void RageCut( Component.IDamageable receiver, Vector3 at, GameObject victim )
	{
		var percent = Property( "FullRageCurrentHealthDamagePct" );
		if ( percent <= 0f || !Hero.ResourceFull ) return;
		if ( victim.GetComponentInParent<DeadlockHero>() is not { Health: > 0f } hero ) return;

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = hero.Health * percent * 0.01f };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( victim, hit );
		receiver.OnDamage( hit );
	}

	private DeadlockStatusSpec Bleed => new()
	{
		Attacker = Hero.GameObject,
		Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "BleedDuration", 5f ),
		SlowPercent = Property( "MovementSlow" ),
		DamagePerSecond = Scaled( "BleedDPSPerStack", Property( "BleedDPSPerStack", 10f ) ),
		TickInterval = Property( "BleedTickRate", 1f ),
		Particle = SlowModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_SlowDebuffModifier" );
}

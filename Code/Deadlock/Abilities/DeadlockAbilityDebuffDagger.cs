namespace Deadlock;

/// <summary>
/// Viper's Hook Blade (ability_viper_debuffdagger): a thrown dagger at the game's own projectile speed that hits for
/// Damage (50, spirit-scaled) and slows by SlowPercent (28) for SlowDuration (2), wearing its slow modifier's
/// particle. The game stacks DamagePerStack (25) and SlowPercentPerStack (12) up to MaxStacks (3) on repeat hits;
/// this mount's statuses refresh instead of stacking, so a repeat hit refreshes the one slow.
/// </summary>
public sealed class DeadlockAbilityDebuffDagger : DeadlockAbilityProjectile
{
	public DeadlockAbilityDebuffDagger( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Hook Blade";

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );

		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Slot.Damage ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
			victim.OnDamage( hit );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmSound" ), at );
			DeadlockStatus.Apply( trace.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = SlowModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "SlowDuration", 2f ),
				SlowPercent = Property( "SlowPercent" ),
				Particle = SlowModifier?.GetStringProperty( "m_strParticleEffect" ),
			} );
		}
		Finish();
	}

	private KVObject SlowModifier => Slot.Data?.GetSubCollection( "m_SlowModifier" );
}

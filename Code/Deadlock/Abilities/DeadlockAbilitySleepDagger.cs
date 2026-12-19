namespace Deadlock;

/// <summary>
/// Haze's Sleep Dagger (ability_sleep_dagger): a thrown dagger at the game's own bullet speed and gravity that puts
/// the unit it strikes to sleep for SleepDuration (2.75) - the game's own asleep modifier, whose particle the
/// victim wears - and hurts it for the game's damage (65, spirit-scaled). The game's wake-up slow and bullet shred
/// ride modifiers this package's statuses don't reach; the sleep itself is what a stun can carry.
/// </summary>
public sealed class DeadlockAbilitySleepDagger : DeadlockAbilityProjectile
{
	public DeadlockAbilitySleepDagger( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Sleep Dagger";

	public override bool Cast( SceneTraceResult aim )
	{
		// The throw is a wind-up in the game: its cue is the cast-delay sound the projectile's base cast
		// doesn't play.
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), Hero.WorldPosition );
		return base.Cast( aim );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );

		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Slot.Damage ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( trace.GameObject, Sleep );
		}
		Finish();
	}

	// The sleep is the game's own asleep modifier carried as a stun: one name per victim, so a second dagger
	// refreshes the sleep instead of stacking a second one.
	private DeadlockStatusSpec Sleep => new()
	{
		Attacker = Hero.GameObject,
		Name = SleepModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "SleepDuration", 2.75f ),
		Stunned = true,
		Particle = SleepModifier?.GetStringProperty( "m_DebuffParticle" ),
	};

	private KVObject SleepModifier => Slot.Data?.GetSubCollection( "m_SleepModifier" );
}

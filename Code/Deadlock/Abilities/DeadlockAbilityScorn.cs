namespace Deadlock;

/// <summary>
/// Mo &amp; Krill's Scorn (ability_intimidate): after the game's AbilityCastDelay (0.2), Damage (45, spirit-scaled)
/// to every enemy within Radius (9m), healing the hunter by DamageHealMult (1.3) of what it dealt to a hero and
/// DamageHealMultNonHero (0.35) of what it dealt to anything else. The tech-resist debuff its modifier stacks on
/// the victims rides modifier stats this package's statuses don't reach.
/// </summary>
public sealed class DeadlockAbilityScorn : DeadlockAbility
{
	private float pending = -1f;

	public DeadlockAbilityScorn( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Damage" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay", 0.2f );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;

		Burst();
		Finish();
	}

	// The heal follows each victim's own share, so the sweep stays here rather than in the shared area hit.
	private void Burst()
	{
		var radius = Property( "Radius", 9f * DeadlockHeroData.UnitsPerMeter );
		var damage = Scaled( "Damage", Property( "Damage" ) );
		Play( Slot.Data?.GetStringProperty( "m_AoEParticle" ), Hero.WorldPosition, Rotation.Identity, false );

		var healed = 0f;
		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			healed += damage * (target.GetComponentInParent<DeadlockHero>() is { Active: true }
				? Property( "DamageHealMult", 1.3f )
				: Property( "DamageHealMultNonHero", 0.35f ));
		}

		if ( healed > 0f )
			Hero.Heal( healed );
	}
}

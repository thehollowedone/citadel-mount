namespace Deadlock;

/// <summary>
/// Yamato's Crimson Slash (citadel_ability_healing_slash): a cut around the hero after its AbilityCastDelay (0.3) for
/// Damage (55, spirit-scaled) out to its Radius (13m), healing HealFixedHealth (55) once it cuts anything. The game's
/// fire-rate slow on the victims rides a weapon stat this package's statuses don't carry.
/// </summary>
public sealed class DeadlockAbilityHealingSlash : DeadlockAbility
{
	private float pending;

	public DeadlockAbilityHealingSlash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The entry names a unit, but the slash hits every enemy in its own cone: the sweep is the selection, so there
	// is no single body to require.
	internal override bool TargetsUnit => false;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "Radius" ) <= 0f ) return false;

		pending = Property( "AbilityCastDelay" );
		Play( Slot.Data?.GetStringProperty( "m_HealingSlashParticle" ), Hero.WorldPosition,
			Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;

		Slash();
		Finish();
	}

	private void Slash()
	{
		var damage = Scaled( "Damage", Property( "Damage" ) );
		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var cut = false;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Property( "Radius" ) ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( target ) ) continue;

			cut = true;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			victim.OnDamage( hit );
			Play( Slot.ImpactParticle, target.WorldPosition, facing, false );
		}

		if ( cut )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
			Hero.Heal( Scaled( "HealFixedHealth", Property( "HealFixedHealth" ) ) );
		}
	}
}

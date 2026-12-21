namespace Deadlock;

/// <summary>
/// Warden's Lock Down (ability_warden_lock_down): a mark on one enemy in AbilityCastRange (15m) that after
/// AbilityCastDelay (0.15) takes Damage (110, spirit-scaled) and is rooted for ImmobilizeDuration (1.75), wearing
/// the game's own root particle. The game's silence, bullet-resist shred and the distance a victim can escape to
/// ride modifier stats and a cancel rule this package doesn't carry.
/// </summary>
public sealed class DeadlockAbilityLockDown : DeadlockAbility
{
	private GameObject victim;
	private Vector3 at;
	private float pending;

	public DeadlockAbilityLockDown( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f ) return false;
		if ( !aim.Hit || !aim.GameObject.IsValid() || aim.GameObject.GetComponentInParent<Component.IDamageable>() is null ) return false;
		if ( !IsEnemy( aim.GameObject ) ) return false;
		if ( aim.EndPosition.Distance( Hero.WorldPosition ) > Property( "AbilityCastRange", 15f * DeadlockHeroData.UnitsPerMeter ) ) return false;

		victim = aim.GameObject;
		at = victim.WorldPosition;
		pending = Property( "AbilityCastDelay", 0.15f );
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		pending -= dt;
		if ( pending > 0f ) return;

		if ( victim.IsValid() && victim.Active )
		{
			at = victim.WorldPosition;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Property( "Damage" ) ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( victim, hit );
			if ( victim.GetComponentInParent<Component.IDamageable>() is { } receiver )
				receiver.OnDamage( hit );
			DeadlockStatus.Apply( victim, Root );
			PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
		}

		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		Finish();
	}

	private KVObject Debuff => Slot.Data?.GetSubCollection( "m_DebuffModifier" );

	private DeadlockStatusSpec Root => new()
	{
		Attacker = Hero.GameObject,
		Name = Debuff?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "ImmobilizeDuration", 1.75f ),
		Root = true,
		Particle = Debuff?.GetSubCollection( "m_RootModifier" )?.GetStringProperty( "m_strParticleEffect" ),
	};
}

namespace Deadlock;

/// <summary>
/// Dynamo's Rejuvenating Aurora (citadel_ability_nikuman): a channel of AbilityChannelTime (5) that heals the caster
/// and the team within ShareWithFriendsRadius (8m) for HealingPerSecond (30), re-applied on the half second the
/// game's auras refresh at. The game's VData carries no movement for it (MovementSpeedBonus 0).
/// </summary>
public sealed class DeadlockAbilityNikuman : DeadlockAbilityChannel
{
	private float carry;
	private DeadlockParticleEffect self;

	public DeadlockAbilityNikuman( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 5f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "HealingPerSecond" ) <= 0f || Property( "ShareWithFriendsRadius" ) <= 0f ) return false;

		self = Play( Modifier?.GetStringProperty( "m_SelfParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Modifier?.GetStringProperty( "m_sStartSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		carry -= dt;
		if ( carry > 0f ) return;
		carry = 0.5f;

		DeadlockStatus.Apply( Hero.GameObject, Heal );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, Property( "ShareWithFriendsRadius" ) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || IsEnemy( unit ) ) continue;
			DeadlockStatus.Apply( unit, Heal );
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref self );
		PlaySound( Modifier?.GetStringProperty( "m_sExpiredSound" ) );
	}

	private KVObject Modifier => Slot.Data?.GetSubCollection( "m_NikumanModifier" );

	// The aura the game re-applies to everyone in reach, carried as a status for half a second at a time.
	private DeadlockStatusSpec Heal => new()
	{
		Attacker = Hero.GameObject,
		Name = Modifier?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = 0.5f,
		HealPerSecond = Scaled( "HealingPerSecond", Property( "HealingPerSecond" ) ),
		Particle = Modifier?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_strParticleEffect" ),
	};
}

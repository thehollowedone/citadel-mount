using System;

namespace Deadlock;

/// <summary>
/// Seven's Static Charge (citadel_ability_static_charge): a press that marks one enemy in reach (cast range
/// 15m) after the cast delay (0.2) and detonates on them after ShockDelay (3.5) - or the moment they die -
/// for the game's damage (35, spirit-scaled) in ShockRadius (5m), stunning what it catches for StunDuration
/// (0.9). The victim wears the game's own charge debuff until it goes off. The game's chain targets and its
/// additional shocks ride upgrades this mount doesn't roll; the charge's unstoppable window rides modifier
/// states the status host doesn't reach, so the mark itself is what carries.
/// </summary>
public sealed class DeadlockAbilityStaticCharge : DeadlockAbility
{
	public DeadlockAbilityStaticCharge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private GameObject victim;
	private Vector3 lastPosition;
	private float attachAt, detonateAt;
	private bool attached;

	private KVObject Modifier => Slot.Data?.GetSubCollection( "m_StaticChargeModifier" );

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "ShockRadius" ) <= 0f ) return false;
		if ( !aim.Hit || !aim.GameObject.IsValid() || aim.GameObject.GetComponentInParent<Component.IDamageable>() is not { } )
			return false;
		if ( aim.EndPosition.Distance( Hero.WorldPosition ) > Property( "AbilityCastRange", 15f * DeadlockHeroData.UnitsPerMeter ) )
			return false;

		victim = aim.GameObject;
		lastPosition = victim.WorldPosition;
		attachAt = Time.Now + Property( "AbilityCastDelay", 0.2f );
		attached = false;
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), Hero.WorldPosition, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), Hero.WorldPosition );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( victim.IsValid() && victim.Active ) lastPosition = victim.WorldPosition;

		if ( !attached )
		{
			if ( Time.Now < attachAt ) return;
			attached = true;
			detonateAt = Time.Now + Property( "ShockDelay", 3.5f );
			// The mark is the game's own charge modifier carried as a status: its particle on the victim,
			// gone the moment the detonation lands. A victim lost during the cast delay goes off at once.
			if ( victim.IsValid() )
				DeadlockStatus.Apply( victim, Mark );
			else
				Detonate();
			return;
		}

		if ( Time.Now >= detonateAt || !victim.IsValid() )
			Detonate();
	}

	private DeadlockStatusSpec Mark => new()
	{
		Attacker = Hero.GameObject,
		Name = Modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = MathF.Max( detonateAt - Time.Now, 0.05f ),
		Particle = Modifier?.GetStringProperty( "m_strParticleStatusEffect" ),
	};

	private void Detonate()
	{
		Play( Modifier?.GetStringProperty( "m_ExplodeParticle" ), lastPosition, Rotation.Identity, false );
		PlaySound( Modifier?.GetStringProperty( "m_sStartSound" ), lastPosition );
		DamageArea( lastPosition, Property( "ShockRadius", 5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage", 35f ) ), status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key + ".stun",
				Duration = Property( "StunDuration", 0.9f ),
				Stunned = true,
			} );
		Finish();
	}

	public override void End() { }
}

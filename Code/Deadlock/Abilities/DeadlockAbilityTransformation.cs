using System;

namespace Deadlock;

/// <summary>
/// The Werewolf's Lycan Curse (ability_werewolf_transformation): the hero turns into the wolf its modifier names
/// (m_WerewolfModel) for the ability's AbilityDuration (15), running BonusMoveSpeed (1.5m) faster and holding
/// BonusHealth (125, spirit-scaled) more than it had. The game raises the hero's max health by that; a cast can't
/// raise this hero's max health, so the health is healed and the transformation carries the same share as a cut to
/// the damage it takes, wearing the transformation's particle, its BonusFireRate (60) and paying its expiry sound.
/// <para>
/// The cast spends the whole rage bar (<see cref="DeadlockHero.Rage"/>) and a full bar is what makes it castable.
/// While it runs every hit landed buys more of it: BonusDurationOnBullet (0.15), BonusDurationOnLightMelee (0.5) and
/// BonusDurationOnHeavyMelee (1.5) a hit, and BonusDurationPerHealthPercentLost (0.1) for each percent of health a
/// hit takes. Not modelled: the ready state (ReadyDuration 3, m_bAutoTransformOnReadyComplete) and the activation
/// under AutoActivateHealthThreshold (20) both need a cast started off the hero's cooldown, which only the input
/// path does; the stacking buff (MaxStacks 15, StackDuration 5) states no effect a stack has; HeadshotResist (-20)
/// has no field on the status spec.
/// </para>
/// </summary>
public sealed class DeadlockAbilityTransformation : DeadlockAbility
{
	private float left;
	private DeadlockStatusSpec worn;
	private float statusLeft;

	public DeadlockAbilityTransformation( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override float MoveSpeedBonus => left > 0f ? Property( "BonusMoveSpeed" ) : 0f;

	public override bool Cast( SceneTraceResult aim )
	{
		var bonus = Scaled( "BonusHealth", Property( "BonusHealth" ) );
		if ( bonus <= 0f || Slot.Duration <= 0f ) return false;
		// The entry sets AbilityResourceCost 0 on the curse: the whole bar is the price, and paying it is the cast.
		if ( !Hero.SpendRage() ) return false;

		left = Slot.Duration;
		Hero.TakeRageCarry();
		Hero.CurseRunning = true;
		WearBody( Modifier?.GetSubCollection( "m_WerewolfModel" )?.GetStringProperty( "m_ModelName" ) );
		Hero.Heal( bonus );
		worn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Modifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = left,
			DamageTakenPercent = Hero.MaxHealth > 0f ? -Math.Clamp( bonus / Hero.MaxHealth * 100f, 0f, 90f ) : 0f,
			FireRatePercent = Scaled( "BonusFireRate", Property( "BonusFireRate" ) ),
			Particle = Modifier?.GetStringProperty( "m_strParticleEffect" ),
		};
		WearStatus();
		Loop( Modifier?.GetStringProperty( "m_sAmbientLoopingSound" ), Hero.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		Extend( Hero.TakeRageCarry() );
		if ( left <= 0f )
			Finish();
	}

	internal override void OnMeleeHit( GameObject victim, bool heavy )
		=> Extend( heavy ? Property( "BonusDurationOnHeavyMelee" ) : Property( "BonusDurationOnLightMelee" ) );

	internal override void OnDamaged( float damage, DamageInfo hit )
	{
		if ( damage > 0f && Hero.MaxHealth > 0f )
			Extend( damage / Hero.MaxHealth * 100f * Property( "BonusDurationPerHealthPercentLost" ) );
	}

	public override void End()
	{
		left = 0f;
		Hero.CurseRunning = false;
		WearOwnBody();
		Play( Slot.Data?.GetStringProperty( "m_TransformEndParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Modifier?.GetStringProperty( "m_sExpiredSound" ) );
	}

	// A bought second has to reach the status too, which was applied with the cast's own length.
	private void Extend( float seconds )
	{
		if ( seconds <= 0f || left <= 0f ) return;
		left += seconds;
		if ( left > statusLeft )
			WearStatus();
	}

	private void WearStatus()
	{
		if ( worn is null ) return;
		worn.Duration = left;
		DeadlockStatus.Apply( Hero.GameObject, worn );
		statusLeft = left;
	}

	private KVObject Modifier => Slot.Data?.GetSubCollection( "m_WerewolfModifier" );
}

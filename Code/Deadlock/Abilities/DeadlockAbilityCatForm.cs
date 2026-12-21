using System;

namespace Deadlock;

/// <summary>
/// Calico's Cat Form (ability_nano_catform): the hero turns into a cat - the ability's own m_ModelChange body, with
/// its own animgraph - for BuffDuration (15s), its run climbing from MinBonusMoveSpeedPercent (30) to
/// MaxBonusMoveSpeedPercent (65) over SpeedBuildDuration (4) while its damage dealt drops by
/// CatFormDamageDealtReduction (-100: a cat hurts nothing). The game cuts the form short when the cat is hit
/// (InterruptCooldown 6 is the cooldown it leaves) and slows it by EnemyDamageSpeedPenalty (65) when it strikes it;
/// nothing here reports what hits the hero, so the form runs its buff out.
/// </summary>
public sealed class DeadlockAbilityCatForm : DeadlockAbility
{
	private float time;
	private DeadlockParticleEffect form;

	public DeadlockAbilityCatForm( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "BuffDuration" ) <= 0f || Property( "MaxBonusMoveSpeedPercent" ) <= 0f ) return false;

		time = 0f;
		WearBody( Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetSubCollection( "m_ModelChange" )?.GetStringProperty( "m_ModelName" )
			?? Slot.Data?.GetSubCollection( "m_ModelChange" )?.GetStringProperty( "m_ModelName" ) );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "BuffDuration", 15f ),
			DamageDealtPercent = Property( "CatFormDamageDealtReduction", -100f ),
			Particle = Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
		} );
		Play( Slot.Data?.GetStringProperty( "m_PoofInParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		form = Play( Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strMeow" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		if ( time >= Property( "BuffDuration", 15f ) )
			Finish();
	}

	// The game's run bonus builds over SpeedBuildDuration and holds at its top for the rest of the form.
	public override float MoveSpeedBonus
	{
		get
		{
			var build = MathF.Max( Property( "SpeedBuildDuration", 4f ), 0.01f );
			var ramp = Math.Clamp( time / build, 0f, 1f );
			var percent = MathX.Lerp( Property( "MinBonusMoveSpeedPercent", 30f ), Property( "MaxBonusMoveSpeedPercent", 65f ), ramp );
			return (Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed) * percent * 0.01f;
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref form );
		WearOwnBody();
		Play( Slot.Data?.GetStringProperty( "m_PoofOutParticle" ), Hero.WorldPosition, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCatformEndSound" ) );
	}
}

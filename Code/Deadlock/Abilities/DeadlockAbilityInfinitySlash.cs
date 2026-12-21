using System;

namespace Deadlock;

/// <summary>
/// Yamato's Shadow Form (ability_infinity_slash): the caster winds up for AbilityChannelTime (1.5), rooted where it
/// stands (ChannelMoveSpeed 0), with the game's own channel loop and range effect, then wears the shadow for
/// AbilityDuration (5): run at AbilitySpeedPct (60) percent more and MaxHealthRegen (15) health a second, wearing the
/// buff's particle and its BulletResist and TechResist (30 each).
/// </summary>
public sealed class DeadlockAbilityInfinitySlash : DeadlockAbility
{
	private float time;
	private bool unleashed;
	private DeadlockParticleEffect channel;
	private DeadlockParticleEffect buff;
	private DeadlockSoundVoice hum;

	public DeadlockAbilityInfinitySlash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || Property( "AbilitySpeedPct" ) <= 0f ) return false;

		time = 0f;
		unleashed = false;
		channel = Play( Slot.Data?.GetStringProperty( "m_AOERangeEffect" ), Hero.WorldPosition, Rotation.Identity, true );
		Play( Slot.Data?.GetStringProperty( "m_AnimCastEffect" ), Hero.WorldPosition, Rotation.Identity, false );
		hum = Loop( Slot.Data?.GetStringProperty( "m_strChannelLoopSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		time += dt;
		var channelTime = Property( "AbilityChannelTime", 1.5f );
		if ( time < channelTime ) return;

		if ( !unleashed )
		{
			unleashed = true;
			DeadlockHero.StopEffect( ref channel );
			DeadlockHero.StopEffect( ref buff );
			hum?.Stop();
			// The model's "shadow" set is the coat and skin the form is worn with.
			Hero.SetBodyVariant( "shadow" );
			var data = Slot.Data;
			buff = Play( data?.GetSubCollection( "m_BuffTimerModifier" )?.GetStringProperty( "m_strParticleEffect" ),
				Hero.WorldPosition, Rotation.Identity, true );
			DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
				Duration = Property( "AbilityDuration", 5f ),
				TechResistPercent = Property( "TechResist", 30f ),
				BulletDamageTakenPercent = -Property( "BulletResist", 30f ),
			} );
		}

		Hero.Heal( Property( "MaxHealthRegen", 15f ) * dt );
		if ( time >= channelTime + Property( "AbilityDuration", 5f ) ) Finish();
	}

	public override float MoveSpeedBonus
	{
		get
		{
			var run = Hero.Data.MaxMoveSpeed + Hero.GearMoveSpeed;
			if ( !unleashed ) return -run;
			return run * Property( "AbilitySpeedPct", 60f ) * 0.01f;
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref channel );
		DeadlockHero.StopEffect( ref buff );
		Hero.SetBodyVariant( "" );
		time = 0f;
		unleashed = false;
	}
}

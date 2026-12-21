using System;

namespace Deadlock;

/// <summary>
/// The Doorman's Hotel Guest (ability_doorman_hotel): the chosen enemy hero within AbilityCastRange (7m) is checked
/// in over AbilityChannelTime (1) and held in stasis for AbilityDuration (6.5), frozen where it stands with the game's
/// own freeze particle and start sound, and takes Damage (75, spirit-scaled) when it is shown out. The other room the
/// game holds its guest in isn't built, so the guest stays in the scene held rather than taken out of it, and the
/// hotel's time slow on its surroundings rides no clock this package has.
/// </summary>
public sealed class DeadlockAbilityHotel : DeadlockAbility
{
	private GameObject guest;
	private float time;
	private float channelTime;
	private float hold;
	private DeadlockParticleEffect channel;
	private DeadlockParticleEffect freeze;

	public DeadlockAbilityHotel( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f || !aim.Hit || !aim.GameObject.IsValid() ) return false;
		var target = aim.GameObject.GetComponentInParent<DeadlockHero>();
		if ( target is not { Active: true } || target == Hero ) return false;
		if ( !IsEnemy( aim.GameObject ) ) return false;
		if ( aim.EndPosition.Distance( Hero.WorldPosition ) > Property( "AbilityCastRange", 7f * DeadlockHeroData.UnitsPerMeter ) )
			return false;

		guest = aim.GameObject;
		time = 0f;
		channelTime = Property( "AbilityChannelTime", 1f );
		hold = Slot.Duration;

		channel = Play( Slot.Data?.GetStringProperty( "m_ChannelStartParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), target.WorldPosition, target.WorldRotation, false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !guest.IsValid() || !guest.Active )
		{
			Finish();
			return;
		}

		time += dt;
		if ( time < channelTime ) return;

		if ( time < channelTime + hold )
		{
			if ( freeze is null )
			{
				DeadlockHero.StopEffect( ref channel );
				freeze = Play( FreezeParticle, guest.WorldPosition, guest.WorldRotation, false );
				PlaySound( Slot.Data?.GetSubCollection( "m_FreezeModifier" )?.GetStringProperty( "m_sStartSound" ), guest.WorldPosition );
			}

			// The guest is held rather than taken away: the hold is re-applied so a broken cast lets it go.
			DeadlockStatus.Apply( guest, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key,
				Duration = 0.25f,
				Stunned = true,
				Particle = FreezeParticle,
			} );
			return;
		}

		ShowOut();
		Finish();
	}

	private void ShowOut()
	{
		var damage = Scaled( "Damage", Property( "Damage" ) );
		var at = guest.WorldPosition;
		if ( damage > 0f )
			DamageArea( at, Hero.Radius * 4f, damage );

		PlaySound( Slot.Data?.GetStringProperty( "m_strLateHitConfirmSound" ), at );
	}

	private string FreezeParticle => Slot.Data?.GetSubCollection( "m_FreezeModifier" )?.GetStringProperty( "m_strParticleEffect" );

	public override void End()
	{
		DeadlockHero.StopEffect( ref channel );
		DeadlockHero.StopEffect( ref freeze );
		guest = null;
		time = 0f;
	}
}

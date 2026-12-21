using System;

namespace Deadlock;

/// <summary>
/// Mirage's Traveler (mirage_teleport): the hero goes where it aimed, within SearchRadius (30m), once the game's
/// TeleportCompletedTime (3) has run - channelling with the game's own cast, channel, depart and arrive sounds and its
/// start and end particles, and a stun, a sleep, a hold or a glitch breaks the channel the way the game's interrupting
/// states do. Arriving wears the buff modifier that follows the teleport for MovementSpeedBonusDuration (12): its
/// CombatBarrier (400) ahead of the hero's health, with BonusMoveSpeed and BonusFireRate as the entry leaves them (0).
/// The game moves the hero to any point its minimap names; this cast takes the point the ability was aimed at.
/// </summary>
public sealed class DeadlockAbilityMirageTeleport : DeadlockAbility
{
	private Vector3 at;
	private float pending;
	private bool travelling;
	private DeadlockParticleEffect start;

	public DeadlockAbilityMirageTeleport( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "SearchRadius", 30f * DeadlockHeroData.UnitsPerMeter );
		var across = aim.EndPosition - Hero.WorldPosition;
		if ( across.Length < 1f ) return false;

		at = across.Length > range ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		pending = Property( "TeleportCompletedTime", 3f );
		travelling = true;

		start = Play( Slot.Data?.GetStringProperty( "m_TeleportStartParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Play( Slot.Data?.GetStringProperty( "m_preTeleportParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !travelling ) return;

		if ( DeadlockStatus.IsStunned( Hero.GameObject ) )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_strUnselectedSound" ) );
			Finish();
			return;
		}

		pending -= dt;
		if ( pending > 0f ) return;

		travelling = false;
		DeadlockHero.StopEffect( ref start );
		PlaySound( Slot.Data?.GetStringProperty( "m_strDepartSound" ), Hero.WorldPosition );
		Play( Slot.Data?.GetStringProperty( "m_TeleportEndParticle" ), at, Rotation.Identity, false );

		Hero.WorldPosition = at;
		Hero.Controller.Velocity = Vector3.Zero;
		Hero.Transform.ClearInterpolation();
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = Property( "MovementSpeedBonusDuration", 12f ),
			Barrier = Scaled( "CombatBarrier", Property( "CombatBarrier", 400f ) ),
		} );
		PlaySound( Slot.Data?.GetStringProperty( "m_strArriveSound" ), at );
		Finish();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref start );
		travelling = false;
	}
}

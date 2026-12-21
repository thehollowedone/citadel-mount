using System;

namespace Deadlock;

/// <summary>
/// The Chessmaster's Knight (ability_chessmaster_knightbuff): the caster hops to the friendly hero it aimed at, within
/// AbilityCastRange (28m), landing MoveDistance (13m, spirit-scaled) along the way, and leaves the game's burst particle
/// and hit cue where it lands. The hop leaves that ally the buff modifier for BuffDuration (7): its CombatBarrier (80,
/// spirit-scaled at 0.8) ahead of health and its TechResist, which the entry scales per level boon (0.5) with no base.
/// </summary>
public sealed class DeadlockAbilityKnightBuff : DeadlockAbility
{
	// The hop is one move: it takes this long whatever the distance, the way a piece is placed rather than flown.
	private const float HopTime = 0.25f;

	public override bool ClaimsMovement => true;

	private Vector3 destination;
	private float speed;
	private DeadlockHero ally;

	public DeadlockAbilityKnightBuff( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "MoveDistance" ) <= 0f ) return false;

		var host = aim.GameObject.IsValid() ? aim.GameObject.GetComponentInParent<DeadlockHero>() : null;
		if ( host is not { Active: true } || host == Hero || IsEnemy( host.GameObject ) ) return false;
		if ( aim.EndPosition.Distance( Hero.WorldPosition ) > Property( "AbilityCastRange", 28f * DeadlockHeroData.UnitsPerMeter ) )
			return false;

		// The hop closes to the target's side, no further than the knight's own move.
		var toward = (host.WorldPosition - Hero.WorldPosition).WithZ( 0f );
		var distance = MathF.Min( Property( "MoveDistance", 13f * DeadlockHeroData.UnitsPerMeter ),
			MathF.Max( toward.Length - 48f, 0f ) );
		destination = Hero.WorldPosition + (toward.Length > 1f ? toward.Normal : Vector3.Zero) * distance;
		speed = distance / HopTime;
		ally = host;

		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		var controller = Hero.Controller;
		var across = destination - Hero.WorldPosition;
		var flat = across.WithZ( 0f );
		if ( flat.Length <= 24f || speed <= 0f )
		{
			Land();
			Finish();
			return;
		}

		controller.Velocity = flat.Normal * MathF.Min( speed, flat.Length / MathF.Max( dt, 0.001f ) );
		controller.Move();
	}

	private void Land()
	{
		Play( Slot.Data?.GetStringProperty( "m_ExplosionParticle" ), Hero.WorldPosition, Hero.WorldRotation, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ) );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );

		var duration = Property( "BuffDuration", 7f );
		if ( !ally.IsValid() || duration <= 0f ) return;
		// TechResist carries no m_strValue here: the only number on it is 0.5 per level boon, so it pays from boons
		// rather than from spirit, which Scaled() would have charged.
		var boons = Hero.Data?.BoonsAt( Hero.Level ) ?? 0;
		DeadlockStatus.Apply( ally.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Data?.GetSubCollection( "m_BuffModifier" )?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = duration,
			Barrier = Scaled( "CombatBarrier", Property( "CombatBarrier", 80f ) ),
			TechResistPercent = Property( "TechResist" ) + boons * Scale( "TechResist" ),
		} );
	}
}

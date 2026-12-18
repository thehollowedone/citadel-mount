using System;

namespace Deadlock;

/// <summary>
/// Abrams' Seismic Impact (citadel_ability_bull_leap): a leap that comes down on the aimed point and crashes
/// there, damaging everything within the game's impact radius and height and stunning it for the game's
/// StunDuration (1.6). The game also makes the leap unstoppable; nothing here tracks states like that yet.
/// </summary>
public sealed class DeadlockAbilityLeap : DeadlockAbility
{
	private bool airborne;
	private bool leftGround;
	private float time;
	private DeadlockParticleEffect hover;

	public DeadlockAbilityLeap( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var toss = Property( "TossSpeed", 450f );
		if ( toss <= 0f || !Hero.Controller.IsOnGround ) return false;

		// The horizontal speed that reaches the aimed point over the toss's up and down.
		var airtime = 2f * toss / MathF.Max( Hero.EffectiveGravity, 1f );
		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var horizontal = across.Length > 1f ? across.Normal * (across.Length / airtime) : Vector3.Zero;

		Hero.Launch( horizontal, toss );
		Hero.Trigger( Slot.CastAction );
		hover = Play( HoverParticle, Hero.WorldPosition, Hero.WorldRotation, true );
		airborne = true;
		leftGround = false;
		time = 0f;
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !airborne )
			return;

		time += dt;
		if ( !leftGround )
		{
			// Blocked under a ceiling the leap never leaves the ground; give up rather than hang here.
			leftGround = !Hero.Controller.IsOnGround;
			if ( !leftGround && time > 0.5f )
				Finish();
			return;
		}

		if ( !Hero.Controller.IsOnGround && time < 10f )
			return;

		airborne = false;
		DeadlockHero.StopEffect( ref hover );

		// Down hard: everything near the crash takes the impact and the game's stun.
		var at = Hero.WorldPosition;
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		DamageArea( at, Property( "ImpactRadius", 9f * DeadlockHeroData.UnitsPerMeter ), Scaled( "Damage", Slot.Damage ),
			Property( "ImpactHeight", 6f * DeadlockHeroData.UnitsPerMeter ), DeadlockStatusSpec.Stun( Slot.Data, Hero.GameObject ) );
		Finish();
	}

	public override void End()
	{
		airborne = false;
		DeadlockHero.StopEffect( ref hover );
	}

	private string HoverParticle => Slot.Data?.GetStringProperty( "m_HoverParticle" );
}

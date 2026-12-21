using System;

namespace Deadlock;

/// <summary>
/// Orion's Charged Shot (ability_charged_shot): the hero holds the game's own channel particle for its
/// AbilityCastDelay (0.5) and then sends one arrow down the crosshair at the weapon's bullet speed (8000) and its
/// gravity scale (0.3), striking the body it reaches for Damage (80, spirit-scaled), wearing the charger's own
/// channel and shock particles and the arrow's impact effect. The game holds the shot for as long as the hero keeps
/// the channel (AbilityChannelTime) and lets the arrow ricochet off walls (WallRicochet); nothing here reads a held
/// button, so every shot is the shortest hold and a wall ends the arrow.
/// </summary>
public sealed class DeadlockAbilityChargedShot : DeadlockAbilityProjectile
{
	private SceneTraceResult aim;
	private float pending;
	private bool charging;
	private DeadlockParticleEffect channel;

	public DeadlockAbilityChargedShot( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Charged Shot";

	public override bool Cast( SceneTraceResult aim )
	{
		this.aim = aim;
		pending = Property( "AbilityCastDelay", 0.5f );
		charging = true;
		channel = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.From( Hero.EyeAngles ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( charging )
		{
			pending -= dt;
			if ( pending > 0f ) return;

			charging = false;
			DeadlockHero.StopEffect( ref channel );
			Play( Slot.Data?.GetStringProperty( "m_ShootParticle" ), Hero.WorldPosition, Rotation.From( Hero.EyeAngles ), false );
			PlaySound( Slot.CastSound);
			if ( !base.Cast( aim ) )
				Finish();
			return;
		}

		base.Tick( dt );
	}

	public override void End() => DeadlockHero.StopEffect( ref channel );

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.LookAt( (trace.HitPosition - Hero.WorldPosition).Normal ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );

		// The arrow is one bullet: only the body it reached takes it.
		if ( trace.GameObject.IsValid() && trace.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim && IsEnemy( trace.GameObject ) )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = at, Damage = Scaled( "Damage", Slot.Damage ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
			victim.OnDamage( hit );
		}
		Finish();
	}
}

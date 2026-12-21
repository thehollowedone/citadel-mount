using System;

namespace Deadlock;

/// <summary>
/// Gunslinger's Demontrigger Blitz (gunslinger_salvo, which Skyrunner's fourth slot binds): the hero names an enemy inside
/// AbilityCastRange (60m) and channels AbilityChannelTime (1) after the entry's own second of wind-up, sending TotalShots
/// (4) rounds across the channel - one every channel/TotalShots, because the entry states the count and the window but
/// not the spacing - each for ProcDamagePercentage (220) percent of the weapon's own damage. A round is a bullet, so it
/// lands on the first body in the line and another enemy can intercept it. The tick the game names (TickRate 0.5) lands
/// the same four rounds in a different rhythm; nothing else in the round reads it.
/// </summary>
public sealed class DeadlockAbilityGunslingerSalvo : DeadlockAbilityChannel
{
	private GameObject target;
	private float gap;
	private float carry;
	private int left;

	public DeadlockAbilityGunslingerSalvo( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => MathF.Max( Property( "AbilityChannelTime", 1f ), 0.1f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Hero.Primary is null ) return false;

		var reach = Property( "AbilityCastRange", 60f * DeadlockHeroData.UnitsPerMeter );
		target = UnitTarget( aim, reach, 40f );
		if ( target is null ) return Hero.NoteCastRefusal( "salvo-no-target" );

		left = Math.Max( 1, (int)MathF.Round( Property( "TotalShots", 4f ) ) );
		gap = ChannelTime / left;
		carry = 0f;
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		carry -= dt;
		if ( carry > 0f || left <= 0 ) return;
		carry = gap;
		left--;
		Fire();
	}

	private void Fire()
	{
		Play( Slot.Data?.GetStringProperty( "m_ShootParticle" ) ?? Slot.Data?.GetStringProperty( "m_szMuzzleFlashEffectName" ),
			Hero.WorldPosition, Rotation.From( Hero.EyeAngles ), false );

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var aim = Hero.Aim( Property( "AbilityCastRange", 60f * DeadlockHeroData.UnitsPerMeter ) );
		var to = target.IsValid() ? target.WorldPosition + Vector3.Up * 24f : aim.EndPosition;
		var across = to - from;
		if ( across.Length < 1f ) return;

		// A bullet, not a homing shot: the first body on the line takes the round.
		var trace = Hero.Scene.Trace.Ray( from, from + across.Normal * (across.Length + 64f) ).Radius( 4f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() || trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } hurt )
			return;
		if ( !IsEnemy( trace.GameObject ) ) return;

		var damage = Hero.Primary.Damage * (Property( "ProcDamagePercentage", 220f ) * 0.01f);
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = trace.EndPosition, Damage = damage };
		hit.Tags.Add( "ability" );
		hit.Tags.Add( "bullet" );
		DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
		hurt.OnDamage( hit );
		Hero.NotifyAbilityHit( trace.GameObject, damage );
	}
}

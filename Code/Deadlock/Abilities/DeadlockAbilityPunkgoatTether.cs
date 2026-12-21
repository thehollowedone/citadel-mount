using System;

namespace Deadlock;

/// <summary>
/// The Punkgoat's Tether (ability_punkgoat_tether): the rope goes out to an enemy hero within AbilityCastRange
/// (12m) for Damage (120, spirit-scaled), then holds it for the ability's AbilityDuration (2.8) - DPS (45,
/// spirit-scaled) through the tethered modifier and a move slow that climbs from MoveSpeedSlowMinPct (25) to
/// MoveSpeedSlowMaxPct (35) with the rope's stretch - until the line breaks past RopeSnapDistance (45m). The game
/// drags the tethered body to the caster (PullForceMax 2000) and covers PullDistance (4m) doing it; nothing here
/// carries another body, so the rope is its damage, its slow and its line.
/// </summary>
public sealed class DeadlockAbilityPunkgoatTether : DeadlockAbility
{
	private GameObject victim;
	private float left;
	private float carry;
	private float stretch;
	private DeadlockParticleEffect rope;

	public DeadlockAbilityPunkgoatTether( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Slot.Duration <= 0f ) return false;
		victim = Aimed( aim );
		if ( victim is null ) return false;

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = victim.WorldPosition, Damage = Scaled( "Damage", Slot.Damage ) };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( victim, hit );
		victim.GetComponentInParent<Component.IDamageable>().OnDamage( hit );

		rope = Play( Slot.Data?.GetStringProperty( "m_RopeParticle" ), victim.WorldPosition + Vector3.Up * 32f,
			Rotation.LookAt( victim.WorldPosition - Hero.WorldPosition ), true );
		PlaySound( Tethered?.GetStringProperty( "m_sStartSound" ) );
		left = Slot.Duration;
		carry = 0f;
		stretch = 0f;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( victim is null ) return;

		left -= dt;
		var span = (victim.WorldPosition - Hero.WorldPosition).Length;
		if ( !victim.IsValid() || left <= 0f || span > Property( "RopeSnapDistance", 45f * DeadlockHeroData.UnitsPerMeter ) )
		{
			Finish();
			return;
		}

		stretch = Math.Clamp( span / MathF.Max( Property( "RopeLength", 2f * DeadlockHeroData.UnitsPerMeter ), 1f ), 0f, 1f );

		// The rope's own countdown cue (m_strTimerSound, Punkgoat.Tether.Timer) ticks on the whole seconds left.
		if ( (int)MathF.Ceiling( left ) != (int)MathF.Ceiling( left + dt ) )
			PlaySound( Slot.Data?.GetStringProperty( "m_strTimerSound" ) );

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.25f ), 0.05f );

		DeadlockStatus.Apply( victim, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Tethered?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = carry,
			SlowPercent = MathX.Lerp( Property( "MoveSpeedSlowMinPct", 25f ), Property( "MoveSpeedSlowMaxPct", 35f ), stretch ),
			Particle = Tethered?.GetStringProperty( "m_strParticleStatusEffect" ),
		} );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref rope );
		if ( victim.IsValid() )
			PlaySound( Tethered?.GetStringProperty( "m_sExpiredSound" ), victim.WorldPosition );
		victim = null;
		left = 0f;
	}

	/// <summary>The enemy hero the rope goes out to: what the cast aimed at, else the nearest one in reach.</summary>
	private GameObject Aimed( SceneTraceResult aim )
	{
		if ( aim.GameObject.IsValid() && aim.GameObject.GetComponentInParent<DeadlockHero>() is { Active: true } picked &&
			picked.GameObject != Hero.GameObject && IsEnemy( picked.GameObject ) )
			return picked.GameObject;

		var reach = Property( "AbilityCastRange", 12f * DeadlockHeroData.UnitsPerMeter );
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var hero in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active || hero.GameObject == Hero.GameObject || !IsEnemy( hero.GameObject ) ) continue;

			var distance = (hero.WorldPosition - aim.EndPosition).WithZ( 0f ).Length;
			if ( distance > reach || distance >= closest ) continue;
			closest = distance;
			best = hero.GameObject;
		}
		return best;
	}

	private KVObject Tethered => Slot.Data?.GetSubCollection( "m_TetheredModifier" );
}

using System;

namespace Deadlock;

/// <summary>
/// Chrono's Time Wall (citadel_ability_chrono_time_wall): a wall TimeWallWidth (8m) wide, TimeWallHeight (4m) tall
/// and TimeWallDepth (0.5m) thick goes up along the hero's look at the aimed point, within AbilityCastRange, forming
/// over TimeWallFormationTime (0.5) and standing AbilityDuration (5.5). Every half second the units inside it are
/// slowed MovementSlowPct (64) for AuraEffectDuration (2), wearing the wall aura's own debuff particle. The game also
/// slows every bullet that crosses the wall (TimeWallTimeScale) and speeds its own side's (TimeWallTimeScaleFriendly);
/// the mount's bullets are instantaneous traces, so there is no flight to slow and only the wall's slow is left.
/// </summary>
public sealed class DeadlockAbilityTimeWall : DeadlockAbility
{
	private Vector3 center;
	private float yaw;
	private float life;
	private float formation;
	private float aura;
	private bool formed;
	private DeadlockParticleEffect charge;
	private DeadlockParticleEffect wall;

	public DeadlockAbilityTimeWall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f ) return false;

		var range = Property( "AbilityCastRange", 200f );
		var across = aim.EndPosition - Hero.WorldPosition;
		center = across.Length > range && across.Length > 1f ? Hero.WorldPosition + across.Normal * range : aim.EndPosition;
		yaw = Hero.EyeAngles.yaw;
		life = Slot.Duration;
		formation = Property( "TimeWallFormationTime", 0.5f );
		aura = 0f;
		formed = formation <= 0f;

		charge = Play( Slot.Data?.GetStringProperty( "m_TimeWallChargeParticle" ), center, Rotation.FromYaw( yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), center );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !formed )
		{
			formation -= dt;
			if ( formation > 0f ) return;

			formed = true;
			DeadlockHero.StopEffect( ref charge );
			wall = Play( Slot.Data?.GetStringProperty( "m_TimeWallParticle" ), center, Rotation.FromYaw( yaw ), false );
			PlaySound( Slot.Data?.GetStringProperty( "m_strWallCreated" ), center );
		}

		life -= dt;
		if ( life <= 0f )
		{
			Finish();
			return;
		}

		aura -= dt;
		if ( aura > 0f ) return;
		aura = 0.5f;
		Slow( center );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref charge );
		DeadlockHero.StopEffect( ref wall );
	}

	/// <summary>Everything enemy that stands in the wall's slab takes the game's slow.</summary>
	private void Slow( Vector3 at )
	{
		var halfWidth = Property( "TimeWallWidth", 8f * DeadlockHeroData.UnitsPerMeter ) * 0.5f;
		var halfDepth = Property( "TimeWallDepth", 0.5f * DeadlockHeroData.UnitsPerMeter ) * 0.5f;
		var height = Property( "TimeWallHeight", 4f * DeadlockHeroData.UnitsPerMeter );
		var facing = Rotation.FromYaw( yaw );

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, MathF.Sqrt( halfWidth * halfWidth + height * height ) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			var offset = unit.WorldPosition - at;
			if ( offset.z < -16f || offset.z > height ) continue;
			if ( MathF.Abs( Vector3.Dot( offset, facing.Forward ) ) > halfDepth + 16f ) continue;
			if ( MathF.Abs( Vector3.Dot( offset, facing.Right ) ) > halfWidth ) continue;

			DeadlockStatus.Apply( unit, SlowSpec );
		}
	}

	private DeadlockStatusSpec SlowSpec => new()
	{
		Attacker = Hero.GameObject,
		Name = EffectModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "AuraEffectDuration", 2f ),
		SlowPercent = Property( "MovementSlowPct" ),
		Particle = EffectModifier?.GetStringProperty( "m_DebuffParticle" ),
	};

	private KVObject EffectModifier => Slot.Data?.GetSubCollection( "m_AuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );
}

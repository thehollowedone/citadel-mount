using System;

namespace Deadlock;

/// <summary>
/// The Werewolf's Net Shot (ability_werewolf_netshot): the bolo goes down the look at the gun's own speed (3000)
/// and takes the first enemy it reaches for Damage (40, spirit-scaled), leaving the net on it - SlowPercent (16)
/// for DebuffDuration (1.5), wearing the debuff modifier's particle and its ambient loop. The game roots what the
/// bolo catches for RootDuration (0 in this data, so never), and its RicochetCount (0 here) would carry it to
/// another body.
/// </summary>
public sealed class DeadlockAbilityNetShot : DeadlockAbility
{
	public DeadlockAbilityNetShot( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "Damage", Slot.Damage );
		if ( damage <= 0f ) return false;

		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var reach = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flRange", 4000f ) ?? 4000f;
		var radius = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flBulletRadius", 38f ) ?? 38f;

		Play( Slot.Data?.GetSubCollection( "m_mapCastEventParticles" )?.GetStringProperty( "CAST_COMPLETED" ), from, facing, false );
		Hero.Trigger( Slot.CastAction );

		var to = from + facing.Forward * reach;
		foreach ( var target in LineTargets( from, to, MathF.Max( radius, Hero.Radius ), 1 ) )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			DeadlockStatus.Apply( target, Net );
			PlaySound( DebuffModifier?.GetStringProperty( "m_sStartSound" ), target.WorldPosition );
			break;
		}

		Finish();
		return true;
	}

	private DeadlockStatusSpec Net => new()
	{
		Attacker = Hero.GameObject,
		Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "DebuffDuration", 1.5f ),
		SlowPercent = Property( "SlowPercent", 16f ),
		Root = Property( "RootDuration", 0f ) > 0f,
		Particle = DebuffModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );
}

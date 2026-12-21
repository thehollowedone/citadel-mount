using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// The Werewolf's Unload (ability_werewolf_unload_gun2): MaxShots (3) shots let go down the gun's own line in one
/// pull, each for Damage (40) plus CurrentHealthDamagePercentage (2.5) of the victim's current health, wearing the
/// gun's reload particle for the pull. The game buys the pull its BonusFireRate (300) and pays an accuracy penalty
/// (AccuracyPercentage -30) for it, both weapon stats this mount's fire doesn't read; the shots here fan off the
/// aim by the weapon's own spread.
/// </summary>
public sealed class DeadlockAbilityUnloadGun : DeadlockAbility
{
	public DeadlockAbilityUnloadGun( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Property( "Damage" );
		if ( damage <= 0f ) return false;

		var shots = Math.Max( 1, (int)Property( "MaxShots", 3f ) );
		var spread = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_Spread", 1f ) ?? 1f;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var reach = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flRange", 4000f ) ?? 4000f;

		Play( Slot.Data?.GetStringProperty( "m_GunReloadParticle" ), from, Rotation.From( Hero.EyeAngles ), false );
		Hero.Trigger( Slot.CastAction );

		for ( var i = 0; i < shots; i++ )
		{
			var yaw = Hero.EyeAngles.yaw + (i - (shots - 1) * 0.5f) * spread;
			var facing = Rotation.FromYaw( yaw );
			var trace = Hero.Scene.Trace.Ray( from, from + facing.Forward * reach )
				.IgnoreGameObjectHierarchy( Hero.GameObject )
				.WithoutTags( DeadlockHero.PassableTag, "trigger" )
				.Run();

			if ( !trace.Hit || !trace.GameObject.IsValid() ) continue;
			if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } victim || !IsEnemy( trace.GameObject ) ) continue;

			var amount = damage + CurrentHealthOf( trace.GameObject ) * Property( "CurrentHealthDamagePercentage", 2.5f ) * 0.01f;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = trace.EndPosition, Damage = amount };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
			victim.OnDamage( hit );
			Play( Slot.ImpactParticle, trace.EndPosition, facing, false );
		}

		Finish();
		return true;
	}

	private static float CurrentHealthOf( GameObject unit )
	{
		if ( unit.GetComponentInParent<DeadlockHero>() is { Active: true } hero ) return hero.Health;
		if ( unit.GetComponentInParent<BaseNpc>() is { } npc ) return npc.Health;
		return 0f;
	}
}

using System;
using Sandbox.Npcs;

namespace Deadlock;

/// <summary>
/// Vindicta's Crow (citadel_ability_hornet_sting): a flight of the game's own daggers (m_iBullets 13, each one
/// striking a body at most once) fired along the look, each for ImpactDamage (40, spirit-scaled) and the game's
/// debuff - DotHealthPercent (2.2) of the victim's max health a second for DebuffDuration (5), wearing the debuff
/// modifier's own particle. The game's bullet resist and tech armor cuts on the victim ride resist stats this
/// project's status specs don't carry, so the bleed is what the daggers leave.
/// </summary>
public sealed class DeadlockAbilityHornetSting : DeadlockAbility
{
	public DeadlockAbilityHornetSting( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "ImpactDamage", Property( "ImpactDamage", Slot.Damage ) );
		if ( damage <= 0f ) return false;

		var facing = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		var end = from + facing.Forward * Reach;
		Play( TracerParticle, from, facing, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.CastAction );

		var limit = Math.Max( 1, (int)Bullets );
		foreach ( var target in LineTargets( from, end, MathF.Max( BulletRadius, Hero.Radius ), limit ) )
		{
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
			DeadlockStatus.Apply( target, Bleed( target ) );
			Play( Slot.Data?.GetStringProperty( "m_HitParticle" ), target.WorldPosition + Vector3.Up * 32f, facing, false );
		}

		Finish();
		return true;
	}

	/// <summary>The game's bleed: a share of the victim's own max health a second, for the debuff's length.</summary>
	private DeadlockStatusSpec Bleed( GameObject victim )
		=> new()
		{
			Attacker = Hero.GameObject,
			Name = DebuffModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "DebuffDuration", 5f ),
			DamagePerSecond = MaxHealthOf( victim ) * Property( "DotHealthPercent", 2.2f ) * 0.01f,
			TickInterval = MathF.Max( Property( "TickRate", 1f ), 0.05f ),
			Particle = DebuffModifier?.GetStringProperty( "m_strParticleStatusEffect" ),
		};

	private static float MaxHealthOf( GameObject unit )
	{
		if ( unit.GetComponentInParent<DeadlockHero>() is { Active: true } hero ) return hero.MaxHealth;
		if ( unit.GetComponentInParent<BaseNpc>() is { } npc ) return npc.MaxHealth;
		return 0f;
	}

	private KVObject DebuffModifier => Slot.Data?.GetSubCollection( "m_DebuffModifier" );

	private string TracerParticle => Slot.Data?.GetStringProperty( "m_RicochetTracerParticle" );

	private float Bullets => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
		?.GetFloatProperty( "m_iBullets", 13f ) ?? 13f;

	private float BulletRadius => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
		?.GetFloatProperty( "m_flBulletRadius", 26f ) ?? 26f;

	// The game's daggers travel at 4250 units a second; their reach is the weapon's m_flRange (4000).
	private float Reach => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
		?.GetFloatProperty( "m_flRange", 4000f ) ?? 4000f;
}

using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Ratking's Standard Bearer (ability_ratking_standard_bearer): the standard is planted where the hero stands after
/// its AbilityCastDelay (2s) and stands for the game's FlagDuration (12, the ability's own AbilityDuration is 10)
/// reaching Radius (20m). It is the body its model names (<c>m_FlagModel</c>, ratking_ult_diorama). What hits as it
/// plants takes Damage (200, spirit-scaled); through the standard its own side runs BonusMoveSpeed (5m) faster and
/// takes AllyDamageReduction (15) less damage, and the other side is slowed by SlowPercent (40) and has the ground
/// dash it covers cut by DashSlowPercent (-20, so a dash under the banner covers 80% of its own). The enemy aura
/// sends out rats
/// (m_flRatSpawnInterval 0.5, m_nRatsPerSpawn 1) on m_nRatYawSegments (8) bearings, leaping m_flRatLeapSpeed (500)
/// out to m_flRatTravelRadiusFraction (2) times the flag's reach and living m_flRatLifetime (3); they are the game's
/// rat body (npc_ratking_rat) and carry the same slow, which is the only thing the data gives them to do. The buff
/// the banner hands its own side carries MODIFIER_STATE_SLOW_IMMUNE in its enabled-state mask, so units under it are
/// not slowed while it holds; the mask is read by name, not assumed.
/// </summary>
public sealed class DeadlockAbilityStandardBearer : DeadlockAbilityZone
{
	private const string RatUnit = "npc_ratking_rat";

	private bool planted;
	private float ratCarry;
	private float ratYaw;
	private readonly List<DeadlockSummon> rats = [];

	public DeadlockAbilityStandardBearer( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ZoneName => "Standard";

	protected override string ZoneModel => Slot.Data?.GetStringProperty( "m_FlagModel" );

	protected override string ZoneParticle => Slot.Data?.GetStringProperty( "m_CastParticle" );

	protected override float ZoneRadius => Property( "Radius", 20f * DeadlockHeroData.UnitsPerMeter );

	protected override float ZoneDuration => Property( "FlagDuration", Slot.Duration );

	protected override void Aura( List<GameObject> friendly, List<GameObject> enemy )
	{
		// The standard's own blow lands once, as it plants.
		if ( !planted )
		{
			planted = true;
			PlaySound( Slot.Data?.GetSubCollection( "m_PlantedModifier" )?.GetStringProperty( "m_sExpiredSound" ) );
			DamageArea( Hero.WorldPosition, ZoneRadius, Scaled( "Damage", Slot.Damage ) );
		}

		foreach ( var ally in friendly )
			DeadlockStatus.Apply( ally, new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Key + ".ally",
				Duration = 0.5f,
				DamageTakenPercent = -Property( "AllyDamageReduction", 15f ),
				SlowImmune = SlowImmune,
				Particle = AllyAura?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_AuraBuffParticle" ),
			} );

		foreach ( var foe in enemy )
			DeadlockStatus.Apply( foe, EnemySlow );

		SendRats();
		RatSlow();
	}

	// The rats come out on the aura's own cadence, one bearing at a time round the flag, each leaping as far as
	// twice the flag's reach.
	private void SendRats()
	{
		var aura = Slot.Data?.GetSubCollection( "m_EnemyFlagAuraModifier" );
		if ( aura is null || !ZoneBody.IsValid() ) return;

		// The aura re-applies every half second, so a spawn interval under that sends on every pass and a longer
		// one waits for the pass that has covered it.
		var interval = MathF.Max( aura.GetFloatProperty( "m_flRatSpawnInterval", 0.5f ), 0.05f );
		ratCarry += ZoneInterval;
		if ( ratCarry + .001f < interval ) return;
		ratCarry = 0f;

		var segments = MathF.Max( 1f, aura.GetFloatProperty( "m_nRatYawSegments", 8f ) );
		var count = Math.Max( 1, (int)aura.GetFloatProperty( "m_nRatsPerSpawn", 1f ) );
		var leap = aura.GetFloatProperty( "m_flRatLeapSpeed", 500f );
		var reach = ZoneRadius * MathF.Max( 1f, aura.GetFloatProperty( "m_flRatTravelRadiusFraction", 2f ) );
		var life = aura.GetFloatProperty( "m_flRatLifetime", 3f );
		var from = ZoneBody.WorldPosition;

		for ( var i = 0; i < count; i++ )
		{
			var yaw = ratYaw;
			ratYaw = (ratYaw + 360f / segments) % 360f;

			var rat = DeadlockSummon.Spawn( Hero, RatUnit, from + Vector3.Up * 24f, "Standard Rat" );
			rat.HoldPoint = from + Rotation.FromYaw( yaw ).Forward * reach + Vector3.Up * 24f;
			rat.Speed = MathF.Max( leap, 1f );
			rat.HoverHeight = 0f;
			rat.Lifetime = MathF.Max( life, 0.1f );
			rats.Add( rat );
		}
	}

	// A rat that has a foe in front of it slows it the way the flag does.
	private void RatSlow()
	{
		if ( rats.Count == 0 ) return;
		var reach = 3f * DeadlockHeroData.UnitsPerMeter;

		for ( var i = rats.Count - 1; i >= 0; i-- )
		{
			var rat = rats[i];
			if ( !rat.IsValid() || !rat.GameObject.IsValid() )
			{
				rats.RemoveAt( i );
				continue;
			}
			foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( rat.WorldPosition, reach ) ) )
			{
				if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
				if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
				DeadlockStatus.Apply( unit, EnemySlow );
			}
		}
	}

	// The slow the flag's own aura hands out, re-applied on the aura's half-second cadence.
	private DeadlockStatusSpec EnemySlow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".enemy",
		Duration = 0.5f,
		SlowPercent = Property( "SlowPercent", 40f ),
		DashScalePercent = Property( "DashSlowPercent" ),
	};

	public override void End()
	{
		planted = false;
		ratCarry = 0f;
		ratYaw = 0f;
		foreach ( var rat in rats )
			if ( rat.IsValid() )
				rat.Finish( DeadlockSummonEnd.Dismissed );
		rats.Clear();
		base.End();
	}

	private KVObject AllyAura => Slot.Data?.GetSubCollection( "m_AllyFlagAuraModifier" );

	// The buff the banner hands its own side carries MODIFIER_STATE_SLOW_IMMUNE in its enabled-state mask; reading the
	// mask rather than assuming it means a data change drops the immunity with the buff.
	private bool SlowImmune
		=> AllyAura?.GetSubCollection( "m_modifierProvidedByAura" )?.GetStringProperty( "m_nEnabledStateMask" )
			?.Contains( "MODIFIER_STATE_SLOW_IMMUNE", StringComparison.Ordinal ) == true;
}

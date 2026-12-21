using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Ratking's Rat Swarm (ability_ratking_ratnibble): the rats go out to the aimed point within AbilityCastRange
/// (50m) - thrown as the swarm the data lays out, RatSwarmRows (3) by RatSwarmCols (3) across RatSwarmWidth (400)
/// at ThrowSpeed (22m) with each row set back by RatSwarmRowSpeedStep (4m), at most MaxRats (5) bodies of the game's
/// own rat unit (npc_ratking_rat) - and settle on everything in Radius (10m), biting for DamagePerBite (8,
/// spirit-scaled) a BiteInterval (1) with RatsAttached (2) rats each for DebuffDuration (4), wearing the enemy
/// modifier's own rat particle. ThrowAngle (30) lifts the game's own lobbed throw; the mount's summons fly their own
/// path, so it is not carried. Each bite cuts the victim's bullet and melee resist by ArmorReductionPerBite (1, 2
/// from tier three): the property's type is BULLET_AND_MELEE_RESIST_REDUCTION, which this mount's statuses carry as
/// a damage-taken amp on every source, and the status lands one bite per attached rat rather than growing one bite
/// at a time.
/// </summary>
public sealed class DeadlockAbilityRatNibble : DeadlockAbility
{
	private const string RatUnit = "npc_ratking_rat";

	private readonly List<DeadlockSummon> swarm = [];

	public DeadlockAbilityRatNibble( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DamagePerBite" ) <= 0f || Property( "Radius" ) <= 0f ) return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 50f * DeadlockHeroData.UnitsPerMeter );
		var at = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;

		Play( Slot.CastParticle, Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f), Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		Play( Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_particle" ), at, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, at );
		Hero.Trigger( Slot.CastAction );

		ThrowSwarm( at );
		StatusArea( at, Property( "Radius", 10f * DeadlockHeroData.UnitsPerMeter ), Nibble );
		Finish();
		return true;
	}

	// The swarm's bodies: the data's grid, capped at MaxRats, each thrown at ThrowSpeed to its own place in the area.
	private void ThrowSwarm( Vector3 at )
	{
		var rows = Math.Max( 1, (int)Property( "RatSwarmRows", 3f ) );
		var cols = Math.Max( 1, (int)Property( "RatSwarmCols", 3f ) );
		var most = Math.Max( 0, (int)Property( "MaxRats", 5f ) );
		var speed = MathF.Max( Property( "ThrowSpeed", 22f * DeadlockHeroData.UnitsPerMeter ), 1f );
		var width = Property( "RatSwarmWidth", 400f );
		var spacing = width / cols;
		var step = Property( "RatSwarmRowSpeedStep", 4f * DeadlockHeroData.UnitsPerMeter );

		var spread = at - Hero.WorldPosition;
		var facing = Rotation.FromYaw( DeadlockHero.YawOf( spread ) );
		var from = Hero.WorldPosition + Vector3.Up * 24f;

		for ( var row = 0; row < rows && swarm.Count < most; row++ )
		{
			for ( var col = 0; col < cols && swarm.Count < most; col++ )
			{
				var across = (col - (cols - 1) * .5f) * spacing;
				var start = from + facing.Right * across;
				var target = at + facing.Right * across + facing.Forward * (row * step);

				var rat = DeadlockSummon.Spawn( Hero, RatUnit, start, "Rat Swarm" );
				rat.HoldPoint = target + Vector3.Up * 24f;
				rat.Speed = speed;
				rat.HoverHeight = 0f;
				rat.Lifetime = MathF.Max( Property( "DebuffDuration", 4f ), .1f );
				swarm.Add( rat );
			}
		}
	}

	private DeadlockStatusSpec Nibble
	{
		get
		{
			// ArmorReductionPerBite is a cut per bite: the status is one, so it carries a bite from each attached rat.
			var bite = MathF.Abs( Property( "ArmorReductionPerBite" ) );
			var rats = Math.Max( 1, Property( "RatsAttached", 2f ) );
			return new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = EnemyModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "DebuffDuration", 4f ),
				DamagePerSecond = Scaled( "DamagePerBite", Property( "DamagePerBite" ) ) *
					Math.Max( 1, Property( "RatsAttached", 2f ) ) / MathF.Max( Property( "BiteInterval", 1f ), 0.05f ),
				TickInterval = MathF.Max( Property( "BiteInterval", 1f ), 0.05f ),
				DamageTakenPercent = bite > 0f ? bite * rats : 0f,
				Particle = EnemyModifier?.GetStringProperty( "m_RatParticle" ),
			};
		}
	}

	public override void End() => swarm.Clear();

	private KVObject EnemyModifier => Slot.Data?.GetSubCollection( "m_EnemyModifier" );
}

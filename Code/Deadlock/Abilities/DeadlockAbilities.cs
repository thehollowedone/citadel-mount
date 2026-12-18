using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Runs a hero's castable abilities: the game's four signature slots from scripts/heroes.vdata's
/// m_mapBoundAbilities, with the casts the first batch implements and the rest staying inert, exactly as they were
/// before. A cast either finishes at once (an area of damage, a road) or runs for a while (a charge, a projectile,
/// a channel); <see cref="DeadlockHero"/> ticks its cast from <see cref="DeadlockHero.Simulate"/> and hands its
/// movement over while a cast claims it.
/// </summary>
public sealed class DeadlockAbilities
{
	private readonly DeadlockHero hero;
	private readonly List<DeadlockAbility> running = [];
	private DeadlockAbility movement;

	public DeadlockAbilities( DeadlockHero hero ) => this.hero = hero;

	/// <summary>Speed the running casts add to the hero's run while they last (an ice path underfoot).</summary>
	public float MoveSpeedBonus { get; private set; }

	public float SprintSpeedBonus { get; private set; }

	/// <summary>Whether a running cast owns the hero's movement this update.</summary>
	public bool ClaimsMovement => movement is not null;

	/// <summary>
	/// Starts a cast of <paramref name="slot"/> at the aimed point. False (no cast for this ability class, the
	/// game's own data refusing it, or one already owning the movement) leaves the slot untouched.
	/// </summary>
	public bool Cast( DeadlockHeroData.Slot slot, SceneTraceResult aim )
	{
		if ( hero.Data is null || slot is null || movement is not null || hero.KnockedOut ) return false;
		var ability = Create( slot );
		if ( ability is null || !ability.Cast( aim ) ) return false;
		DeadlockMapAudio.PlayEvent( slot.CastSound, hero.WorldPosition + Vector3.Up * 48 );

		if ( ability.ClaimsMovement )
			movement = ability;
		else
			running.Add( ability );
		return true;
	}

	/// <summary>Runs every cast for one update, after the hero's own actions and before its move.</summary>
	public void Tick( float dt )
	{
		for ( var i = running.Count - 1; i >= 0; i-- )
		{
			var ability = running[i];
			ability.Tick( dt );
			if ( ability.Finished )
			{
				ability.End();
				running.RemoveAt( i );
			}
		}

		if ( movement is not null )
		{
			// A cast that is done driving the hero (the flame dash's dash is over, its fire still burning) hands
			// movement back and burns on as a running cast.
			if ( !movement.Finished && !movement.ClaimsMovement )
			{
				running.Add( movement );
				movement = null;
			}
			else
			{
				movement.Tick( dt );
				if ( movement.Finished )
				{
					movement.End();
					movement = null;
				}
			}
		}

		MoveSpeedBonus = 0f;
		SprintSpeedBonus = 0f;
		if ( movement is not null )
		{
			MoveSpeedBonus += movement.MoveSpeedBonus;
			SprintSpeedBonus += movement.SprintSpeedBonus;
		}
		foreach ( var ability in running )
		{
			MoveSpeedBonus += ability.MoveSpeedBonus;
			SprintSpeedBonus += ability.SprintSpeedBonus;
		}
	}

	/// <summary>Moves the hero for one update, when a cast claims the movement.</summary>
	public void Move( float dt ) => movement?.Move( dt );

	/// <summary>Stops every cast, keeping whatever they already played out (on knockouts and hero switches).</summary>
	public void Clear()
	{
		foreach ( var ability in running )
			ability.End();
		running.Clear();
		movement?.End();
		movement = null;
		MoveSpeedBonus = SprintSpeedBonus = 0f;
	}

	// The implemented casts, by the ability class the game's VData names. A class without one here stays
	// inert: no cast, no cooldown, exactly as the slots were before.
	private DeadlockAbility Create( DeadlockHeroData.Slot slot ) => slot.Kind switch
	{
		"citadel_ability_bull_charge" => new DeadlockAbilityCharge( hero, slot ),
		"citadel_ability_bull_leap" => new DeadlockAbilityLeap( hero, slot ),
		"citadel_ability_bull_heal" => new DeadlockAbilitySacrifice( hero, slot ),
		"ability_icepath" => new DeadlockAbilityIcePath( hero, slot ),
		"ability_ice_grenade" => new DeadlockAbilityGrenade( hero, slot ),
		"ability_icebeam" => new DeadlockAbilityIceBeam( hero, slot ),
		"ability_ice_dome" => new DeadlockAbilityIceDome( hero, slot ),
		"citadel_ability_lightning_ball" => new DeadlockAbilityBallLightning( hero, slot ),
		"citadel_ability_storm_cloud" => new DeadlockAbilityStormCloud( hero, slot ),
		"citadel_ability_sticky_bomb" => new DeadlockAbilityStickyBomb( hero, slot ),
		"citadel_ability_bebop_laser_beam" => new DeadlockAbilityLaserBeam( hero, slot ),
		"ability_sleep_dagger" => new DeadlockAbilitySleepDagger( hero, slot ),
		"ability_flame_dash" => new DeadlockAbilityFlameDash( hero, slot ),
		"ability_fire_bomb" => new DeadlockAbilityFireBomb( hero, slot ),
		"ability_warden_crowd_control" => new DeadlockAbilityCrowdControl( hero, slot ),
		"citadel_ability_lash_down_strike" => new DeadlockAbilityDownStrike( hero, slot ),
		"ability_lash_flog" => new DeadlockAbilityFlog( hero, slot ),
		"citadel_ability_fissure_wall" => new DeadlockAbilityFissureWall( hero, slot ),
		"citadel_ability_mobile_resupply" => new DeadlockAbilityResupply( hero, slot ),
		"citadel_ability_static_charge" => new DeadlockAbilityStaticCharge( hero, slot ),
		"ability_warden_riot_protocol" => new DeadlockAbilityRiotProtocol( hero, slot ),
		_ => null,
	};
}

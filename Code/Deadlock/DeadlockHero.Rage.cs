using System;

namespace Deadlock;

/// <summary>
/// Silver's rage, the pool the Lycan Curse fills (ability_werewolf_transformation) instead of the hero bar: the
/// hero states EResourceType_None, so nothing scopes a pool to it in scripts/heroes.vdata, and the ultimate's own
/// entry carries every number about one. It fills from the damage the hero's bullets deal (RagePerDamage 0.255 a
/// point) and from the clock (RagePercentagePerSecondInCombat 1, RagePercentagePerSecondOutOfCombat -3, both
/// percent of the top), and a cast of the curse spends the whole of it.
/// <para>
/// LowHealthFraction 30 and LowHealthRageBonus 40 have to be read as one rule: a hero under a third of its health
/// gains 40 percent more. The entry names no reader for either and no other key pairs health with a gain.
/// </para>
/// </summary>
public sealed partial class DeadlockHero
{
	// What the rage entry states, resolved once per hero data and rank: the top MaxRage is a level-boon scale.
	private sealed record WerewolfRage( float Max, float PerDamage, float InCombatPercent, float OutOfCombatPercent,
		float LowHealthFraction, float LowHealthBonus );

	/// <summary>What the bar holds now, in points, from zero to <see cref="MaxRage"/>.</summary>
	[Sync( SyncFlags.FromHost )] public float Rage { get; private set; }

	/// <summary>The bar's top, in points. Zero for a hero whose ultimate states no MaxRage.</summary>
	public float MaxRage => MeterRules()?.Max ?? 0f;

	/// <summary>How full the bar is, 0 to 1.</summary>
	public float RageFraction => MaxRage > 0f ? Math.Clamp( Rage / MaxRage, 0f, 1f ) : 0f;

	/// <summary>Whether the bar is full: what readies the Lycan Curse's cast.</summary>
	public bool RageFull => MaxRage > 0f && Rage >= MaxRage - .001f;

	/// <summary>Seconds a landed bullet has bought the curse while it runs; a cast takes them on its own update.</summary>
	private float rageCarry;

	/// <summary>Whether the curse is running: a bullet's event reaches the passive, not the cast it bought time for.</summary>
	internal bool CurseRunning { get; set; }

	private WerewolfRage werewolfRage;
	private DeadlockHeroData rageOwner;
	private int rageRanks;

	private WerewolfRage MeterRules()
	{
		if ( rageOwner == Data && rageRanks == SlotRanks ) return werewolfRage;
		rageOwner = Data;
		rageRanks = SlotRanks;
		werewolfRage = Data is null ? null : ReadWerewolfRage( Data );
		return werewolfRage;
	}

	// The slot that states MaxRage, at the rank it is trained to: only scripted abilities exist for Silver, so the
	// search is the whole scoping, and MaxRage carries the entry's level-boon scale (9.4 a point) as BonusHealth
	// does, so the bar grows with spirit while RagePerDamage stays flat.
	private WerewolfRage ReadWerewolfRage( DeadlockHeroData data )
	{
		if ( data.Signatures is not { } signatures ) return null;

		for ( var i = 0; i < signatures.Count; i++ )
		{
			if ( signatures[i] is not { Data: { } ability } slot ) continue;
			if ( ability.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( "MaxRage" ) is null ) continue;

			var rank = SignatureLevel( i );
			var at = slot.At( rank );
			var max = at.Upgraded( "MaxRage", DeadlockHeroData.AbilityProperty( ability, "MaxRage", 0f ), rank ) +
				TechPower * at.UpgradedScale( "MaxRage", DeadlockHeroData.StatScale( ability, "MaxRage" ), rank );

			return new WerewolfRage( max,
				DeadlockHeroData.AbilityProperty( ability, "RagePerDamage", 0f ),
				DeadlockHeroData.AbilityProperty( ability, "RagePercentagePerSecondInCombat", 0f ),
				DeadlockHeroData.AbilityProperty( ability, "RagePercentagePerSecondOutOfCombat", 0f ),
				DeadlockHeroData.AbilityProperty( ability, "LowHealthFraction", 0f ),
				DeadlockHeroData.AbilityProperty( ability, "LowHealthRageBonus", 0f ) );
		}

		return null;
	}

	/// <summary>Damage the hero's bullets dealt, paid into the bar at the entry's own RagePerDamage.</summary>
	internal void PayRage( float damage )
	{
		if ( !Networking.IsHost || !Active || !float.IsFinite( damage ) || damage <= 0f ) return;
		if ( MeterRules() is not { Max: > 0f } rules ) return;

		var gain = damage * MathF.Max( 0f, rules.PerDamage );
		if ( rules.LowHealthFraction > 0f && MaxHealth > 0f && Health < MaxHealth * rules.LowHealthFraction * .01f )
			gain *= 1f + MathF.Max( 0f, rules.LowHealthBonus ) * .01f;

		Rage = Math.Clamp( Rage + gain, 0f, rules.Max );
	}

	/// <summary>The entry's two clocks: a percent a second while in combat and a signed one while out of it.</summary>
	internal void TickRage( float dt )
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || !float.IsFinite( dt ) ) return;
		if ( MeterRules() is not { Max: > 0f } rules ) return;

		var percent = IsOutOfCombat ? rules.OutOfCombatPercent : rules.InCombatPercent;
		if ( percent == 0f ) return;
		Rage = Math.Clamp( Rage + rules.Max * percent * .01f * dt, 0f, rules.Max );
	}

	/// <summary>
	/// Takes the whole bar for a cast, the way Shiv's execute takes the whole of his: the curse sets
	/// AbilityResourceCost 0, so a full bar is the price and the readiness both. True for a hero with no rage at all.
	/// </summary>
	internal bool SpendRage()
	{
		if ( MeterRules() is not { Max: > 0f } ) return true;
		if ( !RageFull ) return false;
		if ( Networking.IsHost ) Rage = 0f;
		return true;
	}

	/// <summary>Holds transformed time a landed bullet has bought until the running curse takes it.</summary>
	internal void AddRageCarry( float seconds )
	{
		if ( Networking.IsHost && float.IsFinite( seconds ) && seconds > 0f )
			rageCarry += seconds;
	}

	/// <summary>Takes what has been held, leaving nothing behind: the curse adds it to its own clock.</summary>
	internal float TakeRageCarry()
	{
		var seconds = rageCarry;
		rageCarry = 0f;
		return seconds;
	}

	/// <summary>Empties the bar on a hero load and on a respawn: the rage a death was carrying does not survive it.</summary>
	internal void ResetRage()
	{
		if ( !Networking.IsHost ) return;
		Rage = 0f;
		rageCarry = 0f;
	}
}

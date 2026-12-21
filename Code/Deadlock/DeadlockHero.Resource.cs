using System;

namespace Deadlock;

/// <summary>
/// The hero's own ability resource, the game's EResourceType_* in scripts/heroes.vdata
/// (<c>m_eAbilityResourceType</c>): Shiv's Rage, Deadpack's Heat, the Artist's Ink and the Nurse's Blood. One pool
/// serves every hero, host-authoritative and synced like health; the kind only says which rules the hero's own
/// ability entries name. Drifter and the Artist carry a type with no rules behind it - Drifter's abilities build no
/// rage, the Artist's ink is her Living Ink charges - so their pool stays empty.
/// <para>
/// Rage and Heat read their numbers off the abilities that carry them, not off a table here: Shiv's Killing Blow
/// names what a point of weapon damage (<c>RagePerWeaponDamage</c>), a point of spirit damage
/// (<c>RagePerSpiritDamage</c>) and a melee strike (<c>RagePerLightMelee</c>, <c>RagePerHeavyMelee</c>) pay, the
/// 0.25 a second the bar loses (<c>RageDrainRate</c>) once 12 seconds have passed with no damage dealt
/// (<c>RageDrainDelayDuration</c>), and the whole bar an execute refills (<c>BonusAbilityResource</c>). Deadpack's
/// Chimera Mk1 names the heat its jetpack builds (<c>HeatGainRate</c>, <c>HeatGainRateVTOL</c>,
/// <c>HeatGainLaunch</c>, <c>HeatGainAirDash</c>), the heat each shot of its weapon adds (<c>HeatGain</c> on the
/// primary), the heat the ground vents (<c>HeatDrainRate</c>), and where the warning sounds
/// (<c>m_flHeatWarningFraction</c>). The Nurse's Healing Needles names what a landed hit pays toward the charge a
/// cast spends (<c>ChargePercentPerBulletHit</c>, <c>ChargePercentPerHeadshot</c>,
/// <c>ChargePercentPerAbilityHit</c>, <c>ChargePercentPerLightMelee</c>, <c>ChargePercentPerHeavyMelee</c>), the
/// share a non-player target pays (<c>NonHeroChargeScalePercent</c>), the charge each leech stack the Nurse
/// carries pays a second (<c>ChargePercentPerSecondPerLeech</c>), and the floor between charge-paying hits
/// (<c>ChargeHitCooldown</c>).
/// </para>
/// <para>
/// The two pools whose maximum no field carries are fixed by the data around them. Rage is ten points: the
/// ultimate's <c>BonusAbilityResource</c> 10 is what an execute pays, and it is the whole bar. Blood is a hundred
/// percent, one full charge of Healing Needles, and the per-hit shares are percentages of it.
/// </para>
/// <para>
/// Rules the mount has no event for, and what stands in for them:
/// <list type="bullet">
/// <item>Rage is paid per point of damage, while the game divides that constant by the shooter's bullet damage so
/// a shot pays the same whatever the weapon's damage stat says. The mount has no per-shot damage ratio to divide
/// by, so a damage item here builds rage faster than the game's.</item>
/// <item>An ability that resolves its own hit instead of through <see cref="DeadlockAbility"/>'s cone, line and
/// area helpers pays no spirit damage toward Rage and no ability hit toward Blood.</item>
/// <item>Deadpack's VTOL gate (<c>HeatGainRateVTOL</c>, the faster build) has no hover mode here: the mount's
/// jetpack always flies forward, so the plain <c>HeatGainRate</c> is what builds.</item>
/// <item>The Nurse's unused syringes are meant to come back as a partial charge when the healing clip is put
/// away early; the weapon swap keeps no needle count, so a cast spends the bar whole.</item>
/// </list>
/// </para>
/// </summary>
public sealed partial class DeadlockHero
{
	/// <summary>The game's EResourceType_*, as the hero's VData states it.</summary>
	public enum ResourceKind
	{
		None,
		Rage,
		Heat,
		Ink,
		Blood,
	}

	/// <summary>Rage's pool, in points. No field carries it: the ultimate's BonusAbilityResource is the whole bar.</summary>
	private const float RageMax = 10f;

	/// <summary>Blood's pool: one charge of Healing Needles, in percent. The ability's shares are percentages of it.</summary>
	private const float BloodMax = 100f;

	// Shiv's rage: what damage and melee pay, the multiplier the full bar stands for, and the clock that takes it back.
	private sealed record RageRules( float PerWeaponDamage, float PerSpiritDamage, float PerLightMelee,
		float PerHeavyMelee, float FullBonus, float DrainRate, float DrainDelay );

	// Deadpack's heat: what the jetpack and the gun build, what the ground vents, where the warning sits, and the
	// three events the pack names for the top of the bar.
	private sealed record HeatRules( float Max, float BuildRate, float BuildRateVtol, float PerLaunch, float PerAirDash,
		float PerShot, float VentRate, float Warning, float Hang, string WarningSound, string MaxSound, string MaxLoop );

	// The Nurse's blood: what a landed hit pays toward the charge, what a non-player target is worth, and what
	// each leech stack pays on the clock.
	private sealed record BloodRules( float PerBullet, float PerHeadshot, float PerAbility, float PerLightMelee,
		float PerHeavyMelee, float NpcScale, float HitCooldown, float PerSecondPerLeech );

	private sealed record ResourceRules( ResourceKind Kind, RageRules Rage, HeatRules Heat, BloodRules Blood )
	{
		public float Max => Kind switch
		{
			ResourceKind.Rage => Rage is null ? 0f : RageMax,
			ResourceKind.Heat => Heat?.Max ?? 0f,
			ResourceKind.Blood => Blood is null ? 0f : BloodMax,
			_ => 0f,
		};

		public float Start => Kind == ResourceKind.Blood && Blood is not null ? BloodMax : 0f;
	}

	/// <summary>
	/// What the pool holds now and at most, for the HUD's own bar. Both are zero for a hero whose resource has nothing
	/// to build - the Drifter's Rage, the Artist's Ink - so there is nothing to draw.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float ResourceValue { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ResourceMax { get; private set; }

	/// <summary>
	/// Whether the pool has topped out and will not run until it has emptied: Deadpack's jetpack overheated.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool ResourceLocked { get; private set; }

	/// <summary>The pool's kind, from the hero's VData.</summary>
	public ResourceKind ResourceType => Rules?.Kind ?? ResourceKind.None;

	/// <summary>How much of the pool is full, 0 to 1: the HUD's bar.</summary>
	public float ResourceFraction => ResourceMax > 0f ? Math.Clamp( ResourceValue / ResourceMax, 0f, 1f ) : 0f;

	/// <summary>
	/// Whether the pool is full. For Shiv that is the game's enraged state: the damage his ultimate's passive pays
	/// and the extra properties his other abilities open.
	/// </summary>
	public bool ResourceFull => ResourceMax > 0f && ResourceValue >= ResourceMax - .001f;

	/// <summary>
	/// The share every hit the hero lands is multiplied by while the pool is full: Shiv's FullRageDamageBonus
	/// (<c>BuffDamage</c> on the ultimate, at the rank it is trained to). Weapon shots and the ability hits that go
	/// through <see cref="DeadlockAbility"/>'s cone, line and area helpers carry it; one that resolves its own hit does not.
	/// </summary>
	internal float ResourceDamageScale => ResourceFull && Rules?.Rage is { } rage ? 1f + rage.FullBonus * .01f : 1f;

	private float resourceClock;
	private float bloodClock;

	// The heat bar's own audio: the warning it has already sounded, and the loop a topped-out pack holds.
	private bool heatWarned;
	private DeadlockSoundVoice heatLoop;

	// Between the ultimate's overheat and its forced dive: the delay the game runs (OverheatStunDelayDuration,
	// 2.5) before the pack takes the hero down. Negative while the pack is not sharing a full bar.
	private float overheatHang = -1f;

	private ResourceRules rules;
	private DeadlockHeroData rulesOwner;
	private int rulesRanks;

	private ResourceRules Rules
	{
		get
		{
			if ( rulesOwner == Data && rulesRanks == SlotRanks ) return rules;
			rulesOwner = Data;
			rulesRanks = SlotRanks;
			rules = Data is null ? null : ReadRules( Data );
			return rules;
		}
	}

	/// <summary>
	/// Refills or empties the pool to the hero's own starting amount. A hero switch and a respawn both come through
	/// here: death clears the bar a hero was carrying.
	/// </summary>
	private void ResetResource()
	{
		if ( !Networking.IsHost ) return;
		var rules = Rules;
		ResourceMax = rules?.Max ?? 0f;
		ResourceValue = rules?.Start ?? 0f;
		ResourceLocked = false;
		resourceClock = 0f;
		bloodClock = 0f;
		overheatHang = -1f;
		heatWarned = false;
		heatLoop?.Stop();
		heatLoop = null;
	}

	/// <summary>Fills the pool, the whole bar at once.</summary>
	internal void FillResource()
	{
		if ( ResourceMax <= 0f ) return;
		AddResource( ResourceMax - ResourceValue );
	}

	/// <summary>
	/// Adds to the pool, held between empty and full. A heat pool that reaches its top locks out: the jetpack
	/// overheated and stays shut until the bar has vented to nothing.
	/// </summary>
	internal void AddResource( float amount )
	{
		if ( !Networking.IsHost || !Active || ResourceMax <= 0f || !float.IsFinite( amount ) || amount == 0f ) return;
		ResourceValue = Math.Clamp( ResourceValue + amount, 0f, ResourceMax );
		// Rage's drain delay counts from the last damage dealt, so every gain restarts it.
		if ( Rules?.Kind == ResourceKind.Rage ) resourceClock = 0f;
		if ( Rules?.Kind != ResourceKind.Heat || ResourceValue < ResourceMax || ResourceLocked ) return;
		ResourceLocked = true;
		overheatHang = Rules.Heat?.Hang ?? 0f;
		DeadlockMapAudio.PlayEvent( Rules.Heat?.MaxSound, GameObject, WorldPosition );
		heatLoop?.Stop();
		heatLoop = DeadlockMapAudio.PlayEventLoop( Rules.Heat?.MaxLoop, GameObject, WorldPosition );
	}

	/// <summary>
	/// The damage the hero dealt, at its own tags: Rage is paid on damage to players only (the ultimate's
	/// NonPlayerRageScale is 0), at one constant for weapon damage and another for spirit.
	/// </summary>
	internal void NotifyDamageDealt( GameObject target, float damage, bool spirit )
	{
		if ( Rules?.Rage is not { } rage || damage <= 0f || target is not { } victim || !victim.IsValid() ) return;
		if ( victim.GetComponentInParent<DeadlockHero>() is null ) return;
		AddResource( damage * (spirit ? rage.PerSpiritDamage : rage.PerWeaponDamage) );
	}

	/// <summary>
	/// The hero's melee strike landed. Melee pays its own flat amounts: Rage what a light or heavy strike is worth,
	/// Blood its share of a charge.
	/// </summary>
	internal void NotifyMeleeDealt( bool heavy )
	{
		if ( Rules?.Rage is { } rage ) AddResource( heavy ? rage.PerHeavyMelee : rage.PerLightMelee );
		else if ( Rules?.Blood is { } blood ) AddBlood( heavy ? blood.PerHeavyMelee : blood.PerLightMelee, false );
	}

	/// <summary>
	/// One of the hero's own bullets connected. Blood pays its share of a charge, more on a headshot, less against a
	/// non-player body.
	/// </summary>
	internal void NotifyBulletHit( GameObject target, bool headshot )
	{
		if ( Rules?.Blood is not { } blood || target is not { } victim || !victim.IsValid() ) return;
		AddBlood( headshot ? blood.PerHeadshot : blood.PerBullet, victim.GetComponentInParent<DeadlockHero>() is not null );
	}

	/// <summary>
	/// One of the hero's abilities connected: Rage pays the spirit constant for what it dealt, and Blood its own
	/// share of a charge, whatever the hit dealt.
	/// </summary>
	internal void NotifyAbilityHit( GameObject target, float damage )
	{
		NotifyDamageDealt( target, damage, spirit: true );
		if ( Rules?.Blood is not { } blood || target is not { } victim || !victim.IsValid() || blood.PerAbility <= 0f ) return;
		AddBlood( blood.PerAbility, victim.GetComponentInParent<DeadlockHero>() is not null );
	}

	// Blood's shares are one hit's worth of the charge, taken no more often than ChargeHitCooldown, and a
	// non-player body is worth NonHeroChargeScalePercent of a player's.
	private void AddBlood( float share, bool player )
	{
		if ( Rules?.Blood is not { } blood || share <= 0f ) return;
		if ( Time.Now < bloodClock ) return;
		bloodClock = Time.Now + Math.Max( 0f, blood.HitCooldown );
		AddResource( share * (player ? 1f : Math.Clamp( blood.NpcScale, 0f, 100f ) * .01f) );
	}

	/// <summary>One shot of the hero's own weapon left the barrel: Deadpack's gun adds its own heat a shot.</summary>
	internal void NotifyWeaponShot() => AddResource( Rules?.Heat?.PerShot ?? 0f );

	/// <summary>
	/// What casting the slot takes from the pool: the ability's own AbilityResourceCost, or the whole pool for an
	/// ability whose charges are built from it (m_mapAbilityProperties' AbilityChargesConditionally - the Nurse's
	/// Healing Needles, where one charge is the full bar).
	/// </summary>
	internal float ResourceCostOf( DeadlockHeroData.Slot slot )
	{
		if ( slot?.Data is null || Rules is null || ResourceMax <= 0f ) return 0f;
		var cost = DeadlockHeroData.AbilityProperty( slot.Data, "AbilityResourceCost", 0f );
		if ( cost > 0f ) return cost;
		return slot.Data.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( "AbilityChargesConditionally" ) is null
			? 0f : ResourceMax;
	}

	/// <summary>Whether the hero can pay for the cast. A cast the pool cannot cover is refused, its cooldown untouched.</summary>
	internal bool ResourceAllows( DeadlockHeroData.Slot slot )
	{
		var cost = ResourceCostOf( slot );
		return cost <= 0f || ResourceValue >= cost - .001f;
	}

	/// <summary>Spends what the slot costs, once its cast has been accepted.</summary>
	internal void SpendResourceFor( DeadlockHeroData.Slot slot )
	{
		var cost = ResourceCostOf( slot );
		if ( !Networking.IsHost || cost <= 0f || ResourceMax <= 0f ) return;
		ResourceValue = Math.Clamp( ResourceValue - cost, 0f, ResourceMax );
	}

	/// <summary>
	/// Advances the pool: Rage lapses once its drain delay has run, Heat vents on the ground or a zipline and takes
	/// the jetpack's lockout with it, and Blood builds from the leech stacks the hero carries.
	/// </summary>
	private void TickResource( float dt )
	{
		if ( !Networking.IsHost || !Active || Scene.IsEditor || ResourceMax <= 0f || !float.IsFinite( dt ) ) return;

		if ( Rules?.Rage is { } rage )
		{
			resourceClock += dt;
			if ( resourceClock < rage.DrainDelay || ResourceValue <= 0f ) return;
			ResourceValue = MathF.Max( 0f, ResourceValue - MathF.Max( 0f, rage.DrainRate ) * dt );
			return;
		}

		if ( Rules?.Blood is { } blood )
		{
			var stacks = DeadlockLeechStacks.Count( this );
			if ( stacks > 0 && blood.PerSecondPerLeech > 0f )
				AddResource( blood.PerSecondPerLeech * stacks * dt );
			return;
		}

		if ( Rules?.Heat is not { } heat )
			return;

		// Heat vents only with the hero's feet under it, the game's cooling down.
		var venting = MoveState == HeroMoveState.ZipLine || (Controller.IsValid() && Controller.IsOnGround);
		if ( venting && ResourceValue > 0f )
			ResourceValue = MathF.Max( 0f, ResourceValue + MathF.Min( 0f, heat.VentRate ) * dt );

		// The warning sounds once on the way up and again only after the bar has fallen back under the mark.
		if ( !HeatWarning )
			heatWarned = false;
		else if ( !heatWarned )
		{
			heatWarned = true;
			DeadlockMapAudio.PlayEvent( heat.WarningSound, GameObject, WorldPosition );
		}

		if ( ResourceValue > 0f || !ResourceLocked ) return;
		// Cooled to nothing: the pack may be used again.
		ResourceLocked = false;
		overheatHang = -1f;
		heatLoop?.Stop();
		heatLoop = null;
	}

	/// <summary>
	/// Whether the jetpack may run: the pack is either not overheated or has cooled. Deadpack's Chimera Mk1 refuses
	/// its cast while this is false, the game's "cannot be used until it fully cools down".
	/// </summary>
	internal bool HeatUsable => !ResourceLocked;

	/// <summary>
	/// Whether the pack is past its overheat hang and must take the hero down now; the hang is spent once it says
	/// so, so the dive happens once.
	/// </summary>
	internal bool OverheatDue( float dt )
	{
		if ( !ResourceLocked || overheatHang < 0f ) return false;
		overheatHang -= dt;
		if ( overheatHang > 0f ) return false;
		overheatHang = -1f;
		return true;
	}

	/// <summary>Whether the heat is at the warning mark (m_flHeatWarningFraction), where the pack starts to beep.</summary>
	internal bool HeatWarning => Rules?.Heat is { Warning: > 0f } heat && ResourceMax > 0f && ResourceValue >= ResourceMax * heat.Warning;

	/// <summary>
	/// The hero's resource rules, read off the abilities that name them. Null for a type of none, and for a type with
	/// no rules behind it (the Drifter's Rage, the Artist's Ink).
	/// </summary>
	private ResourceRules ReadRules( DeadlockHeroData data )
	{
		var heroes = DeadlockVData.Find( "scripts/heroes.vdata" );
		if ( heroes?.Get( data.Name ) is not { } hero )
			return null;

		var kind = KindOf( hero.GetStringProperty( "m_eAbilityResourceType" ) );
		if ( kind == ResourceKind.None || hero.GetSubCollection( "m_mapBoundAbilities" ) is not { } bound )
			return null;

		var abilities = DeadlockVData.Find( "scripts/abilities.vdata" );
		KVObject Named( string slot ) => abilities?.Get( bound.GetStringProperty( slot ) );

		// Every ability the hero carries can name a rule: the ultimate pays and drains Rage, the jetpack builds
		// Heat, the gun adds a little a shot, the healing weapon pays Blood.
		KVObject[] carried =
		[
			Named( "ESlot_Signature_1" ), Named( "ESlot_Signature_2" ), Named( "ESlot_Signature_3" ),
			Named( "ESlot_Signature_4" ), Named( "ESlot_Weapon_Primary" ), Named( "ESlot_Weapon_Secondary" ),
			Named( "ESlot_Weapon_Melee" ),
		];

		// A rule's number, from the first ability that states it; null when none does.
		float? Field( string name )
		{
			foreach ( var ability in carried )
			{
				if ( ability?.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( name ) is null ) continue;
				return DeadlockHeroData.AbilityProperty( ability, name, 0f );
			}
			return null;
		}

		float Value( string name, float fallback ) => Field( name ) is { } value && float.IsFinite( value ) ? value : fallback;

		switch ( kind )
		{
			case ResourceKind.Rage:
			{
				if ( Field( "RagePerWeaponDamage" ) is null && Field( "RagePerSpiritDamage" ) is null &&
					Field( "RagePerLightMelee" ) is null && Field( "RagePerHeavyMelee" ) is null )
					return null;

				return new ResourceRules( kind, new RageRules(
					Value( "RagePerWeaponDamage", 0f ), Value( "RagePerSpiritDamage", 0f ),
					Value( "RagePerLightMelee", 0f ), Value( "RagePerHeavyMelee", 0f ),
					FullRageBonus( data ), Value( "RageDrainRate", 0f ), Value( "RageDrainDelayDuration", 0f ) ), null, null );
			}

			case ResourceKind.Heat:
			{
				if ( Field( "HeatGainRate" ) is null && Field( "HeatPct" ) is null )
					return null;

				// m_flHeatWarningFraction and the three bar sounds sit outside the property map, on the ability
				// itself; OverheatStunDelayDuration sits inside the overheat modifier's parent.
				var warning = 0f;
				var hang = 0f;
				var warningSound = "";
				var maxSound = "";
				var maxLoop = "";
				foreach ( var ability in carried )
				{
					if ( ability is null ) continue;
					if ( warning == 0f ) warning = ability.GetFloatProperty( "m_flHeatWarningFraction", 0f );
					if ( hang == 0f ) hang = DeadlockHeroData.AbilityProperty( ability, "OverheatStunDelayDuration", 0f );
					if ( warningSound.Length == 0 ) warningSound = ability.GetStringProperty( "m_strHeatWarningSound", "" ) ?? "";
					if ( maxSound.Length == 0 ) maxSound = ability.GetStringProperty( "m_strMaxHeatSound", "" ) ?? "";
					if ( maxLoop.Length == 0 ) maxLoop = ability.GetStringProperty( "m_strMaxHeatLoopingSound", "" ) ?? "";
				}

				return new ResourceRules( kind, null, new HeatRules(
					Value( "HeatPct", 100f ), Value( "HeatGainRate", 0f ), Value( "HeatGainRateVTOL", 0f ),
					Value( "HeatGainLaunch", 0f ), Value( "HeatGainAirDash", 0f ), Value( "HeatGain", 0f ),
					Value( "HeatDrainRate", 0f ), warning, hang, warningSound, maxSound, maxLoop ), null );
			}

			case ResourceKind.Blood:
			{
				if ( Field( "ChargePercentPerBulletHit" ) is null && Field( "ChargePercentPerAbilityHit" ) is null )
					return null;

				return new ResourceRules( kind, null, null, new BloodRules(
					Value( "ChargePercentPerBulletHit", 0f ), Value( "ChargePercentPerHeadshot", 0f ),
					Value( "ChargePercentPerAbilityHit", 0f ), Value( "ChargePercentPerLightMelee", 0f ),
					Value( "ChargePercentPerHeavyMelee", 0f ), Value( "NonHeroChargeScalePercent", 100f ),
					Value( "ChargeHitCooldown", 0f ), Value( "ChargePercentPerSecondPerLeech", 0f ) ) );
			}

			default:
				return null;
		}
	}

	/// <summary>
	/// The all-damage multiplier full Rage pays, off the ultimate's BuffDamage at the rank it is trained to (its second
	/// tier takes the bonus from 8 to 24).
	/// </summary>
	private float FullRageBonus( DeadlockHeroData data )
	{
		if ( data.Signatures is not { } signatures )
			return 0f;

		for ( var i = 0; i < signatures.Count; i++ )
		{
			if ( signatures[i] is not { Data: { } ability } ) continue;
			if ( ability.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( "BuffDamage" ) is null ) continue;
			var baseBonus = DeadlockHeroData.AbilityProperty( ability, "BuffDamage", 0f );
			return signatures[i].Upgraded( "BuffDamage", baseBonus, SignatureLevel( i ) );
		}
		return 0f;
	}

	private static ResourceKind KindOf( string type ) => type switch
	{
		"EResourceType_Rage" => ResourceKind.Rage,
		"EResourceType_Heat" => ResourceKind.Heat,
		"EResourceType_Ink" => ResourceKind.Ink,
		"EResourceType_Blood" => ResourceKind.Blood,
		_ => ResourceKind.None,
	};
}

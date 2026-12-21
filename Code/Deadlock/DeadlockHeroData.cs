using System;

namespace Deadlock;

/// <summary>
/// A hero's movement numbers, as Deadlock's VData has them: its starting stats in <c>scripts/heroes.vdata</c> and its
/// movement abilities (jump, dash, slide, mantle) in <c>scripts/abilities.vdata</c>. Distances and speeds the game gives
/// in meters are converted to game units; every value starts at the game's own, so a hero still moves right if a file
/// is missing.
/// </summary>
public sealed class DeadlockHeroData
{
	/// <summary>
	/// Game units in a meter (an inch per unit): VData's "meters" stats convert with it, and the animation graphs'
	/// own speeds agree (Drifter's 4.75 m/s crouch speed is the 187 units/s its crouch run blend space is built on).
	/// </summary>
	public const float UnitsPerMeter = 39.37f;

	public string Name { get; private init; }
	public int HeroId { get; private init; }

	/// <summary>
	/// A signature ability slot (the game's four castable abilities): the ability key and its class in
	/// scripts/abilities.vdata, the numbers every cast shares, the names of the cast's particles, sound events and
	/// AnimGraph action, and the ability's whole entry in <see cref="Data"/> for the numbers only its own cast reads.
	/// </summary>
	public sealed record Slot( string Key, string Kind, float Cooldown, float Range, float Duration,
		float Damage, int Charges, float ChargeInterval, string CastAction, string CastParticle,
		string ImpactParticle, string CastSound, string ImpactSound )
	{
		public KVObject Data { get; init; }

		/// <summary>
		/// How the game activates the ability (<c>m_eAbilityActivation</c>): a key press, a held button, or none at
		/// all for a passive. The slot's shape comes from its class, but whether a key casts it comes from here.
		/// </summary>
		public string Activation { get; init; } = "";

		/// <summary>
		/// Whether the game runs this ability without an input: Infernus' Afterburn, Abrams' Beefy, Holliday's
		/// Crackshot and six more. A passive has no cast to start, so no key may start one.
		/// </summary>
		public bool IsPassive => Activation is "CITADEL_ABILITY_ACTIVATION_PASSIVE";

		/// <summary>
		/// The ability's upgrade tiers (m_vecAbilityUpgrades): what buying each one changes, in the order the VData
		/// lists them. A tier's changes are all applied at once when that tier is bought.
		/// </summary>
		public IReadOnlyList<UpgradeTier> Upgrades { get; init; } = [];

		/// <summary>
		/// The ranks the ability can reach: the trained rank and one per upgrade tier. The VData's m_iMaxLevel is 1
		/// on every signature ability in this build, so the tiers are what cap it (hud_ability_icon's Tier0 to Tier3
		/// frames are the four ranks).
		/// </summary>
		public int MaxLevel => 1 + Upgrades.Count;

		/// <summary>Ability unlocks that training the slot takes (m_nAbillityUnlocksCost, spelled that way in the VData).</summary>
		public int TrainCost { get; init; } = 1;

		/// <summary>What a point of spirit adds to the cooldown, in seconds (AbilityCooldown's ETechCooldown scale).</summary>
		public float CooldownScale { get; init; }

		/// <summary>What a point of spirit adds to the charge interval, in seconds (AbilityCooldownBetweenCharge's scale).</summary>
		public float ChargeScale { get; init; }

		/// <summary>Whether this is the hero's ultimate, which trains only at the level that pays the last unlock.</summary>
		public bool Ultimate { get; init; }

		/// <summary>
		/// The ability points buying the tier that reaches <paramref name="rank"/> takes: 1, 2 and 5. No VData field
		/// carries them; they are the game's constant, and the three sum to 8, which is exactly what the level
		/// curve's 32 ability points buy for all four abilities.
		/// </summary>
		public static int RankCost( int rank ) => rank switch { 2 => 1, 3 => 2, 4 => 5, _ => 0 };

		/// <summary>
		/// The slot at a rank: the purchased tiers folded into the numbers a cast reads off it. Rank one, an
		/// untrained slot and a slot with no tiers all come back as the VData has the ability.
		/// </summary>
		public Slot At( int rank )
		{
			if ( Upgrades.Count == 0 || rank <= 1 )
				return this;

			return this with
			{
				Cooldown = Upgraded( "AbilityCooldown", Cooldown, rank ),
				Range = Upgraded( "AbilityCastRange", Range, rank ),
				Duration = Upgraded( "AbilityDuration", Duration, rank ),
				Damage = Upgraded( "Damage", Damage, rank ),
				Charges = Math.Max( 1, (int)MathF.Round( Upgraded( "AbilityCharges", Charges, rank ) ) ),
				ChargeInterval = Upgraded( "AbilityCooldownBetweenCharge", ChargeInterval, rank ),
			};
		}

		/// <summary>A property at a rank: the VData's value with the tiers up to it added and multiplied on.</summary>
		public float Upgraded( string property, float value, int rank )
		{
			var tiers = Math.Clamp( rank - 1, 0, Upgrades.Count );
			for ( var i = 0; i < tiers; i++ )
				foreach ( var upgrade in Upgrades[i].Upgrades )
				{
					if ( upgrade.Property != property ) continue;
					value = upgrade.Change switch
					{
						UpgradeChange.AddValue => value + upgrade.Bonus,
						UpgradeChange.AddValuePercent => value * (1 + upgrade.Bonus * .01f),
						_ => value,
					};
				}
			return value;
		}

		/// <summary>
		/// A property's spirit scale (<c>m_flStatScale</c>) at a rank: the tiers that deepen the scaling add to it
		/// or multiply it, which is how an upgrade pays more per point of spirit without changing the base.
		/// </summary>
		public float UpgradedScale( string property, float scale, int rank )
		{
			var tiers = Math.Clamp( rank - 1, 0, Upgrades.Count );
			for ( var i = 0; i < tiers; i++ )
				foreach ( var upgrade in Upgrades[i].Upgrades )
				{
					if ( upgrade.Property != property ) continue;
					scale = upgrade.Change switch
					{
						UpgradeChange.AddScale => scale + upgrade.Bonus,
						UpgradeChange.MultiplyScale => scale * upgrade.Bonus,
						_ => scale,
					};
				}
			return scale;
		}

		/// <summary>The cooldown at a rank and a spirit total: the upgraded base plus what the ETechCooldown scale makes of the spirit.</summary>
		public float CooldownAt( int rank, float spirit )
			=> MathF.Max( 0f, Upgraded( "AbilityCooldown", Cooldown, rank ) + spirit * UpgradedScale( "AbilityCooldown", CooldownScale, rank ) );

		/// <summary>The gap between charges at a rank and a spirit total, the same way.</summary>
		public float ChargeIntervalAt( int rank, float spirit )
			=> MathF.Max( 0f, Upgraded( "AbilityCooldownBetweenCharge", ChargeInterval, rank ) + spirit * UpgradedScale( "AbilityCooldownBetweenCharge", ChargeScale, rank ) );
	}

	public sealed record PrimaryAction( string Key, float Interval, int Capacity, float Range, float BaseDamage,
		int Count, float FalloffStart, float FalloffEnd, float EndScale, string Flash )
	{
		/// <summary>
		/// What one surface gets when a bullet lands on it (an entry of the weapon's m_mapImpactEffects): its own
		/// particle, sound and decal group, each left out where the surface only names the others.
		/// </summary>
		public sealed record ImpactEffect( string Particle, string Sound, string Decal );
		/// <summary>
		/// Damage per bullet with the hero's levels on it. One boon adds MODIFIER_VALUE_BASE_BULLET_DAMAGE_FROM_LEVEL,
		/// a flat gain per bullet, so a level-one hero fires the weapon exactly as the VData has it.
		/// </summary>
		public float Damage { get; internal set; }

		/// <summary>Puts the weapon at a boon count: the VData's damage plus what the levels have paid.</summary>
		internal void ApplyBoonDamage( int boons, float perBoon ) =>
			Damage = BaseDamage + Math.Max( 0, boons ) * Math.Max( 0, perBoon );

		// Missing defaults keep the hero firing the way it did before these were read: the old flat reload,
		// a straight falloff, one pellet ray, no cone, no slow, no zoom, no camera punch.
		public float ReloadDuration { get; init; } = 1.5f;

		/// <summary>How fast the hero may move while reloading (m_flReloadMoveSpeed, a speed cap; 10000 is the game's own "no cap").</summary>
		public float ReloadMoveSpeed { get; init; } = 10000f;

		/// <summary>
		/// The cone a pellet strays inside, in degrees (m_Spread, which CCitadelWeaponInfo calls its base spread).
		/// m_StandingSpread, the standing/moving/aiming penalty matrix beside it in the VData, has no member on
		/// CCitadelWeaponInfo, so the game never reads it: m_Spread is the base cone.
		/// </summary>
		public float Spread { get; init; }

		/// <summary>Each pellet's fixed offset from the aim, in degrees (m_vecScatterOffsets, one entry per pellet).</summary>
		public IReadOnlyList<Vector2> ScatterOffsets { get; init; } = [];

		/// <summary>Shots one trigger pull fires, spaced by <see cref="IntraBurst"/> (m_iBurstShotCount, m_flIntraBurstCycleTime).</summary>
		public int BurstCount { get; init; } = 1;
		public float IntraBurst { get; init; }

		/// <summary>How much the cone widens per shot and how fast it narrows again (m_flShootSpreadPenaltyPerShot, m_flShootSpreadPenaltyDecay).</summary>
		public float SpreadPenaltyPerShot { get; init; }
		public float SpreadPenaltyDecay { get; init; }

		/// <summary>
		/// How long the weapon stays quiet after a shot before the cone narrows again
		/// (m_flShootSpreadPenaltyDecayDelay, where -1 is the game's own "use m_flCycleTime").
		/// </summary>
		public float SpreadPenaltyDecayDelay { get; init; }

		/// <summary>
		/// What a shot adds while aiming down sights instead of <see cref="SpreadPenaltyPerShot"/>
		/// (m_AimingShootSpreadPenalty, which the game keeps as an interval; its upper bound is the penalty).
		/// </summary>
		public float AimSpreadPenalty { get; init; }

		/// <summary>Whether the first shot of a pull ignores the cone (m_bFirstShotPerfectAccuracy).</summary>
		public bool FirstShotPerfect { get; init; }

		/// <summary>Whether a shot's first pellet takes the cone, or keeps the weapon's own scatter (m_bApplySpreadToFirstPellet).</summary>
		public bool SpreadOnFirstPellet { get; init; }

		/// <summary>Whether the cone walks the weapon's fixed spiral instead of sampling freely (m_bUsesSpreadPattern).</summary>
		public bool SpreadPattern { get; init; }

		/// <summary>How much of its speed a hero keeps while holding primary fire (m_flShootMoveSpeedPercent).</summary>
		public float ShootMoveSpeedPercent { get; init; } = 1f;

		/// <summary>Whether the weapon aims down sights, and to what field of view (m_bCanZoom, m_flZoomFOV).</summary>
		public bool CanZoom { get; init; }
		public float ZoomFov { get; init; } = 35f;

		/// <summary>
		/// How long the FOV takes to fall to <see cref="ZoomFov"/> and to come back
		/// (m_flIronSightsTime, which most weapons leave out, and the ability's own
		/// m_cameraSequenceZoom/m_cameraSequenceUnZoom lerp durations of 0.1 and 0.12).
		/// </summary>
		public float ZoomInTime { get; init; } = .1f;
		public float ZoomOutTime { get; init; } = .12f;

		/// <summary>The cues a weapon's own zoom makes as it goes in and comes back out (m_strZoomInSound, m_strZoomOutSound).</summary>
		public string ZoomInSound { get; init; }
		public string ZoomOutSound { get; init; }

		/// <summary>How much of its speed the hero keeps while looking down the weapon's sights (m_flZoomMoveSpeedPercent).</summary>
		public float ZoomMoveSpeedPercent { get; init; } = 1f;

		/// <summary>
		/// How much of each scatter offset's yaw the weapon keeps (m_flScatterYawScale): a shotgun whose pattern is
		/// a vertical line states zero, a weapon that spreads wide states more than one.
		/// </summary>
		public float ScatterYawScale { get; init; } = 1f;

		/// <summary>
		/// A weapon that winds up a heavier shot while the trigger is held: how long that takes, the round it
		/// becomes, the share of the charge it fires at, and whether it waits for the trigger to come back up
		/// (m_bChargesUp, m_flChargeUpTime, m_flChargedBulletDamage, m_flChargedBulletSpeed,
		/// m_flFireAtChargePercent, m_bChargeWaitForInputRelease).
		/// </summary>
		public bool ChargesUp { get; init; }
		public float ChargeUpTime { get; init; }
		public float ChargedDamage { get; init; }
		public float ChargedBulletSpeed { get; init; }
		public float ChargedChargePercent { get; init; } = 100f;
		public bool ChargeWaitsForRelease { get; init; }
		public string ChargedTracerParticle { get; init; }

		/// <summary>
		/// The falloff's shape: the damage scale where falloff starts (m_flDamageFalloffStartScale) and how the
		/// lerp to the end scale bends (m_flDamageFalloffBias, 0.5 straight).
		/// </summary>
		public float FalloffBias { get; init; } = 0.5f;
		public float FalloffStartScale { get; init; } = 1f;

		/// <summary>The camera's kick per shot, up and to a random side, in degrees (m_flVerticalPunch, m_flHorizontalPunch).</summary>
		public float VerticalPunch { get; init; }
		public float HorizontalPunch { get; init; }

		/// <summary>How fast the camera's kick recovers, in degrees a second (m_flRecoilRecoverySpeed).</summary>
		public float RecoilRecoverySpeed { get; init; } = 6f;

		/// <summary>How fast a bullet flies, units a second (m_flBulletSpeed); zero resolves the shot the moment it fires.</summary>
		public float BulletSpeed { get; init; }

		/// <summary>How long a bullet lasts before it fades, seconds (m_flBulletLifetime). With the speed it is the weapon's real reach.</summary>
		public float BulletLifetime { get; init; } = 2f;

		/// <summary>How wide a bullet is, units (m_flBulletRadius).</summary>
		public float BulletRadius { get; init; }

		/// <summary>How much of the world's gravity pulls a bullet down, as the game scales it (m_flBulletGravityScale).</summary>
		public float BulletGravityScale { get; init; }

		/// <summary>Whether a pull damages any one victim once, however many of its pellets find it (m_bHitOnceAcrossAllBullets).</summary>
		public bool HitOncePerTarget { get; init; }

		/// <summary>
		/// A pull's volley count when the weapon splits its shot, and the angle between neighbouring volleys in
		/// degrees (m_iSplitShotsMax, m_flSplitShotAngles): the priest's crossbow sends three across 37 degrees.
		/// </summary>
		public int SplitShots { get; init; } = 1;
		public float SplitShotAngles { get; init; }

		/// <summary>
		/// Whether every shot needs its own pull, and whether that shot lands as the trigger comes back up
		/// (m_bIsSemiAuto, which the game describes as "you have to release the key to fire again", and
		/// m_bSemiAutoFireOnRelease).
		/// </summary>
		public bool SemiAuto { get; init; }
		public bool FireOnRelease { get; init; }

		/// <summary>
		/// Head and weakpoint hits: whether the weapon crits at all, the multiplier where the crit curve starts
		/// and where it ends, the ranges it runs between, and the extra multiplier a crit on an NPC carries
		/// (m_bCanCrit, m_flCritBonusStart, m_flCritBonusEnd, m_flCritBonusStartRange, m_flCritBonusEndRange,
		/// m_flCritBonusAgainstNPCs).
		/// </summary>
		public bool CanCrit { get; init; } = true;
		public float CritStart { get; init; } = 1f;
		public float CritEnd { get; init; } = 1f;
		public float CritStartRange { get; init; }
		public float CritEndRange { get; init; }
		public float CritNpcBonus { get; init; }

		/// <summary>How a crit's multiplier stands at a distance: the weapon's curve, wider up close.</summary>
		public float CritMultiplier( float distance )
		{
			var span = CritEndRange - CritStartRange;
			var t = span > 0f ? Math.Clamp( (distance - CritStartRange) / span, 0f, 1f ) : 0f;
			return CritStart + (CritEnd - CritStart) * t;
		}

		/// <summary>
		/// A round passing within this distance of a hero whizzes past it (m_flBulletWhizDistance, the cue
		/// m_strBulletWhizSound), and the confirm the shooter's own screen gets for a hit it landed
		/// (m_strLocalPlayerBulletImpactSound).
		/// </summary>
		public string WhizSound { get; init; }
		public float WhizDistance { get; init; }
		public string LocalImpactSound { get; init; }

		/// <summary>
		/// The trail a bullet leaves from the muzzle to what it hits (m_szBulletTravelTracerParticle), and the one the
		/// shooter's own screen shows instead when the weapon names a separate one
		/// (m_szSelfBulletTravelTracerParticle).
		/// </summary>
		public string TracerParticle { get; init; }
		public string SelfTracerParticle { get; init; }

		/// <summary>What a bullet leaves on a wall or a body (m_strWeaponImpactEffect, m_strBulletImpactSound).</summary>
		public string ImpactParticle { get; init; }
		public string ImpactSound { get; init; }

		/// <summary>Each surface's own impact (m_mapImpactEffects), keyed by the surface's name.</summary>
		public IReadOnlyDictionary<string, ImpactEffect> ImpactEffects { get; init; } = NoImpactEffects;

		internal static readonly IReadOnlyDictionary<string, ImpactEffect> NoImpactEffects = new Dictionary<string, ImpactEffect>();

		/// <summary>
		/// Rounds a pull takes out of the clip (m_iAmmoConsumedPerShot). Zero is a weapon that spends nothing
		/// (the swan's own set states 0), so its clip never runs down.
		/// </summary>
		public int AmmoPerShot { get; init; } = 1;

		/// <summary>Whether the clip fills one round at a time, each taking the reload time (m_bReloadSingleBullets).</summary>
		public bool ReloadPerShell { get; init; }

		/// <summary>The pause before the first round of an empty clip's shell reload (m_flReloadSingleBulletsInitialDelay).</summary>
		public float ReloadFirstShellDelay { get; init; }

		/// <summary>Whether firing interrupts a shell reload (m_bReloadSingleBulletsAllowCancel).</summary>
		public bool ReloadCanCancel { get; init; }

		/// <summary>Whether the weapon winds up to a faster cycle while it fires, and how fast it winds up and down (m_bSpinsUp, m_flSpinIncreaseRate, m_flSpinDecayRate).</summary>
		public bool SpinsUp { get; init; }
		public float MaxSpinCycleTime { get; init; }
		public float SpinIncreaseRate { get; init; }
		public float SpinDecayRate { get; init; }

		/// <summary>
		/// The weapon's own cues, by the events its weapon infos name: every shot (m_strShootSound), the first shot of
		/// a pull (m_strFirstShotSound), and the reload taking the clip out and putting it back (m_strReloadSound,
		/// m_strReloadEndSound).
		/// </summary>
		public string ShootSound { get; init; }
		public string FirstShotSound { get; init; }
		public string ReloadSound { get; init; }
		public string ReloadEndSound { get; init; }

		/// <summary>Whether what the weapon finds on its own side is healed rather than hurt (the nurse's needles).</summary>
		public bool HealsAllies { get; init; }

		/// <summary>What one pellet heals an ally it finds, in health (the needles' HealRegen, spirit-scaled).</summary>
		public float AllyHeal { get; init; }

		/// <summary>The particle an ally's hit plays (the needles' m_HealingNeedleImpactParticle).</summary>
		public string AllyHealParticle { get; init; }
	}
	public PrimaryAction Primary { get; private init; }

	/// <summary>
	/// The hero's alternative weapon, on its own slot (ESlot_Weapon_Secondary): fired by the zoom key while it is
	/// held, with its own clip, cycle and cues. Null for a hero whose weapon set binds no second weapon.
	/// </summary>
	public PrimaryAction Secondary { get; private init; }
	public IReadOnlyList<Slot> Signatures { get; private init; } = [];

	/// <summary>
	/// The bound keys the hero names that <c>scripts/abilities.vdata</c> has no entry for, e.g.
	/// <c>signature 2 'citadel_ability_foo'</c> or <c>primary weapon 'citadel_weapon_bar'</c>. A signature with no
	/// entry casts nothing and a weapon with no entry cannot fire, so the hero reports them at load rather than
	/// leaving the key or the trigger silent.
	/// </summary>
	public IReadOnlyList<string> MissingEntries { get; private init; } = [];
	public string ModelName { get; private init; } = "models/heroes_wip/drifter/drifter.vmdl";

	/// <summary>
	/// One step of the round's level curve (m_mapLevelInfo): the souls earned that reach the level, the boons the
	/// levels up to and including it have paid, and the ability unlocks and ability points their bonus currencies
	/// (m_mapBonusCurrencies) have handed over by then.
	/// </summary>
	public readonly record struct LevelStep( int Souls, int Boons, int Unlocks, int AbilityPoints );

	/// <summary>
	/// The level curve by souls earned, level one first (m_mapLevelInfo). Every level with m_bUseStandardUpgrade
	/// pays the bundle below; the soul thresholds are the ones that level is reached at.
	/// </summary>
	public IReadOnlyList<LevelStep> Levels { get; private init; } = [];

	/// <summary>
	/// The level that pays the last ability unlock (level 8 in the data, 3.2k souls). The ultimate's slot waits for
	/// it: the first three unlocks train any of the other slots in any order, this one trains the ultimate.
	/// </summary>
	public int UltimateLevel { get; private init; } = 1;

	// What one boon adds (m_mapStandardLevelUpUpgrades), which the game sets per hero.
	public float BoonHealth { get; private init; }
	public float BoonBulletDamage { get; private init; }
	public float BoonMeleeDamage { get; private init; }
	public float BoonSpirit { get; private init; }

	/// <summary>How much further the hero's weapon reaches per boon, in game units (MODIFIER_VALUE_BONUS_ATTACK_RANGE).</summary>
	public float BoonAttackRange { get; private init; }

	/// <summary>The bullet and tech damage resistance a boon adds, in percent (MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST, MODIFIER_VALUE_TECH_RESIST).</summary>
	public float BoonBulletResist { get; private init; }
	public float BoonTechResist { get; private init; }

	/// <summary>
	/// The defences the hero starts the match with, in percent, on top of what its boons and gear pay: bullet damage
	/// reduction (EBulletArmorDamageReduction, Baba's -4), tech reduction (ETechArmorDamageReduction, Lash's 10 and
	/// Synth's -15) and melee resist (EMeleeResist, the Familiar's -5). A negative one is a vulnerability.
	/// </summary>
	public float BulletResist { get; private init; }
	public float TechResist { get; private init; }
	public float MeleeResist { get; private init; }

	/// <summary>
	/// How much longer a debuff holds on this hero, in percent (EDebuffResist, Mina's -8): the status resist the
	/// game's own MODIFIER_VALUE_STATUS_RESISTANCE pays, applied as the starting share of it.
	/// </summary>
	public float DebuffResist { get; private init; }

	/// <summary>
	/// The lifesteal the hero's own shots carry, in percent of the damage they land (EBulletLifesteal, Necro's 8),
	/// and how much of any lifesteal the hero is paid is converted (EHeroBulletLifestealEffectiveness, the
	/// Ratking's 0.75): its shots only return three quarters of what a lifesteal grants.
	/// </summary>
	public float BulletLifesteal { get; private init; }
	public float BulletLifestealEffectiveness { get; private init; } = 1f;

	/// <summary>The same conversion for spirit (EHeroSpiritLifestealEffectiveness), 0.75 on the Ratking.</summary>
	public float SpiritLifestealEffectiveness { get; private init; } = 1f;

	/// <summary>The level a round's earned souls reach, counting from level one.</summary>
	public int LevelFor( int souls )
	{
		var level = 1;
		while ( level < Levels.Count && souls >= Levels[level].Souls )
			level++;
		return level;
	}

	/// <summary>The boons a level carries, which are what a hero at that level has gained.</summary>
	public int BoonsAt( int level ) => Levels.Count == 0 ? 0 : Levels[Math.Clamp( level, 1, Levels.Count ) - 1].Boons;

	/// <summary>The ability unlocks the levels up to this one have paid: one per signature slot at most.</summary>
	public int UnlocksAt( int level ) => Levels.Count == 0 ? 0 : Levels[Math.Clamp( level, 1, Levels.Count ) - 1].Unlocks;

	/// <summary>The ability points the levels up to this one have paid.</summary>
	public int AbilityPointsAt( int level ) => Levels.Count == 0 ? 0 : Levels[Math.Clamp( level, 1, Levels.Count ) - 1].AbilityPoints;

	// Starting stats.
	public float MaxMoveSpeed { get; private init; } = 6.9f * UnitsPerMeter;
	public float SprintSpeed { get; private init; } = 1.6f * UnitsPerMeter;
	public float CrouchSpeed { get; private init; } = 4.75f * UnitsPerMeter;
	public float MoveAcceleration { get; private init; } = 4f;
	public float Stamina { get; private init; } = 3f;
	public float StaminaRegenPerSecond { get; private init; } = 0.222222f;
	public float GroundDashDistance { get; private init; } = 10f * UnitsPerMeter;
	public float GroundDashDuration { get; private init; } = 0.68f;
	public float AirDashDistance { get; private init; } = 8f * UnitsPerMeter;
	public float AirDashDuration { get; private init; } = 0.47f;

	/// <summary>
	/// How far through its distance a ground dash is, by how far through its duration (both 0 to 1).
	/// </summary>
	public DeadlockCurve GroundDashCurve { get; private init; } = DeadlockCurve.Linear;

	// citadel_ability_jump. Defaults the VData leaves out are the jump ability's own (CAbilityJumpVData).
	/// <summary>
	/// The upward speed of a ground jump, and of an air jump too: the game's air jump sets it the same way (the
	/// ability's AirJumpVerticalSpeedPercent only applies to the retired double jump item).
	/// </summary>
	public float JumpSpeed { get; private init; } = 300f;

	/// <summary>
	/// The most an air jump adds to the hero's speed along the keys (m_flMaxSpeedDelta).
	/// </summary>
	public float AirJumpMaxSpeedDelta { get; private init; } = 200f;
	public float LateJumpGraceWindow { get; private init; } = 0.15f;
	public float DashJumpStartTime { get; private init; } = 0.3f;
	public float DashJumpEndTime { get; private init; } = 0.55f;
	public float DashJumpSpeed { get; private init; } = 425f;
	public float DashJumpDistance { get; private init; } = 19f * UnitsPerMeter;
	public float DashJumpMissMaxSpeed { get; private init; } = 250f;

	/// <summary>
	/// For how long after a dash jump air control is stronger, and by how many percent.
	/// </summary>
	public float DashJumpExtraAirControlTime { get; private init; } = 0.25f;
	public float DashJumpExtraAirControlPercent { get; private init; } = 30f;
	public float SlideLeapSpeedPenaltyMax { get; private init; } = 100f;
	public float SlideLeapSpeedPenaltyTime { get; private init; } = 0.2f;

	// Wall jumps (citadel_ability_jump): off a wall the hero is in the air next to. Power recharges over the full
	// power recharge time since the last one (from the minimum, along a bias curve) and scales the push.
	public float WallJumpUpSpeed { get; private init; } = 525f;
	public float WallJumpMinOutSpeed { get; private init; } = 225f;
	public float WallJumpMaxOutSpeed { get; private init; } = 310f;
	public float WallJumpMaxLateralSpeed { get; private init; } = 100f;
	/// <summary>
	/// After a wall jump, steering back toward the wall accelerates harder for this long, fading out
	/// (<c>m_flWallJumpLateralInputSuppressTime</c>, which the game describes so despite its name), by up to
	/// <see cref="WallJumpReturnToWallBonusAccel"/> (0 in the game).
	/// </summary>
	public float WallJumpLateralInputSuppressTime { get; private init; } = 0.95f;
	public float WallJumpReturnToWallBonusAccel { get; private init; } = 0f;
	public float WallJumpFullPowerRechargeTime { get; private init; } = 1.25f;
	public float WallJumpPowerMin { get; private init; } = 0.2f;
	public float WallJumpPowerBias { get; private init; } = 0.2f;

	/// <summary>
	/// How far from a wall a wall jump reaches, by speed: from the first distance at the first speed to the second at
	/// the second (<c>m_flRemapSpeedToWallJumpVelocityDist</c>).
	/// </summary>
	public (float MinSpeed, float MaxSpeed, float MinDistance, float MaxDistance) WallJumpReach { get; private init; } = (300f, 600f, 10f, 30f);

	/// <summary>
	/// How much of the lateral (along the wall) push a wall jump gives, by how fast the hero already moves along it.
	/// </summary>
	public DeadlockCurve WallJumpLateralFalloff { get; private init; } = DeadlockCurve.Linear;

	/// <summary>
	/// The stamina regeneration a wall jump takes away (0.25 is a quarter) and for how long.
	/// </summary>
	public float WallJumpStaminaRegenReduction { get; private init; } = 0.25f;
	public float WallJumpStaminaRegenReductionDuration { get; private init; } = 5f;

	// Melee (the hero's ESlot_Weapon_Melee ability, a citadel_hold_melee): a light attack on a short press, a heavy
	// one charged by holding.
	public MeleeAttack LightMelee { get; private init; }
	public MeleeAttack HeavyMelee { get; private init; }
	public MeleeAttack HeavyAirMelee { get; private init; }
	public string MeleeHoldParticle { get; private init; } = "particles/abilities/melee/melee_heavy_activate_charge.vpcf";

	// Melee damage is the hero's own (m_mapStartingStats ELightMeleeDamage / EHeavyMeleeDamage).
	public float LightMeleeDamage { get; private init; }
	public float HeavyMeleeDamage { get; private init; }

	/// <summary>
	/// A melee press released within this long is a light attack; held for the required hold time (from the press),
	/// a heavy one strikes.
	/// </summary>
	public float LightMeleeMaxHoldTime { get; private init; } = 0.2f;
	public float MeleeReach { get; private init; } = 5 * UnitsPerMeter;
	public float MaxHealth { get; private init; } = 740;
	public float HealthRegen { get; private init; } = 2;
	public float RestRegen { get; private init; }

	/// <summary>
	/// What this hero's own crits are worth and what a crit on this hero is worth, both multipliers on the
	/// weapon's crit curve (m_mapStartingStats ECritDamageBonusScale, ECritDamageReceivedScale: the gigawatt
	/// takes 45% of a crit, Drifter's own crits carry 55%).
	/// </summary>
	public float CritDamageBonusScale { get; private init; } = 1f;
	public float CritDamageReceivedScale { get; private init; } = 1f;
	public float HeavyMeleeRequiredHoldTime { get; private init; } = 0.55f;

	/// <summary>
	/// How fast the hero moves while charging a heavy melee (the ability's ChannelMoveSpeed).
	/// </summary>
	public float MeleeChargeMoveSpeed { get; private init; } = 1.3f * UnitsPerMeter;

	/// <summary>
	/// A melee attack: how fast it lunges over its time (<c>m_MovementSpeedCurve</c>), how much it slows the hero's
	/// running over its time (<c>m_SpeedBonusCurve</c>, negative), its cooldown, how long the attack state lasts,
	/// its particles, and what it sounds like on the swing and on each kind of contact (m_strMeleeDashSound,
	/// m_strHitSound for a unit, m_strHitHeroSound for a hero, m_strHitDebrisSound for physics).
	/// </summary>
	public sealed record MeleeAttack( DeadlockCurve MovementSpeed, DeadlockCurve SpeedBonus, float Cooldown, float StateTime,
		string SwingParticle, string AttackParticle, string DashSound, string HitSound, string HitHeroSound, string HitDebrisSound );

	// The particle systems the movement abilities play.
	public string AirJumpParticle { get; private init; } = "particles/generic/air_jump.vpcf";
	public string DashJumpParticle { get; private init; } = "particles/generic/roll_jump.vpcf";
	public string WallJumpParticle { get; private init; } = "particles/generic/wall_jump.vpcf";
	public string DashParticle { get; private init; } = "particles/generic/air_dash.vpcf";
	public string SlideParticle { get; private init; } = "particles/generic/slide.vpcf";

	// citadel_ability_dash. Defaults the VData leaves out are CAbilityDashVData's own.
	/// <summary>
	/// An air dash's speed cap falls from its full speed to this much of it over the dash.
	/// </summary>
	public float AirDashEndVelocityScale { get; private init; } = 0.2f;

	/// <summary>
	/// How much an air dash changes air acceleration, in percent (-40 is 60% of it).
	/// </summary>
	public float AirDashAccelerationPercent { get; private init; } = 0f;

	/// <summary>
	/// Scales the little upward speed an air dash leaves the hero each tick (m_flDuringDrag).
	/// </summary>
	public float AirDashDuringDrag { get; private init; } = 1f;

	/// <summary>
	/// After an air dash, for the post drag duration, a hero faster than the min drag speed drags, up to the post max
	/// drag at the max drag speed.
	/// </summary>
	public float DashAirSpeedForMinDrag { get; private init; } = 10f * UnitsPerMeter;
	public float DashAirSpeedForMaxDrag { get; private init; } = 14f * UnitsPerMeter;
	public float DashPostMaxDrag { get; private init; } = 4f;
	public float DashPostDragDuration { get; private init; } = 0.1f;
	public float DashSlideWindow { get; private init; } = 0.2f;

	// citadel_ability_slide.
	public float SlideCooldown { get; private init; } = 0.85f;

	/// <summary>
	/// How long a slide lasts at least: the slide ability's duration. Letting go of crouch ends it after that.
	/// </summary>
	public float SlideMinDuration { get; private init; } = 0.6f;
	public float SlideTurnSpeed { get; private init; } = 90f;
	public float SlideTurnMinAngle { get; private init; } = 5f;
	public float SlideMinSustainSpeed { get; private init; } = 170f;
	public float SlideMinActivationSpeed { get; private init; } = 350f;

	/// <summary>
	/// The speed a slide adds to the hero's own. Landing into a slide pays m_flBoostMinSpeed..m_flBoostMaxSpeed
	/// across a landing speed of m_flBoostMinTriggerSpeed..m_flBoostMaxTriggerSpeed; a slide started on the ground
	/// pays the flat m_flSprintBoostSpeed. Under the trigger speed nothing is added, so the slide keeps that speed.
	/// </summary>
	public float SlideBoostMinTriggerSpeed { get; private init; } = 300f;
	public float SlideBoostMaxTriggerSpeed { get; private init; } = 700f;
	public float SlideBoostMinSpeed { get; private init; } = 100f;
	public float SlideBoostMaxSpeed { get; private init; } = 600f;
	public float SlideSprintBoostSpeed { get; private init; } = 300f;

	public float SlideDashMinActivationSpeed { get; private init; } = 250f;
	public float SlideDashSpeed { get; private init; } = 650f;
	public float SlideDashFailSpeed { get; private init; } = 450f;
	public float SlideDashStartTime { get; private init; } = 0.3f;
	public float SlideDashFriction { get; private init; } = 0.175f;
	public float SlideDashFrictionTime { get; private init; } = 1f;
	public float SlideFrictionFlatGround { get; private init; } = 0.8f;
	public float SlideFrictionFlatGroundGrace { get; private init; } = 0.05f;
	public float SlideFlatGroundFrictionGraceTime { get; private init; } = 0.6f;
	public float SlideFrictionMinSlope { get; private init; } = 0.15f;
	public float SlideFrictionMaxSlope { get; private init; } = 0.15f;
	public float SlideFrictionUphillMinSlope { get; private init; } = 1f;
	public float SlideFrictionUphillMaxSlope { get; private init; } = 1.5f;
	public float SlideMinAngleToConsiderASlope { get; private init; } = 8f;
	public float SlideSlopeFacingAngleToActivate { get; private init; } = 75f;
	public float SlideAccMinSlopeDeg { get; private init; } = 5f;
	public float SlideAccMaxSlopeDeg { get; private init; } = 45f;
	public float SlideAccMinSlopeScale { get; private init; } = 0.5f;
	public float SlideMinSlopeAcceleration { get; private init; } = 500f;
	public float SlideMaxSlopeAcceleration { get; private init; } = 850f;
	public float SlideMinSlopeMaxAccSpeed { get; private init; } = 1200f;
	public float SlideMaxSlopeMaxAccSpeed { get; private init; } = 1500f;
	/// <summary>
	/// The air drag after the second and later slide jumps in a row, fading out over the time. A jump within the late
	/// slide jump window after a slide counts as a slide jump; standing on the ground for the reset time ends the run.
	/// </summary>
	public float SlideAirDragAfterJump { get; private init; } = 2f;
	public float SlideAirDragAfterJumpTime { get; private init; } = 0.5f;
	public float SlideAirDragResetTime { get; private init; } = 0.5f;
	public float LateSlideJumpWindow { get; private init; } = 0.25f;

	/// <summary>
	/// Getting up from a slide is slower for a moment: m_GetupSpeedCurve is the hero's speed in percent over its own
	/// time, from the moment the slide ends.
	/// </summary>
	public DeadlockCurve SlideGetUpSpeedCurve { get; private init; } = DeadlockCurve.Linear;

	/// <summary>The grace on flat ground of a slide that starts on landing (m_flLandedFlatGroundFrictionGraceTime).</summary>
	public float SlideLandedFlatGroundFrictionGraceTime { get; private init; } = 0.75f;

	// citadel_ability_mantle.
	public float AutoMantlePushTime { get; private init; } = 0.06f;
	public IReadOnlyList<MantleType> MantleTypes { get; private init; } =
	[
		new( 32, 0, 64, 0.2f, 0.2f ),
		new( 64, 32, 96, 0.3f, 0.2f ),
		new( 96, 64, 128, 0.4f, 0.2f ),
		new( 128, 96, 160, 0.5f, 0.2f ),
	];

	/// <summary>
	/// A ledge height band a mantle covers, the animation it plays (<c>mantle_32</c> etc.) and how long it rises and
	/// then moves over the ledge.
	/// </summary>
	public readonly record struct MantleType( int AnimHeight, float MinHeight, float MaxHeight, float VerticalTime, float HorizontalTime );

	/// <summary>
	/// A mantle within m_flMantleRefundWindow of a jump, or a zipline grab within m_flZiplineRefundWindow (both on
	/// citadel_ability_jump), gives that jump's stamina back: climbing never costs a jump.
	/// </summary>
	public float MantleRefundWindow { get; private init; } = 0.1f;
	public float ZiplineRefundWindow { get; private init; } = 0.2f;

	/// <summary>
	/// citadel_ability_zip_line's numbers, shared by the hero's ride and the mount's rails: the ride builds speed at
	/// <see cref="Acceleration"/> toward a speed that runs from <see cref="SpeedInner"/> to <see cref="SpeedOuter"/>
	/// along a cable, the grab pulls the rider in at LatchInitialSpeed up to LatchSpeed within LatchMaxTime and hands
	/// the ride over at LatchEndSpeed, and a dismount keeps a share of the ride speed, falling at DismountVerticalSpeed.
	/// </summary>
	public sealed record ZipLineSpec( float SpeedInner, float SpeedOuter, float Acceleration, float LatchInitialSpeed, float LatchSpeed,
		float LatchEndSpeed, float LatchMaxTime, float MountDistance, float DismountSpeedMax, float DismountMinSpeedPercent,
		float DismountMaxSpeedPercent, float DismountVerticalSpeed );

	private static ZipLineSpec zipLine;

	/// <summary>The ability's own numbers, read once the mounted VData has them.</summary>
	public static ZipLineSpec ZipLine => zipLine ?? ReadZipLine() ?? new ZipLineSpec( 693f, 810f, 1000f, 600f, 1500f, 750f, 0.5f,
		15f * UnitsPerMeter, 1300f, 40f, 85f, 300f );

	private static ZipLineSpec ReadZipLine()
	{
		if ( DeadlockVData.Find( "scripts/abilities.vdata" )?.Get( "citadel_ability_zip_line" ) is not { } ability )
			return null;

		float Number( string name, float fallback )
		{
			var value = AbilityProperty( ability, name, fallback );
			return float.IsFinite( value ) ? value : fallback;
		}

		return zipLine = new ZipLineSpec( Number( "ZipSpeedInner", 693f ), Number( "ZipSpeedOuter", 810f ), Number( "ZipAcc", 1000f ),
			Number( "LatchInitialSpeed", 600f ), Number( "LatchSpeed", 1500f ), Number( "LatchEndSpeed", 750f ),
			Number( "LatchMaxTime", 0.5f ), Number( "MaxMountDistance2D", 15f * UnitsPerMeter ), Number( "m_flDismountSpeedMax", 1300f ),
			Number( "DismountHorizontalMinSpeedPercent", 40f ), Number( "DismountHorizontalMaxSpeedPercent", 85f ),
			Number( "DismountVerticalSpeed", 300f ) );
	}

	/// <summary>
	/// A hero's data, e.g. <c>hero_drifter</c>, or null when the mounted VData has no such hero.
	/// </summary>
	public static DeadlockHeroData Load( string hero )
	{
		var heroes = DeadlockVData.Find( "scripts/heroes.vdata" );
		if ( heroes?.Get( hero ) is not { } heroData )
			return null;

		// Every hero carries its own copy of these tables; the file's base hero holds them for one that does not.
		var baseData = heroes.Get( "hero_base" );
		var upgrades = heroData.GetSubCollection( "m_mapStandardLevelUpUpgrades" ) ??
			baseData?.GetSubCollection( "m_mapStandardLevelUpUpgrades" );
		var levels = ReadLevels( heroData.GetSubCollection( "m_mapLevelInfo" ) ??
			baseData?.GetSubCollection( "m_mapLevelInfo" ) );

		var abilitiesFile = DeadlockVData.Find( "scripts/abilities.vdata" );
		var stats = heroData.GetSubCollection( "m_mapStartingStats" ) ?? KVObject.Collection();
		var abilities = heroData.GetSubCollection( "m_mapBoundAbilities" ) ?? KVObject.Collection();

		KVObject Ability( string slot, string fallback )
			=> abilitiesFile?.Get( abilities.GetStringProperty( slot ) ?? fallback ) ?? KVObject.Collection();

		var jump = Ability( "ESlot_Ability_Jump", "citadel_ability_jump" );
		var slide = Ability( "ESlot_Ability_Slide", "citadel_ability_slide" );
		var dash = Ability( "ESlot_Ability_Innate_1", "citadel_ability_dash" );
		var mantle = Ability( "ESlot_Ability_Mantle", "citadel_ability_mantle" );
		var melee = Ability( "ESlot_Weapon_Melee", "citadel_hold_melee" );
		var attacks = melee.GetSubCollection( "m_mapAttacks" );
		var missing = new List<string>();
		var signatures = new Slot[4];
		for ( var i = 0; i < signatures.Length; i++ )
		{
			var key = abilities.GetStringProperty( $"ESlot_Signature_{i + 1}" );
			if ( string.IsNullOrEmpty( key ) ) continue;
			if ( abilitiesFile?.Get( key ) is not { } ability )
			{
				missing.Add( $"signature {i + 1} '{key}'" );
				continue;
			}
			signatures[i] = new Slot( key, ability.GetStringProperty( "_class" ),
				AbilityProperty( ability, "AbilityCooldown", 0 ), AbilityProperty( ability, "AbilityCastRange", 0 ),
				AbilityProperty( ability, "AbilityDuration", 0 ), AbilityProperty( ability, "Damage", 0 ),
				Math.Max( 1, (int)AbilityProperty( ability, "AbilityCharges", 1 ) ),
				AbilityProperty( ability, "AbilityCooldownBetweenCharge", 0 ),

				// The graph plays the cast's own action while it runs (a charge's lunge, a throw); some abilities
				// only name the one that follows the cast instead.
				ability.GetStringProperty( "m_strAG2CastingAction" ) ?? ability.GetStringProperty( "m_strAG2CastCompletedAction" ),
				ability.GetStringProperty( "m_CastParticle" ) ?? ability.GetStringProperty( "m_TakeOffParticle" ),
				ability.GetStringProperty( "m_ImpactParticle" ) ?? ability.GetStringProperty( "m_ExplodeParticle" ) ?? ability.GetStringProperty( "m_WallImpactParticle" ),
				ability.GetStringProperty( "m_strCastSound" ),
				ability.GetStringProperty( "m_strImpactSound" ) ?? ability.GetStringProperty( "m_strExplodeSound" ) ?? ability.GetStringProperty( "m_ExplodeSound" ) ?? ability.GetStringProperty( "m_ExplosionSound" ) ?? ability.GetStringProperty( "m_strHitEnemySound" ) )
			{
				Data = ability,
				Activation = ability.GetStringProperty( "m_eAbilityActivation" ) ?? "",
				Upgrades = ReadUpgrades( ability ),
				TrainCost = Math.Max( 1, (int)ability.GetFloatProperty( "m_nAbillityUnlocksCost", 1 ) ),
				Ultimate = ability.GetStringProperty( "m_eAbilityType" ) == "EAbilityType_Ultimate",
				CooldownScale = StatScale( ability, "AbilityCooldown" ),
				ChargeScale = StatScale( ability, "AbilityCooldownBetweenCharge" ),
			};
		}
		var primaryKey = abilities.GetStringProperty( "ESlot_Weapon_Primary" );
		var secondaryKey = abilities.GetStringProperty( "ESlot_Weapon_Secondary" );
		var primary = ReadPrimary( abilitiesFile, primaryKey );
		var secondary = ReadPrimary( abilitiesFile, secondaryKey );
		if ( primary is null && !string.IsNullOrEmpty( primaryKey ) && abilitiesFile?.Get( primaryKey ) is null )
			missing.Add( $"primary weapon '{primaryKey}'" );
		if ( secondary is null && !string.IsNullOrEmpty( secondaryKey ) && abilitiesFile?.Get( secondaryKey ) is null )
			missing.Add( $"secondary weapon '{secondaryKey}'" );

		var defaults = new DeadlockHeroData();

		return new DeadlockHeroData
		{
			Name = hero,
			HeroId = (int)heroData.GetFloatProperty( "m_HeroID", 0 ),
			Primary = primary,
			Secondary = secondary,
			Signatures = signatures,
			MissingEntries = missing,
			Levels = levels,

			// What one level pays this hero. The fallbacks are the file's base hero's own, for an entry that omits one.
			BoonHealth = ReadBoon( upgrades, "MODIFIER_VALUE_BASE_HEALTH_FROM_LEVEL", 64 ),
			BoonBulletDamage = ReadBoon( upgrades, "MODIFIER_VALUE_BASE_BULLET_DAMAGE_FROM_LEVEL", 0 ),
			BoonMeleeDamage = ReadBoon( upgrades, "MODIFIER_VALUE_BASE_MELEE_DAMAGE_FROM_LEVEL", 1.58f ),
			BoonSpirit = ReadBoon( upgrades, "MODIFIER_VALUE_TECH_POWER", 1.1f ),
			BoonAttackRange = ReadBoon( upgrades, "MODIFIER_VALUE_BONUS_ATTACK_RANGE", 0 ),
			BoonBulletResist = ReadBoon( upgrades, "MODIFIER_VALUE_BULLET_ARMOR_DAMAGE_RESIST", 0 ),
			BoonTechResist = ReadBoon( upgrades, "MODIFIER_VALUE_TECH_RESIST", 0 ),
			UltimateLevel = UltimateLevelOf( levels ),
			ModelName = heroData.GetStringProperty( "m_strModelName" ) ?? defaults.ModelName,
			MaxHealth = stats.GetFloatProperty( "EMaxHealth", defaults.MaxHealth ),
			HealthRegen = stats.GetFloatProperty( "EBaseHealthRegen", defaults.HealthRegen ),
			RestRegen = stats.GetFloatProperty( "EOOCHealthRegen", defaults.RestRegen ),
			CritDamageBonusScale = stats.GetFloatProperty( "ECritDamageBonusScale", defaults.CritDamageBonusScale ),
			CritDamageReceivedScale = stats.GetFloatProperty( "ECritDamageReceivedScale", defaults.CritDamageReceivedScale ),
			BulletResist = stats.GetFloatProperty( "EBulletArmorDamageReduction", defaults.BulletResist ),
			TechResist = stats.GetFloatProperty( "ETechArmorDamageReduction", defaults.TechResist ),
			MeleeResist = stats.GetFloatProperty( "EMeleeResist", defaults.MeleeResist ),
			DebuffResist = stats.GetFloatProperty( "EDebuffResist", defaults.DebuffResist ),
			BulletLifesteal = stats.GetFloatProperty( "EBulletLifesteal", defaults.BulletLifesteal ),
			BulletLifestealEffectiveness = stats.GetFloatProperty( "EHeroBulletLifestealEffectiveness", defaults.BulletLifestealEffectiveness ),
			SpiritLifestealEffectiveness = stats.GetFloatProperty( "EHeroSpiritLifestealEffectiveness", defaults.SpiritLifestealEffectiveness ),

			MaxMoveSpeed = stats.GetFloatProperty( "EMaxMoveSpeed", 6.9f ) * UnitsPerMeter,
			SprintSpeed = stats.GetFloatProperty( "ESprintSpeed", 1.6f ) * UnitsPerMeter,
			CrouchSpeed = stats.GetFloatProperty( "ECrouchSpeed", 4.75f ) * UnitsPerMeter,
			MoveAcceleration = stats.GetFloatProperty( "EMoveAcceleration", defaults.MoveAcceleration ),
			Stamina = stats.GetFloatProperty( "EStamina", defaults.Stamina ),
			StaminaRegenPerSecond = stats.GetFloatProperty( "EStaminaRegenPerSecond", defaults.StaminaRegenPerSecond ),
			GroundDashDistance = stats.GetFloatProperty( "EGroundDashDistanceInMeters", 10f ) * UnitsPerMeter,
			GroundDashDuration = stats.GetFloatProperty( "EGroundDashDuration", defaults.GroundDashDuration ),
			AirDashDistance = stats.GetFloatProperty( "EAirDashDistanceInMeters", 8f ) * UnitsPerMeter,
			AirDashDuration = stats.GetFloatProperty( "EAirDashDuration", defaults.AirDashDuration ),
			GroundDashCurve = DeadlockCurve.FromKeyValues( heroData.GetSubCollection( "m_groundDashPositionCurve" ) ) ?? DeadlockCurve.Linear,

			JumpSpeed = AbilityProperty( jump, "VerticalSpeed", defaults.JumpSpeed ),
			AirJumpMaxSpeedDelta = jump.GetFloatProperty( "m_flMaxSpeedDelta", defaults.AirJumpMaxSpeedDelta ),
			DashJumpExtraAirControlTime = jump.GetFloatProperty( "m_flDashJumpExtraAirControlTime", defaults.DashJumpExtraAirControlTime ),
			DashJumpExtraAirControlPercent = jump.GetFloatProperty( "m_flDashJumpExtraAirControlPercent", defaults.DashJumpExtraAirControlPercent ),
			LateJumpGraceWindow = jump.GetFloatProperty( "m_flLateJumpGraceWindow", defaults.LateJumpGraceWindow ),
			DashJumpStartTime = jump.GetFloatProperty( "m_flDashJumpStartTime", defaults.DashJumpStartTime ),
			DashJumpEndTime = jump.GetFloatProperty( "m_flDashJumpEndTime", defaults.DashJumpEndTime ),
			DashJumpSpeed = jump.GetFloatProperty( "m_flDashJumpVerticalSpeed", defaults.DashJumpSpeed ),
			DashJumpDistance = jump.GetFloatProperty( "m_flDashJumpDistanceInMeters", 19f ) * UnitsPerMeter,
			DashJumpMissMaxSpeed = jump.GetFloatProperty( "m_flDashJumpMissMaxSpeed", defaults.DashJumpMissMaxSpeed ),
			SlideLeapSpeedPenaltyMax = AbilityProperty( jump, "SlideLeapSpeedPenaltyMax", defaults.SlideLeapSpeedPenaltyMax ),
			SlideLeapSpeedPenaltyTime = AbilityProperty( jump, "SlideLeapSpeedPenaltyTime", defaults.SlideLeapSpeedPenaltyTime ),
			WallJumpUpSpeed = jump.GetFloatProperty( "m_flWallJumpUpSpeed", defaults.WallJumpUpSpeed ),
			WallJumpMinOutSpeed = jump.GetFloatProperty( "m_flWallJumpMinOutSpeed", defaults.WallJumpMinOutSpeed ),
			WallJumpMaxOutSpeed = jump.GetFloatProperty( "m_flWallJumpMaxOutSpeed", defaults.WallJumpMaxOutSpeed ),
			WallJumpMaxLateralSpeed = jump.GetFloatProperty( "m_flWallJumpMaxLateralSpeed", defaults.WallJumpMaxLateralSpeed ),
			WallJumpLateralInputSuppressTime = jump.GetFloatProperty( "m_flWallJumpLateralInputSuppressTime", defaults.WallJumpLateralInputSuppressTime ),
			WallJumpReturnToWallBonusAccel = jump.GetFloatProperty( "m_flWallJumpReturnToWallBonusAccel", defaults.WallJumpReturnToWallBonusAccel ),
			WallJumpFullPowerRechargeTime = jump.GetFloatProperty( "m_flWallJumpFullPowerRechargeTime", defaults.WallJumpFullPowerRechargeTime ),
			WallJumpPowerMin = jump.GetFloatProperty( "m_flWallJumpPowerMin", defaults.WallJumpPowerMin ),
			WallJumpPowerBias = jump.GetFloatProperty( "m_flWallJumpPowerBias", defaults.WallJumpPowerBias ),
			WallJumpReach = jump.ContainsKey( "m_flRemapSpeedToWallJumpVelocityDist" ) && jump.GetFloatArray( "m_flRemapSpeedToWallJumpVelocityDist" ) is { Length: 4 } reach
				? (reach[0], reach[1], reach[2], reach[3])
				: defaults.WallJumpReach,
			WallJumpLateralFalloff = DeadlockCurve.FromKeyValues( jump.GetSubCollection( "m_WallJumpLateralSpeedFalloffVsAlongSpeed" ) ) ?? DeadlockCurve.Linear,
			WallJumpStaminaRegenReduction = -AbilityProperty( jump, "StaminaRegenReduction", -25f ) / 100f,
			WallJumpStaminaRegenReductionDuration = AbilityProperty( jump, "StaminaRegenReductionDuration", defaults.WallJumpStaminaRegenReductionDuration ),
			AirJumpParticle = jump.GetStringProperty( "m_AirJumpParticle" ) ?? defaults.AirJumpParticle,
			DashJumpParticle = jump.GetStringProperty( "m_DashJumpParticle" ) ?? defaults.DashJumpParticle,
			WallJumpParticle = jump.GetStringProperty( "m_WallJumpParticle" ) ?? defaults.WallJumpParticle,
			DashParticle = dash.GetStringProperty( "m_DashParticle" ) ?? defaults.DashParticle,
			SlideParticle = slide.GetStringProperty( "m_SlideParticle" ) ?? defaults.SlideParticle,

			LightMelee = ReadMeleeAttack( attacks?.GetSubCollection( "EAttackType_Light" ) ),
			HeavyMelee = ReadMeleeAttack( attacks?.GetSubCollection( "EAttackType_Heavy" ) ),
			HeavyAirMelee = ReadMeleeAttack( attacks?.GetSubCollection( "EAttackType_HeavyAir" ) ?? attacks?.GetSubCollection( "EAttackType_Heavy" ) ),
			MeleeHoldParticle = melee.GetStringProperty( "m_HoldBeginEffect" ) ?? defaults.MeleeHoldParticle,
			LightMeleeMaxHoldTime = melee.GetFloatProperty( "m_flLightAttackMaxHoldTime", defaults.LightMeleeMaxHoldTime ),
			MeleeReach = AbilityProperty( melee, "MeleeAttackLength", defaults.MeleeReach ),
			HeavyMeleeRequiredHoldTime = melee.GetFloatProperty( "m_flHeavyAttackRequiredHoldTime", defaults.HeavyMeleeRequiredHoldTime ),
			MeleeChargeMoveSpeed = AbilityProperty( melee, "ChannelMoveSpeed", defaults.MeleeChargeMoveSpeed ),
			LightMeleeDamage = stats.GetFloatProperty( "ELightMeleeDamage", defaults.LightMeleeDamage ),
			HeavyMeleeDamage = stats.GetFloatProperty( "EHeavyMeleeDamage", defaults.HeavyMeleeDamage ),

			AirDashEndVelocityScale = dash.GetFloatProperty( "m_flAirDashEndVelocityScale", defaults.AirDashEndVelocityScale ),
			AirDashAccelerationPercent = dash.GetFloatProperty( "m_flAirDashAccPct", defaults.AirDashAccelerationPercent ),
			AirDashDuringDrag = dash.GetFloatProperty( "m_flDuringDrag", defaults.AirDashDuringDrag ),
			DashAirSpeedForMinDrag = dash.GetFloatProperty( "m_flAirSpeedForMinDrag", 10f ) * UnitsPerMeter,
			DashAirSpeedForMaxDrag = dash.GetFloatProperty( "m_flAirSpeedForMaxDrag", 14f ) * UnitsPerMeter,

			// m_flPostDrag is the field the current VData carries; older files spelled it m_flPostMaxDrag.
			DashPostMaxDrag = dash.GetFloatProperty( "m_flPostDrag", dash.GetFloatProperty( "m_flPostMaxDrag", defaults.DashPostMaxDrag ) ),
			DashPostDragDuration = dash.GetFloatProperty( "m_flPostDragDuration", defaults.DashPostDragDuration ),
			DashSlideWindow = dash.GetFloatProperty( "m_flSlideEarlyOutWindow", defaults.DashSlideWindow ),

			SlideCooldown = AbilityProperty( slide, "AbilityCooldown", defaults.SlideCooldown ),
			SlideMinDuration = AbilityProperty( slide, "AbilityDuration", defaults.SlideMinDuration ),
			SlideTurnSpeed = slide.GetFloatProperty( "m_flTurnSpeed", defaults.SlideTurnSpeed ),
			SlideTurnMinAngle = slide.GetFloatProperty( "m_flTurnMinAngDiff", defaults.SlideTurnMinAngle ),
			SlideMinSustainSpeed = slide.GetFloatProperty( "m_flMinSustainSpeed", defaults.SlideMinSustainSpeed ),
			SlideMinActivationSpeed = slide.GetFloatProperty( "m_flMinActivationSpeed", defaults.SlideMinActivationSpeed ),
			SlideBoostMinTriggerSpeed = slide.GetFloatProperty( "m_flBoostMinTriggerSpeed", defaults.SlideBoostMinTriggerSpeed ),
			SlideBoostMaxTriggerSpeed = slide.GetFloatProperty( "m_flBoostMaxTriggerSpeed", defaults.SlideBoostMaxTriggerSpeed ),
			SlideBoostMinSpeed = slide.GetFloatProperty( "m_flBoostMinSpeed", defaults.SlideBoostMinSpeed ),
			SlideBoostMaxSpeed = slide.GetFloatProperty( "m_flBoostMaxSpeed", defaults.SlideBoostMaxSpeed ),
			SlideSprintBoostSpeed = slide.GetFloatProperty( "m_flSprintBoostSpeed", defaults.SlideSprintBoostSpeed ),
			SlideDashMinActivationSpeed = slide.GetFloatProperty( "m_flDashMinActivationSpeed", defaults.SlideDashMinActivationSpeed ),
			SlideDashSpeed = slide.GetFloatProperty( "m_flDashSlideSpeed", defaults.SlideDashSpeed ),
			SlideDashFailSpeed = slide.GetFloatProperty( "m_flDashSlideFailSpeed", defaults.SlideDashFailSpeed ),
			SlideDashStartTime = slide.GetFloatProperty( "m_flDashSlideStartTime", defaults.SlideDashStartTime ),
			SlideDashFriction = slide.GetFloatProperty( "m_flDashSlideFriction", defaults.SlideDashFriction ),
			SlideDashFrictionTime = slide.GetFloatProperty( "m_flDashSlideFrictionTime", defaults.SlideDashFrictionTime ),
			SlideFrictionFlatGround = slide.GetFloatProperty( "m_flFrictionFlatGround", defaults.SlideFrictionFlatGround ),
			SlideFrictionFlatGroundGrace = slide.GetFloatProperty( "m_flFrictionFlatGroundGrace", defaults.SlideFrictionFlatGroundGrace ),
			SlideFlatGroundFrictionGraceTime = slide.GetFloatProperty( "m_flFlatGroundFrictionGraceTime", defaults.SlideFlatGroundFrictionGraceTime ),
			SlideFrictionMinSlope = slide.GetFloatProperty( "m_flFrictionMinSlope", defaults.SlideFrictionMinSlope ),
			SlideFrictionMaxSlope = slide.GetFloatProperty( "m_flFrictionMaxSlope", defaults.SlideFrictionMaxSlope ),
			SlideFrictionUphillMinSlope = slide.GetFloatProperty( "m_flFrictionUphillMinSlope", defaults.SlideFrictionUphillMinSlope ),
			SlideFrictionUphillMaxSlope = slide.GetFloatProperty( "m_flFrictionUphillMaxSlope", defaults.SlideFrictionUphillMaxSlope ),
			SlideMinAngleToConsiderASlope = slide.GetFloatProperty( "m_flMinAngleToConsiderASlope", defaults.SlideMinAngleToConsiderASlope ),
			SlideSlopeFacingAngleToActivate = slide.GetFloatProperty( "m_flSlopeFacingAngleToActivate", defaults.SlideSlopeFacingAngleToActivate ),
			SlideAccMinSlopeDeg = slide.GetFloatProperty( "m_flAccMinSlopeDeg", defaults.SlideAccMinSlopeDeg ),
			SlideAccMaxSlopeDeg = slide.GetFloatProperty( "m_flAccMaxSlopeDeg", defaults.SlideAccMaxSlopeDeg ),
			SlideAccMinSlopeScale = slide.GetFloatProperty( "m_flAccMinSlopeScale", defaults.SlideAccMinSlopeScale ),
			SlideMinSlopeAcceleration = slide.GetFloatProperty( "m_flSlideMinSlopeAcceleration", defaults.SlideMinSlopeAcceleration ),
			SlideMaxSlopeAcceleration = slide.GetFloatProperty( "m_flSlideMaxSlopeAcceleration", defaults.SlideMaxSlopeAcceleration ),
			SlideMinSlopeMaxAccSpeed = slide.GetFloatProperty( "m_flSlideMinSlopeMaxAccSpeed", defaults.SlideMinSlopeMaxAccSpeed ),
			SlideMaxSlopeMaxAccSpeed = slide.GetFloatProperty( "m_flSlideMaxSlopeMaxAccSpeed", defaults.SlideMaxSlopeMaxAccSpeed ),
			SlideAirDragAfterJump = slide.GetFloatProperty( "m_flAirDragAfterJump", defaults.SlideAirDragAfterJump ),
			SlideAirDragAfterJumpTime = slide.GetFloatProperty( "m_flAirDragAfterJumpTime", defaults.SlideAirDragAfterJumpTime ),
			SlideAirDragResetTime = slide.GetFloatProperty( "m_flAirDragResetTime", defaults.SlideAirDragResetTime ),
			LateSlideJumpWindow = slide.GetFloatProperty( "m_flLateSlideJumpWindow", defaults.LateSlideJumpWindow ),
			SlideGetUpSpeedCurve = DeadlockCurve.FromKeyValues( slide.GetSubCollection( "m_GetupSpeedCurve" ) ) ?? defaults.SlideGetUpSpeedCurve,
			SlideLandedFlatGroundFrictionGraceTime = slide.GetFloatProperty( "m_flLandedFlatGroundFrictionGraceTime", defaults.SlideLandedFlatGroundFrictionGraceTime ),

			AutoMantlePushTime = mantle.GetFloatProperty( "m_flAutoMantlePushTime", defaults.AutoMantlePushTime ),
			MantleTypes = ReadMantleTypes( mantle ) ?? defaults.MantleTypes,
			MantleRefundWindow = jump.GetFloatProperty( "m_flMantleRefundWindow", defaults.MantleRefundWindow ),
			ZiplineRefundWindow = jump.GetFloatProperty( "m_flZiplineRefundWindow", defaults.ZiplineRefundWindow ),
		};
	}

	/// <summary>
	/// The level curve (m_mapLevelInfo), which VData keys by level number and keeps in no guaranteed order: each
	/// step carries its soul threshold, the boons paid by then, counted from the levels that upgrade the hero, and
	/// the ability unlocks and points its m_mapBonusCurrencies has paid.
	/// </summary>
	private static IReadOnlyList<LevelStep> ReadLevels( KVObject levelInfo )
	{
		if ( levelInfo is null || levelInfo.Count == 0 )
			return [];

		var steps = new List<LevelStep>( levelInfo.Count );
		var boons = 0;
		int unlocks = 0, points = 0;
		foreach ( var level in levelInfo.Children.Where( x => int.TryParse( x.Key, out _ ) ).OrderBy( x => int.Parse( x.Key ) ) )
		{
			if ( level.Value.GetBooleanProperty( "m_bUseStandardUpgrade" ) )
				boons++;
			if ( level.Value.GetSubCollection( "m_mapBonusCurrencies" ) is { } currencies )
			{
				unlocks += (int)currencies.GetFloatProperty( "EAbilityUnlocks", 0 );
				points += (int)currencies.GetFloatProperty( "EAbilityPoints", 0 );
			}
			steps.Add( new LevelStep( (int)level.Value.GetFloatProperty( "m_unRequiredGold", 0 ), boons, unlocks, points ) );
		}
		return steps;
	}

	/// <summary>The level that pays the curve's last ability unlock, which is where the ultimate's slot opens.</summary>
	private static int UltimateLevelOf( IReadOnlyList<LevelStep> levels )
	{
		var last = 0;
		for ( var i = 1; i < levels.Count; i++ )
			if ( levels[i].Unlocks > levels[i - 1].Unlocks )
				last = i + 1;
		return Math.Max( 1, last );
	}

	/// <summary>
	/// An ability's upgrade tiers (m_vecAbilityUpgrades): each tier's list of property changes, m_vecPropertyUpgrades.
	/// A change with no type adds to the base value; the four typed ones add or multiply the base value or the
	/// property's spirit scale, all in the same units the property is written in ("4m" is meters).
	/// </summary>
	private static IReadOnlyList<UpgradeTier> ReadUpgrades( KVObject ability )
	{
		if ( ability.GetArray( "m_vecAbilityUpgrades" ) is not { Count: > 0 } tiers )
			return [];

		var list = new List<UpgradeTier>( tiers.Count );
		foreach ( var tier in tiers )
		{
			var changes = new List<PropertyUpgrade>();
			foreach ( var property in tier.GetArray( "m_vecPropertyUpgrades" ) ?? [] )
			{
				if ( property.GetStringProperty( "m_strPropertyName" ) is not { Length: > 0 } name ||
					property["m_strBonus"] is not { } bonus )
					continue;
				var change = property.GetStringProperty( "m_eUpgradeType" ) switch
				{
					"EMultiplyBase" => UpgradeChange.AddValuePercent,
					"EAddToScale" => UpgradeChange.AddScale,
					"EMultiplyScale" => UpgradeChange.MultiplyScale,
					_ => UpgradeChange.AddValue,
				};
				if ( !TryNumber( bonus, out var value, out var meters ) )
					continue;
				// Only a base-value addition carries the property's own unit; a scale change is per point of spirit.
				var scale = change == UpgradeChange.AddValue && meters ? UnitsPerMeter : 1f;
				changes.Add( new PropertyUpgrade( name, value * scale, change ) );
			}
			list.Add( new UpgradeTier( changes ) );
		}
		return list;
	}

	private static float ReadBoon( KVObject upgrades, string key, float fallback )
	{
		var value = upgrades?.GetFloatProperty( key, fallback ) ?? fallback;
		return float.IsFinite( value ) ? Math.Clamp( value, 0, 1000 ) : fallback;
	}

	/// <summary>
	/// An ability property (<c>m_mapAbilityProperties</c>), which VData keeps as text, sometimes with a unit: "1.3m"
	/// is in meters (per second), converted to game units. Shared with the ability casts in
	/// <see cref="Deadlock.Abilities"/>.
	/// </summary>
	internal static float AbilityProperty( KVObject ability, string name, float fallback )
	{
		if ( ability.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( name ) is not { } property || property["m_strValue"] is not { } value )
			return fallback;

		return TryNumber( value, out var number, out var meters ) ? number * (meters ? UnitsPerMeter : 1f) : fallback;
	}

	/// <summary>
	/// Whether an ability entry declares that casting it moves its holder: <c>m_AbilityBehaviorsBits</c> carries
	/// CITADEL_ABILITY_BEHAVIOR_MOVEMENT, as 50 of the shipped entries do (the dashes, leaps, charges and the
	/// movement item actives). A movement silence refuses those casts and no others.
	/// </summary>
	public static bool IsMovementAbility( KVObject ability )
		=> ability?.GetStringProperty( "m_AbilityBehaviorsBits" )
			?.Contains( "CITADEL_ABILITY_BEHAVIOR_MOVEMENT", StringComparison.Ordinal ) == true;

	/// <summary>
	/// An ability property the game writes as a speed in metres a second, whatever unit the entry spells: FallSpeedMax
	/// is "0.3m" on drifter_shadow_mark and "1m" on ability_vampirebat_batswarm, but 10 on ability_chessmaster_forkpiece
	/// and 60 on ability_charged_shot, the same field without the suffix.
	/// </summary>
	internal static float AbilitySpeed( KVObject ability, string name, float fallback = 0f )
	{
		if ( ability.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( name ) is not { } property || property["m_strValue"] is not { } value )
			return fallback;

		var text = value.ToString().Trim();
		if ( text.EndsWith( 'm' ) ) text = text[..^1];
		return float.TryParse( text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number )
			? number * UnitsPerMeter : fallback;
	}

	/// <summary>
	/// A property's spirit scale (<c>m_flStatScale</c> on its <c>m_subclassScaleFunction</c>): what one point of
	/// spirit adds to it. Zero for a property the game does not scale, and for the stat types whose scale the data
	/// leaves at zero (every cooldown in this build).
	/// </summary>
	internal static float StatScale( KVObject ability, string name )
	{
		var scale = ability.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( name )?
			.GetSubCollection( "m_subclassScaleFunction" )?.GetFloatProperty( "m_flStatScale", 0 ) ?? 0f;
		return float.IsFinite( scale ) ? scale : 0f;
	}

	/// <summary>A VData number, which is text and may carry the game's meter unit ("1.3m").</summary>
	private static bool TryNumber( KVObject value, out float number, out bool meters )
	{
		var text = value.ToString().Trim();
		meters = text.EndsWith( 'm' );
		if ( meters )
			text = text[..^1];
		return float.TryParse( text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number );
	}

	private static MeleeAttack ReadMeleeAttack( KVObject attack )
	{
		if ( attack is null )
			return null;

		return new MeleeAttack(
			DeadlockCurve.FromKeyValues( attack.GetSubCollection( "m_MovementSpeedCurve" ) ),
			DeadlockCurve.FromKeyValues( attack.GetSubCollection( "m_SpeedBonusCurve" ) ),
			attack.GetFloatProperty( "m_flCooldownOnMiss", 0.75f ),
			attack.GetFloatProperty( "m_flAttackStateTime", 0.5f ),
			attack.GetStringProperty( "m_MeleeSwingParticle" ),
			attack.GetStringProperty( "m_MeleeAttackParticle" ),
			attack.GetStringProperty( "m_strMeleeDashSound" ),
			attack.GetStringProperty( "m_strHitSound" ),
			attack.GetStringProperty( "m_strHitHeroSound" ),
			attack.GetStringProperty( "m_strHitDebrisSound" ) );
	}

	/// <summary>
	/// A weapon ability's primary numbers, from the ability the key names in <c>scripts/abilities.vdata</c>. Every
	/// hero's own weapon and every weapon a swap ability puts in hand (the priest's crossbow, the nurse's needles)
	/// is one of these entries, so the same reading serves both.
	/// </summary>
	private static PrimaryAction ReadPrimary( DeadlockVData abilitiesFile, string primaryKey )
	{
		if ( string.IsNullOrEmpty( primaryKey ) ||
			abilitiesFile?.Get( primaryKey ) is not { } weapon ||
			weapon.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" ) is not { } info )
			return null;

		float Number( string key, float fallback, float min, float max )
		{
			var n = info.GetFloatProperty( key, fallback );
			return float.IsFinite( n ) ? Math.Clamp( n, min, max ) : fallback;
		}
		var bulletDamage = Number( "m_flBulletDamage", 0, 0, 1000 );
		return new PrimaryAction( primaryKey, Number( "m_flCycleTime", .2f, .025f, 10 ),
			(int)Number( "m_iClipSize", 0, 0, 1000 ), Number( "m_flRange", 4000, 1, 50000 ),
			bulletDamage, (int)Number( "m_iBullets", 1, 1, 64 ),
			Number( "m_flDamageFalloffStartRange", 0, 0, 50000 ), Number( "m_flDamageFalloffEndRange", 0, 0, 50000 ),
			Number( "m_flDamageFalloffEndScale", 1, 0, 1 ), info.GetStringProperty( "m_szMuzzleFlashEffectName" ) )
		{
			Damage = bulletDamage,
			ReloadDuration = Number( "m_reloadDuration", 1.5f, 0, 60 ),
			ReloadMoveSpeed = Number( "m_flReloadMoveSpeed", 10000, 0, 10000 ),
			Spread = Number( "m_Spread", 0, 0, 45 ),
			ScatterOffsets = ReadScatterOffsets( info ),
			BurstCount = (int)Number( "m_iBurstShotCount", 1, 1, 32 ),
			IntraBurst = Number( "m_flIntraBurstCycleTime", 0, 0, 2 ),
			SpreadPenaltyPerShot = Number( "m_flShootSpreadPenaltyPerShot", 0, 0, 45 ),
			SpreadPenaltyDecay = Number( "m_flShootSpreadPenaltyDecay", 0, 0, 100 ),
			SpreadPenaltyDecayDelay = Number( "m_flShootSpreadPenaltyDecayDelay", 0, -1, 10 ),
			AimSpreadPenalty = ReadAimSpread( info ),
			FirstShotPerfect = info.GetBooleanProperty( "m_bFirstShotPerfectAccuracy" ),
			SpreadOnFirstPellet = info.GetBooleanProperty( "m_bApplySpreadToFirstPellet" ),
			SpreadPattern = info.GetBooleanProperty( "m_bUsesSpreadPattern" ),
			SplitShots = (int)Number( "m_iSplitShotsMax", 1, 1, 16 ),
			SplitShotAngles = Number( "m_flSplitShotAngles", 0, 0, 180 ),
			SemiAuto = info.GetBooleanProperty( "m_bIsSemiAuto" ),
			FireOnRelease = info.GetBooleanProperty( "m_bSemiAutoFireOnRelease" ),
			CanCrit = info.GetBooleanProperty( "m_bCanCrit", true ),
			CritStart = Number( "m_flCritBonusStart", 1, 1, 10 ),
			CritEnd = Number( "m_flCritBonusEnd", 1, 1, 10 ),
			CritStartRange = Number( "m_flCritBonusStartRange", 0, 0, 50000 ),
			CritEndRange = Number( "m_flCritBonusEndRange", 0, 0, 50000 ),
			CritNpcBonus = Number( "m_flCritBonusAgainstNPCs", 0, 0, 10 ),
			WhizSound = info.GetStringProperty( "m_strBulletWhizSound" ),
			WhizDistance = Number( "m_flBulletWhizDistance", 0, 0, 2000 ),
			LocalImpactSound = info.GetStringProperty( "m_strLocalPlayerBulletImpactSound" ),
			TracerParticle = info.GetStringProperty( "m_szBulletTravelTracerParticle" ),
			SelfTracerParticle = info.GetStringProperty( "m_szSelfBulletTravelTracerParticle" ),
			ImpactParticle = info.GetStringProperty( "m_strWeaponImpactEffect" ),
			ImpactSound = info.GetStringProperty( "m_strBulletImpactSound" ),
			ImpactEffects = ReadImpactEffects( info ),
			ShootMoveSpeedPercent = Number( "m_flShootMoveSpeedPercent", 1, 0, 1 ),
			CanZoom = info.GetBooleanProperty( "m_bCanZoom" ),
			ZoomFov = Number( "m_flZoomFOV", 35, 5, 120 ),
			ZoomInTime = Number( "m_flIronSightsTime", SequenceLerp( weapon, "m_cameraSequenceZoom", .1f ), 0, 2 ),
			ZoomOutTime = SequenceLerp( weapon, "m_cameraSequenceUnZoom", .12f ),
			ZoomInSound = info.GetStringProperty( "m_strZoomInSound" ),
			ZoomOutSound = info.GetStringProperty( "m_strZoomOutSound" ),
			ZoomMoveSpeedPercent = Number( "m_flZoomMoveSpeedPercent", 1, 0, 1 ),
			ScatterYawScale = Number( "m_flScatterYawScale", 1, 0, 64 ),
			ChargesUp = info.GetBooleanProperty( "m_bChargesUp" ),
			ChargeUpTime = Number( "m_flChargeUpTime", 0, 0, 10 ),
			ChargedDamage = Number( "m_flChargedBulletDamage", 0, 0, 1000 ),
			ChargedBulletSpeed = Number( "m_flChargedBulletSpeed", 0, 0, 100000 ),
			ChargedChargePercent = Number( "m_flFireAtChargePercent", 100, 0, 100 ),
			ChargeWaitsForRelease = info.GetBooleanProperty( "m_bChargeWaitForInputRelease" ),
			ChargedTracerParticle = info.GetStringProperty( "m_szChargedBulletTravelTracerParticle" ),
			FalloffBias = Number( "m_flDamageFalloffBias", .5f, 0, 1 ),
			FalloffStartScale = Number( "m_flDamageFalloffStartScale", 1, 0, 1 ),
			VerticalPunch = Number( "m_flVerticalPunch", 0, 0, 30 ),
			HorizontalPunch = Number( "m_flHorizontalPunch", 0, 0, 30 ),
			RecoilRecoverySpeed = Number( "m_flRecoilRecoverySpeed", 6, 0, 60 ),
			BulletSpeed = Number( "m_flBulletSpeed", 0, 0, 100000 ),
			BulletLifetime = Number( "m_flBulletLifetime", 2, 0, 10 ),
			BulletRadius = Number( "m_flBulletRadius", 0, 0, 64 ),
			BulletGravityScale = Number( "m_flBulletGravityScale", 0, 0, 10 ),
			HitOncePerTarget = info.GetBooleanProperty( "m_bHitOnceAcrossAllBullets" ),
			AmmoPerShot = (int)Number( "m_iAmmoConsumedPerShot", 1, 0, 64 ),
			ReloadPerShell = info.GetBooleanProperty( "m_bReloadSingleBullets" ),
			ReloadFirstShellDelay = Number( "m_flReloadSingleBulletsInitialDelay", 0, 0, 60 ),
			ReloadCanCancel = info.GetBooleanProperty( "m_bReloadSingleBulletsAllowCancel" ),
			SpinsUp = info.GetBooleanProperty( "m_bSpinsUp" ),
			MaxSpinCycleTime = Number( "m_flMaxSpinCycleTime", 0, 0, 10 ),
			SpinIncreaseRate = Number( "m_flSpinIncreaseRate", 0, 0, 20 ),
			SpinDecayRate = Number( "m_flSpinDecayRate", 0, 0, 20 ),
			ShootSound = info.GetStringProperty( "m_strShootSound" ),
			FirstShotSound = info.GetStringProperty( "m_strFirstShotSound" ),
			ReloadSound = info.GetStringProperty( "m_strReloadSound" ),
			ReloadEndSound = info.GetStringProperty( "m_strReloadEndSound" ),

			// The nurse's needles are the one weapon the game aims at its own side (m_nAbilityTargetTypes
			// HERO_FRIENDLY | TROOPER_FRIENDLY): what they find there is healed, not hurt.
			HealsAllies = weapon.GetStringProperty( "m_nAbilityTargetTypes" ) is { } targets &&
				targets.Contains( "_FRIENDLY" ) && !targets.Contains( "_ENEMY" ),
		};
	}

	/// <summary>
	/// The primary numbers of any weapon ability by key: what a swap puts in the hero's hands
	/// (<c>citadel_weapon_priest_crossbow</c>, <c>citadel_weapon_nurse_healing_needles</c>). Null: no such weapon.
	/// </summary>
	public static PrimaryAction Weapon( string abilityKey )
		=> ReadPrimary( DeadlockVData.Find( "scripts/abilities.vdata" ), abilityKey );

	/// <summary>
	/// How long an ability's camera sequence takes to move the FOV by its first operation
	/// (m_cameraSequenceZoom/m_cameraSequenceUnZoom's own m_flLerpDuration: 0.1 into the sights, 0.12 back out).
	/// </summary>
	private static float SequenceLerp( KVObject ability, string sequence, float fallback )
	{
		var ops = ability.GetSubCollection( sequence )?.GetArray( "m_vecFOVOperations" );
		if ( ops is not { Count: > 0 } || ops[0] is null )
			return fallback;
		var duration = ops[0].GetFloatProperty( "m_flLerpDuration", fallback );
		return float.IsFinite( duration ) ? Math.Clamp( duration, .0f, 2f ) : fallback;
	}

	/// <summary>
	/// The cone a shot adds while aiming (m_AimingShootSpreadPenalty), which the VData keeps as an interval: the
	/// upper bound is the penalty the shot pays, and a weapon without one adds nothing.
	/// </summary>
	private static float ReadAimSpread( KVObject info )
	{
		var interval = info.GetArray( "m_AimingShootSpreadPenalty" );
		return interval is { Count: > 0 } ? Math.Clamp( interval[^1].ToSingle(), 0f, 45f ) : 0f;
	}

	/// <summary>Each pellet's fixed offset from the aim, in degrees, as (pitch, yaw) pairs.</summary>
	/// <summary>
	/// The weapon's impact per surface (m_mapImpactEffects): each surface's own particle, sound and decal. A surface
	/// that leaves the sound out plays the weapon's; one that names an empty sound is the game's own silence there.
	/// </summary>
	private static IReadOnlyDictionary<string, PrimaryAction.ImpactEffect> ReadImpactEffects( KVObject info )
	{
		if ( info.GetSubCollection( "m_mapImpactEffects" ) is not { Count: > 0 } map )
			return PrimaryAction.NoImpactEffects;

		var effects = new Dictionary<string, PrimaryAction.ImpactEffect>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (surface, entry) in map.Children )
			if ( entry.IsCollection )
				effects[surface] = new PrimaryAction.ImpactEffect( entry.GetStringProperty( "m_strParticle" ),
					entry.GetStringProperty( "m_strSound" ), entry.GetStringProperty( "m_strDecal" ) );

		return effects;
	}

	private static IReadOnlyList<Vector2> ReadScatterOffsets( KVObject info )
	{
		if ( info.GetArray( "m_vecScatterOffsets" ) is not { Count: > 0 } offsets )
			return [];

		return offsets.Select( o => new Vector2( o.Count > 0 ? (float)o[0] : 0f, o.Count > 1 ? (float)o[1] : 0f ) ).ToList();
	}

	private static IReadOnlyList<MantleType> ReadMantleTypes( KVObject mantle )
	{
		if ( !mantle.ContainsKey( "m_vecMantleTypes" ) || mantle.GetArray( "m_vecMantleTypes" ) is not { Count: > 0 } types )
			return null;

		// Times the game leaves out are the defaults its mantle animations are made for.
		return types.Select( x => new MantleType(
			(int)x.GetFloatProperty( "m_flAnimHeight", 64 ),
			x.GetFloatProperty( "m_flMinHeight", 0 ),
			x.GetFloatProperty( "m_flMaxHeight", 64 ),
			x.GetFloatProperty( "m_flVerticalTime", 0.2f ),
			x.GetFloatProperty( "m_flHorizontalTime", 0.2f ) ) ).ToList();
	}
}

/// <summary>
/// How an upgrade tier changes the property it names: on the base value, or on the spirit scale that value grows by.
/// </summary>
public enum UpgradeChange
{
	/// <summary>A flat addition to the base value, in the property's own unit.</summary>
	AddValue,

	/// <summary>A percent addition to the base value (m_eUpgradeType EMultiplyBase, "33.33" is a third more).</summary>
	AddValuePercent,

	/// <summary>A flat addition to the property's spirit scale (EAddToScale): more per point of spirit.</summary>
	AddScale,

	/// <summary>A factor on the property's spirit scale (EMultiplyScale, "1.218672" is 21.9% more per point).</summary>
	MultiplyScale,
}

/// <summary>One line of an upgrade tier: the property it changes and by how much.</summary>
public sealed record PropertyUpgrade( string Property, float Bonus, UpgradeChange Change );

/// <summary>One tier of an ability's upgrade: everything buying that tier changes, applied together.</summary>
public sealed record UpgradeTier( IReadOnlyList<PropertyUpgrade> Upgrades );

/// <summary>
/// A Deadlock curve (<c>m_spline</c> keys with in and out slopes), evaluated as a Hermite spline between its keys.
/// </summary>
public sealed class DeadlockCurve
{
	public static DeadlockCurve Linear { get; } = new( [new( 0, 0, 1, 1 ), new( 1, 1, 1, 1 )] );

	private readonly Key[] keys;

	private readonly record struct Key( float X, float Y, float SlopeIn, float SlopeOut );

	private DeadlockCurve( Key[] keys ) => this.keys = keys;

	/// <summary>
	/// Where the curve's last key is: past it, the curve holds its last value.
	/// </summary>
	public float End => keys[^1].X;

	public static DeadlockCurve FromKeyValues( KVObject curve )
	{
		if ( curve is null || !curve.ContainsKey( "m_spline" ) || curve.GetArray( "m_spline" ) is not { Count: > 0 } spline )
			return null;

		return new DeadlockCurve( spline
			.Select( x => new Key( x.GetFloatProperty( "x" ), x.GetFloatProperty( "y" ), x.GetFloatProperty( "m_flSlopeIncoming" ), x.GetFloatProperty( "m_flSlopeOutgoing" ) ) )
			.OrderBy( x => x.X )
			.ToArray() );
	}

	public float Evaluate( float x )
	{
		if ( x <= keys[0].X )
			return keys[0].Y;

		if ( x >= keys[^1].X )
			return keys[^1].Y;

		var i = 0;
		while ( x > keys[i + 1].X )
			i++;

		var a = keys[i];
		var b = keys[i + 1];
		var width = b.X - a.X;
		if ( width <= 0f )
			return b.Y;

		var t = (x - a.X) / width;
		var t2 = t * t;
		var t3 = t2 * t;

		return (2 * t3 - 3 * t2 + 1) * a.Y + (t3 - 2 * t2 + t) * width * a.SlopeOut + (-2 * t3 + 3 * t2) * b.Y + (t3 - t2) * width * b.SlopeIn;
	}
}

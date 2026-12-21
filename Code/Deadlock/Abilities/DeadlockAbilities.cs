using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Runs a hero's castable abilities: the game's four signature slots from scripts/heroes.vdata's
/// m_mapBoundAbilities, with the casts implemented so far and the rest staying inert. A cast either finishes at
/// once (an area of damage, a road) or runs for a while (a charge, a projectile, a channel);
/// <see cref="DeadlockHero"/> ticks it from <see cref="DeadlockHero.Simulate"/> and hands its movement over while a
/// cast claims it.
/// <para>
/// A slot is cast only when the game casts it. scripts/abilities.vdata says how every ability activates
/// (<c>m_eAbilityActivation</c>), and a passive - Infernus' Afterburn, Abrams' Beefy, Holliday's Crackshot and six
/// more - has no activation at all, so it carries no cast and no cooldown; it runs as a <see cref="DeadlockPassive"/>
/// the hero's events reach.
/// </para>
/// </summary>
public sealed class DeadlockAbilities
{
	private readonly DeadlockHero hero;
	private readonly List<DeadlockAbility> running = [];
	private readonly List<DeadlockPassive> passives = [];
	private object passivesOwner;
	private int passivesRanks;
	private DeadlockAbility movement;

	// The press-to-cast-point window, and the recovery that follows the cast point.
	private Windup waiting;

	// What is left of the last cast's recovery, and whether that entry's own state mask stops the movement keys.
	private float recovering;
	private bool recoveringStopsMovement;

	public DeadlockAbilities( DeadlockHero hero ) => this.hero = hero;

	/// <summary>
	/// The cast worth drawing, if any: the delay from the press to the cast point, else the first running cast with
	/// a length the player is waiting through (a channel's own, or the duration of one whose panel asks for the
	/// game's default cast bar). Null when nothing is casting.
	/// </summary>
	internal (string Name, float Elapsed, float Total, bool Channeling)? CastProgress
	{
		get
		{
			// The game's .cast_delay panel is the channel bar without the hint it reveals for a channel: nothing in
			// this window takes a cancel press.
			if ( waiting is { } delay )
			{
				float total = delay.Ability.CastDelay;
				if ( total > 0f )
					return (delay.Slot?.Data?.GetStringProperty( "m_strName" ) ?? delay.Slot?.Key ?? "",
						total - delay.Left, total, false);
			}

			foreach ( var ability in running )
			{
				if ( ability.CastProgress is { } progress )
					return progress;

				// The game's forced default bar: the ability's own panel asks for the cast bar, so the bar covers
				// the cast's own duration whether or not the cast has a delay or a channel to report.
				float total = ability.ForcedCastBarSeconds;
				if ( ability.ForcesDefaultCastBar && total > 0f )
					return (ability.CastName, Math.Clamp( ability.Ran, 0f, total ), total, false);
			}

			// A passive holding the hero down asks for the same bar over its own window (the revive's countdown,
			// which nothing else on the death screen counts).
			SyncPassives();
			foreach ( var passive in passives )
				if ( passive.BarProgress is { } held )
					return held;

			return null;
		}
	}

	/// <summary>Speed the running casts add to the hero's run while they last (an ice path underfoot).</summary>
	public float MoveSpeedBonus { get; private set; }

	/// <summary>Reach the running casts add to the hero's melee strike (Baba's Bench Run's 2m).</summary>
	internal float MeleeReachBonus
	{
		get
		{
			var total = 0f;
			foreach ( var ability in running ) total += ability.MeleeReachBonus;
			return total;
		}
	}

	/// <summary>Spirit damage the running casts add to a melee strike.</summary>
	internal float MeleeSpiritDamage( bool heavy )
	{
		var total = 0f;
		foreach ( var ability in running ) total += ability.MeleeSpiritDamage( heavy );
		return total;
	}

	/// <summary>The largest non-hero melee lifesteal a running cast holds, in percent.</summary>
	internal float MeleeLifestealNonHeroPercent
	{
		get
		{
			var best = 0f;
			foreach ( var ability in running ) best = MathF.Max( best, ability.MeleeLifestealNonHeroPercent );
			return best;
		}
	}

	public float SprintSpeedBonus { get; private set; }

	/// <summary>Whether a running cast owns the hero's movement this update.</summary>
	public bool ClaimsMovement => movement is not null;

	/// <summary>
	/// Whether the game's cast windows hold the hero from acting: the delay before this cast's ability starts,
	/// and the recovery after it. The hero's action path answers to this from its own file; the movement keys
	/// stay free unless <see cref="CastStopsMovement"/>.
	/// </summary>
	public bool Casting => waiting is not null || recovering > 0f;

	/// <summary>
	/// Whether the hero is held where it stands this update: a recovery window whose own post-cast mask names
	/// MODIFIER_STATE_MOVEMENT_INPUT_DISABLED, or a running channel that cannot move its caster
	/// (<see cref="DeadlockAbility.HoldsCaster"/>). A cast driving the body itself is not held: it moves the hero
	/// from its own <see cref="DeadlockAbility.Move"/>.
	/// </summary>
	public bool CastStopsMovement => movement is null && (recovering > 0f && recoveringStopsMovement || HoldsCaster);

	// Whether a cast still running holds the hero in place.
	private bool HoldsCaster
	{
		get
		{
			foreach ( var ability in running )
				if ( ability.HoldsCaster ) return true;
			return false;
		}
	}

	/// <summary>Health a second the hero's passives regenerate (Abrams' Beefy).</summary>
	public float PassiveHealthRegen
	{
		get
		{
			SyncPassives();
			var total = 0f;
			foreach ( var passive in passives ) total += passive.HealthRegen;
			return total;
		}
	}

	/// <summary>Flat damage the hero's passives add to each weapon hit (Haze's stacks, Necro's steal, Drifter's kills).</summary>
	public float PassiveDamageBonus
	{
		get
		{
			SyncPassives();
			var total = 0f;
			foreach ( var passive in passives ) total += passive.DamageBonus;
			return total;
		}
	}

	/// <summary>Scale the hero's passives put on a weapon hit against one target (Drifter's isolation amp).</summary>
	public float PassiveDamageScale( GameObject target )
	{
		SyncPassives();
		var scale = 1f;
		foreach ( var passive in passives ) scale *= passive.DamageScale( target );
		return scale;
	}

	/// <summary>
	/// The game's scale on the hero's ability damage against a boss, from the casts still running: the lowest
	/// m_flBossDamageScale among them, 1 when nothing is casting. A hit does not say which cast dealt it, so two
	/// casts running at once take the smaller scale.
	/// </summary>
	internal float BossDamageScale
	{
		get
		{
			var scale = 1f;
			foreach ( var ability in running ) scale = MathF.Min( scale, ability.BossDamageScale );
			return scale;
		}
	}

	/// <summary>Scale the hero's passives put on its slide speed (Vyper's Snake Dash).</summary>
	public float PassiveSlideScale
	{
		get
		{
			SyncPassives();
			var scale = 1f;
			foreach ( var passive in passives ) scale *= passive.SlideScale;
			return scale;
		}
	}

	/// <summary>Spirit resist the hero's passives are holding (Necro's stolen resist).</summary>
	public float PassiveTechResist
	{
		get
		{
			SyncPassives();
			var total = 0f;
			foreach ( var passive in passives ) total += passive.TechResist;
			return total;
		}
	}

	/// <summary>A pellet of the hero's weapon struck a unit for the volley's summed damage.</summary>
	public void NotifyPrimaryHit( GameObject target, float damage, bool headshot )
	{
		if ( target is null ) return;
		SyncPassives();
		for ( var i = 0; i < passives.Count; i++ )
			passives[i].OnPrimaryHit( target, damage, headshot );
	}

	/// <summary>
	/// The hero took damage, after its resists. The passives hear the number alone (their riders are untargeted); a
	/// running cast hears the hit itself, which is what a deflection needs.
	/// </summary>
	public void NotifyDamaged( float damage, DamageInfo hit )
	{
		SyncPassives();
		for ( var i = 0; i < passives.Count; i++ )
			passives[i].OnDamaged( damage );
		for ( var i = 0; i < running.Count; i++ )
			running[i].OnDamaged( damage, hit );
	}

	/// <summary>One of the hero's melee strikes landed on <paramref name="victim"/>.</summary>
	public void NotifyMeleeHit( GameObject victim, bool heavy )
	{
		if ( victim is null ) return;
		for ( var i = 0; i < running.Count; i++ )
			running[i].OnMeleeHit( victim, heavy );
	}

	/// <summary>The hero's parry caught a hit, which a deflected blow never reaches <see cref="NotifyDamaged"/> for.</summary>
	public void NotifyParried()
	{
		for ( var i = 0; i < running.Count; i++ )
			running[i].OnParry();
		// A cast driving the hero's movement is still casting, and its own window is open through the dash.
		movement?.OnParry();
	}

	/// <summary>The hero killed a unit.</summary>
	public void NotifyKill( GameObject victim )
	{
		SyncPassives();
		for ( var i = 0; i < passives.Count; i++ )
			passives[i].OnKill( victim );
		DeadlockSkullPickup.Drop( hero, victim );
	}

	/// <summary>
	/// A body the hero killed that is not a hero (a trooper, a camp's creature, an objective): the Jar of the Dead
	/// drops what it is worth, and a passive that pays per kill (the wither's Deadheads) hears the cheaper rider.
	/// </summary>
	public void NotifyNpcKill( GameObject victim )
	{
		SyncPassives();
		for ( var i = 0; i < passives.Count; i++ )
			passives[i].OnNpcKill( victim );
		DeadlockSkullPickup.Drop( hero, victim );
	}

	/// <summary>
	/// The hero was knocked out. True: a passive is holding the knockout and <see cref="HoldRespawn"/> answers for
	/// it; otherwise what could outlive the hero is released.
	/// </summary>
	public bool NotifyDeath()
	{
		var held = false;
		for ( var i = 0; i < passives.Count; i++ )
			held |= passives[i].OnDeath();

		if ( !held ) ReleasePassives();
		return held;
	}

	/// <summary>Advances a held knockout; true keeps the hero down for now.</summary>
	public bool HoldRespawn()
	{
		for ( var i = 0; i < passives.Count; i++ )
			if ( passives[i].HoldRespawn() )
				return true;
		return false;
	}

	/// <summary>
	/// The hero's passives, rebuilt whenever the hero's data changes or a passive slot's rank moves (a bought tier
	/// changes the numbers the passive reads); never built on a client, where the copy would do nothing.
	/// </summary>
	private void SyncPassives()
	{
		if ( !Networking.IsHost ) return;
		if ( hero.Data is null )
		{
			ReleasePassives();
			return;
		}

		if ( ReferenceEquals( passivesOwner, hero.Data ) )
		{
			var ranks = Ranks();
			if ( ranks == passivesRanks ) return;
			passivesRanks = ranks;
			for ( var i = 0; i < passives.Count; i++ )
				passives[i].Retune( hero.SignatureLevel( hero.SlotIndexOf( passives[i].Slot ) ) );
			return;
		}

		ReleasePassives();
		passivesOwner = hero.Data;
		// A slot carries a passive when its ability class maps to one, whether the slot casts or not: the Sand
		// Phantom's slot casts nothing and procs off the hero's bullets.
		foreach ( var slot in hero.Data.Signatures )
			if ( slot is not null && DeadlockPassive.Create( hero, slot ) is { } passive )
				passives.Add( passive );
		passivesRanks = Ranks();

		foreach ( var passive in passives )
			passive.Apply();
	}

	// The ranks of the slots the hero's passives belong to, as a fingerprint the sync compares.
	private int Ranks()
	{
		var ranks = 0;
		for ( var i = 0; i < passives.Count; i++ )
		{
			var slot = hero.SlotIndexOf( passives[i].Slot );
			if ( slot >= 0 ) ranks |= hero.SignatureLevel( slot ) << (slot * 3);
		}
		return ranks;
	}

	private void ReleasePassives()
	{
		foreach ( var passive in passives )
			passive.Release();
		passives.Clear();
		passivesOwner = null;
		passivesRanks = 0;
	}

	/// <summary>
	/// Whether a running cast still takes its slot's key: the Magician's clone, which the caster can trade places
	/// with until its swaps are spent, so the slot stays pressable while its cooldown runs.
	/// </summary>
	public bool Repeats( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return false;
		foreach ( var ability in running )
			if ( ability.TakesRepeat && ability.SlotKey == key ) return true;
		return false;
	}

	/// <summary>
	/// What the repeat hint of a running cast of <paramref name="key"/> reads: the count its own cast reports, or
	/// null when no cast of that slot is live or the cast's repeat has no count to show.
	/// </summary>
	public (string Context, int Left)? RepeatHint( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return null;
		foreach ( var ability in running )
			if ( ability.SlotKey == key && ability.RepeatHint is { } hint ) return hint;
		return null;
	}

	/// <summary>
	/// The modifier a live cast of <paramref name="key"/> draws at the HUD's centre: the entry's own
	/// m_UIRecastModifier names the localisation token it shows and where it shows it, and the cast supplies the
	/// count (the attacks_left context its button hint carries). Null when no cast of the slot is live, when the
	/// entry declares no such modifier, when the modifier draws anywhere but the centre, or when the cast has no
	/// count to show.
	/// </summary>
	public (string Name, int Count)? CentreModifier( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return null;
		foreach ( var ability in running )
		{
			if ( ability.SlotKey != key ) continue;
			var modifier = ability.RecastModifier;
			if ( modifier?.GetStringProperty( "m_eHudDisplayLocation" ) != "DISPLAY_HUD_CENTER" ) return null;
			if ( modifier.GetStringProperty( "m_sLocalizationName" ) is not { Length: > 0 } name ) return null;
			return ability.RepeatHint is { } hint ? (name, hint.Left) : null;
		}
		return null;
	}

	/// <summary>
	/// Hands a press of <paramref name="key"/> to the cast still running; false leaves it to start a new cast, or to
	/// nothing at all.
	/// </summary>
	public bool Repeat( string key, SceneTraceResult aim )
	{
		if ( string.IsNullOrEmpty( key ) ) return false;
		foreach ( var ability in running )
			if ( ability.TakesRepeat && ability.SlotKey == key ) return ability.Repeat( aim );
		return false;
	}

	/// <summary>
	/// Starts a cast of <paramref name="slot"/> at the aimed point. False (a passive slot, no cast for this ability
	/// class, the game's data refusing it, or one already owning the movement) leaves the slot untouched.
	/// </summary>
	public bool Cast( DeadlockHeroData.Slot slot, SceneTraceResult aim )
	{
		if ( hero.Data is null || slot is null || slot.IsPassive || movement is not null || Casting || hero.KnockedOut ) return false;
		var ability = Create( slot );
		if ( ability is null ) return false;

		// The entry's own targeting contract: a cast that takes one unit needs one under the reticle, of a class
		// its m_nAbilityTargetTypes names, and refuses here rather than at its own gate so nothing is spent.
		if ( !ability.LockTarget( aim ) ) return hero.NoteCastRefusal( "no-target" );

		// The cast delay is the animation between the press and the cast point, so the ability starts at the end
		// of it: the entry's own wind-up sound covers the animation and the cast sound plays once, at the cast
		// point. The classes that play the window themselves read the same property and wait it there; the
		// framework waiting it too would run each of them twice.
		if ( !OwnsWindup.Contains( ability.GetType() ) && ability.CastDelay > 0f )
		{
			waiting = new Windup { Ability = ability, Slot = slot, Aim = aim, Left = ability.CastDelay };
			DeadlockMapAudio.PlayEvent( slot.Data?.GetStringProperty( "m_strCastDelaySound" ), hero.GameObject, hero.WorldPosition + Vector3.Up * 48 );
			return true;
		}

		return Dispatch( ability, slot, aim );
	}

	// The press-to-cast-point window: the cast built at the press, its slot and aim, and what is left of the delay.
	private sealed class Windup
	{
		public DeadlockAbility Ability;
		public DeadlockHeroData.Slot Slot;
		public SceneTraceResult Aim;
		public float Left;
	}

	// The cast point: the ability runs, its cast sound plays and its recovery window opens.
	private bool Dispatch( DeadlockAbility ability, DeadlockHeroData.Slot slot, SceneTraceResult aim )
	{
		if ( !ability.Cast( aim ) ) return false;
		DeadlockMapAudio.PlayEvent( slot.CastSound, hero.GameObject, hero.WorldPosition + Vector3.Up * 48 );
		recovering = ability.Recovery;
		recoveringStopsMovement = ability.RecoveryStopsMovement;
		// The post-cast mask's other states: the recovery always runs its whole length, so one apply covers it
		// (ability_artist_homingbrush and ability_vampirebat_steallife shut the weapon down for it).
		ability.HoldCastStates( "m_bitsPostCastEnabledStateMask", recovering );

		if ( ability.ClaimsMovement )
			movement = ability;
		else
			running.Add( ability );
		return true;
	}

	/// <summary>Runs every cast for one update, after the hero's own actions and before its move.</summary>
	public void Tick( float dt )
	{
		SyncPassives();
		for ( var i = 0; i < passives.Count; i++ )
			passives[i].Tick( dt );

		// The cast delay running out is the cast point. A stun or a knockout before it drops the cast instead:
		// m_bitsInterruptingStates names MODIFIER_STATE_STUNNED on 528 of the 535 entries that carry one.
		if ( waiting is not null )
		{
			if ( hero.KnockedOut || DeadlockStatus.IsStunned( hero.GameObject ) )
			{
				waiting = null;
			}
			else if ( (waiting.Left -= dt) <= 0f )
			{
				var cast = waiting;
				waiting = null;
				Dispatch( cast.Ability, cast.Slot, cast.Aim );
			}
		}

		recovering = MathF.Max( 0f, recovering - dt );

		for ( var i = running.Count - 1; i >= 0; i-- )
		{
			var ability = running[i];
			ability.Ran += dt;
			ability.Tick( dt );
			if ( ability.Finished )
			{
				ability.End();
				ability.StopLoops();
				running.RemoveAt( i );
			}
		}

		if ( movement is not null )
		{
			// A cast that is done driving the hero (the flame dash's dash is over, its fire still burning) hands
			// movement back and burns on as a running cast. It takes this update's tick as it lets go, so a cast
			// hears its own tick once a frame whether or not it holds the movement.
			if ( !movement.Finished && !movement.ClaimsMovement )
			{
				var released = movement;
				movement = null;
				released.Ran += dt;
				released.Tick( dt );
				if ( released.Finished )
				{
					released.End();
					released.StopLoops();
				}
				else
				{
					running.Add( released );
				}
			}
			else
			{
				movement.Ran += dt;
				movement.Tick( dt );
				if ( movement.Finished )
				{
					movement.End();
					movement.StopLoops();
					movement = null;
				}
			}
		}

		// A cast that starts driving more than it did at the cast point takes the movement once the field is free
		// (a lunge released into its dash); the hero's own Move runs it from this same update.
		if ( movement is null )
		{
			for ( var i = 0; i < running.Count; i++ )
			{
				if ( !running[i].ClaimsMovement ) continue;
				movement = running[i];
				running.RemoveAt( i );
				break;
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
		{
			ability.End();
			ability.StopLoops();
		}
		running.Clear();
		movement?.End();
		movement?.StopLoops();
		movement = null;
		waiting = null;
		recovering = 0f;
		recoveringStopsMovement = false;
		MoveSpeedBonus = SprintSpeedBonus = 0f;
	}

	// The casts that play the game's cast delay themselves, each from its own read of AbilityCastDelay. A class
	// that starts reading it belongs here, or its window runs twice.
	private static readonly HashSet<Type> OwnsWindup =
	[
		typeof( DeadlockAbilityAffliction ),
		typeof( DeadlockAbilityAirlift ),
		typeof( DeadlockAbilityBatSwarm ),
		typeof( DeadlockAbilityBulletFlurry ),
		typeof( DeadlockAbilityChargedShot ),
		typeof( DeadlockAbilityCloneTurret ),
		typeof( DeadlockAbilityDazzlingOrb ),
		typeof( DeadlockAbilityDeadpackUltimate ),
		typeof( DeadlockAbilityDeathSlam ),
		typeof( DeadlockAbilityDownStrike ),
		typeof( DeadlockAbilityFencerUltimate ),
		typeof( DeadlockAbilityGooBowlingBall ),
		typeof( DeadlockAbilityHealingSlash ),
		typeof( DeadlockAbilityHelpingHands ),
		typeof( DeadlockAbilityLockDown ),
		typeof( DeadlockAbilityPlasmaFlux ),
		typeof( DeadlockAbilityPowerSlash ),
		typeof( DeadlockAbilityProjectMind ),
		typeof( DeadlockAbilityRestorativeGoo ),
		typeof( DeadlockAbilityRiotProtocol ),
		typeof( DeadlockAbilityRocketeer ),
		typeof( DeadlockAbilityScorn ),
		typeof( DeadlockAbilitySigil ),
		typeof( DeadlockAbilityStaticCharge ),
		typeof( DeadlockAbilityStomp ),
		typeof( DeadlockAbilityStoneForm ),
		typeof( DeadlockAbilityZone ),
	];

	// The implemented casts, by the ability class the game's VData names. A class without one stays inert:
	// no cast, no cooldown.
	private static readonly Dictionary<string, Func<DeadlockHero, DeadlockHeroData.Slot, DeadlockAbility>> Casts =
		new( StringComparer.Ordinal )
		{
			["citadel_ability_bull_charge"] = static ( hero, slot ) => new DeadlockAbilityCharge( hero, slot ),
			["citadel_ability_bull_leap"] = static ( hero, slot ) => new DeadlockAbilityLeap( hero, slot ),
			["citadel_ability_bull_heal"] = static ( hero, slot ) => new DeadlockAbilitySacrifice( hero, slot ),
			["ability_icepath"] = static ( hero, slot ) => new DeadlockAbilityIcePath( hero, slot ),
			["ability_ice_grenade"] = static ( hero, slot ) => new DeadlockAbilityGrenade( hero, slot ),
			["ability_blood_bomb"] = static ( hero, slot ) => new DeadlockAbilityBloodBomb( hero, slot ),
			["citadel_ability_card_toss"] = static ( hero, slot ) => new DeadlockAbilityCardToss( hero, slot ),
			["viscous_goo_grenade"] = static ( hero, slot ) => new DeadlockAbilityGooGrenade( hero, slot ),
			["ability_viper_debuffdagger"] = static ( hero, slot ) => new DeadlockAbilityDebuffDagger( hero, slot ),
			["ability_icebeam"] = static ( hero, slot ) => new DeadlockAbilityIceBeam( hero, slot ),
			["ability_ice_dome"] = static ( hero, slot ) => new DeadlockAbilityIceDome( hero, slot ),
			["citadel_ability_chrono_pulse_grenade"] = static ( hero, slot ) => new DeadlockAbilityChronoPulseGrenade( hero, slot ),
			["citadel_ability_tengu_urn"] = static ( hero, slot ) => new DeadlockAbilityStoneSquall( hero, slot ),
			["citadel_ability_lightning_ball"] = static ( hero, slot ) => new DeadlockAbilityBallLightning( hero, slot ),
			["citadel_ability_storm_cloud"] = static ( hero, slot ) => new DeadlockAbilityStormCloud( hero, slot ),
			["citadel_ability_sticky_bomb"] = static ( hero, slot ) => new DeadlockAbilityStickyBomb( hero, slot ),
			["citadel_ability_bebop_laser_beam"] = static ( hero, slot ) => new DeadlockAbilityLaserBeam( hero, slot ),
			["citadel_ability_nikuman"] = static ( hero, slot ) => new DeadlockAbilityNikuman( hero, slot ),
			["ability_life_drain"] = static ( hero, slot ) => new DeadlockAbilityLifeDrain( hero, slot ),
			["citadel_ability_self_vacuum"] = static ( hero, slot ) => new DeadlockAbilitySelfVacuum( hero, slot ),
			["ability_sleep_dagger"] = static ( hero, slot ) => new DeadlockAbilitySleepDagger( hero, slot ),
			["ability_flame_dash"] = static ( hero, slot ) => new DeadlockAbilityFlameDash( hero, slot ),
			["ability_fire_bomb"] = static ( hero, slot ) => new DeadlockAbilityFireBomb( hero, slot ),
			["ability_warden_crowd_control"] = static ( hero, slot ) => new DeadlockAbilityCrowdControl( hero, slot ),
			["citadel_ability_lash_down_strike"] = static ( hero, slot ) => new DeadlockAbilityDownStrike( hero, slot ),
			["ability_lash_flog"] = static ( hero, slot ) => new DeadlockAbilityFlog( hero, slot ),
			["citadel_ability_power_slash"] = static ( hero, slot ) => new DeadlockAbilityPowerSlash( hero, slot ),
			["citadel_ability_healing_slash"] = static ( hero, slot ) => new DeadlockAbilityHealingSlash( hero, slot ),
			["ability_bookworm_aoemagic"] = static ( hero, slot ) => new DeadlockAbilityBlindingLight( hero, slot ),
			["ability_warden_lock_down"] = static ( hero, slot ) => new DeadlockAbilityLockDown( hero, slot ),
			["citadel_ability_fissure_wall"] = static ( hero, slot ) => new DeadlockAbilityFissureWall( hero, slot ),
			["citadel_ability_mobile_resupply"] = static ( hero, slot ) => new DeadlockAbilityResupply( hero, slot ),
			["citadel_ability_static_charge"] = static ( hero, slot ) => new DeadlockAbilityStaticCharge( hero, slot ),
			["ability_warden_riot_protocol"] = static ( hero, slot ) => new DeadlockAbilityRiotProtocol( hero, slot ),
			["ability_warden_high_alert"] = static ( hero, slot ) => new DeadlockAbilityHighAlert( hero, slot ),
			["ability_baba_bench_run"] = static ( hero, slot ) => new DeadlockAbilityBenchRun( hero, slot ),
			["citadel_ability_shiv_dash"] = static ( hero, slot ) => new DeadlockAbilityShivDash( hero, slot ),
			["citadel_ability_nano_dash"] = static ( hero, slot ) => new DeadlockAbilityNanoDash( hero, slot ),
			["shadow_pulse"] = static ( hero, slot ) => new DeadlockAbilityShadowPulse( hero, slot ),
			["ability_intimidate"] = static ( hero, slot ) => new DeadlockAbilityScorn( hero, slot ),
			["citadel_ability_tengu_stone_form"] = static ( hero, slot ) => new DeadlockAbilityStoneForm( hero, slot ),
			["synth_pulse"] = static ( hero, slot ) => new DeadlockAbilitySynthPulse( hero, slot ),
			["ability_viper_petrifybola"] = static ( hero, slot ) => new DeadlockAbilityPetrifyBola( hero, slot ),
			["priest_flashbang"] = static ( hero, slot ) => new DeadlockAbilityFlashbang( hero, slot ),
			["ability_doorman_bomb"] = static ( hero, slot ) => new DeadlockAbilityBellBomb( hero, slot ),
			["ability_familiar_ability02"] = static ( hero, slot ) => new DeadlockAbilityPillow( hero, slot ),
			["ability_chessmaster_throwbishop"] = static ( hero, slot ) => new DeadlockAbilityThrowBishop( hero, slot ),
			["ability_baba_hexing_brew"] = static ( hero, slot ) => new DeadlockAbilityHexingBrew( hero, slot ),
			["ability_nano_catform"] = static ( hero, slot ) => new DeadlockAbilityCatForm( hero, slot ),
			["ability_power_jump"] = static ( hero, slot ) => new DeadlockAbilityPowerJump( hero, slot ),
			["ability_fencer_lunge"] = static ( hero, slot ) => new DeadlockAbilityLunge( hero, slot ),
			["ability_fencer_throwblade"] = static ( hero, slot ) => new DeadlockAbilitySigil( hero, slot ),
			["mirage_tornado"] = static ( hero, slot ) => new DeadlockAbilityTornado( hero, slot ),
			["ability_vampirebat_steallife"] = static ( hero, slot ) => new DeadlockAbilityStealLife( hero, slot ),
			["ability_priest_knockback"] = static ( hero, slot ) => new DeadlockAbilityKnockback( hero, slot ),
			["ability_unicorn_radiantblast"] = static ( hero, slot ) => new DeadlockAbilityRadiantBlast( hero, slot ),
			["drifter_blood_blast"] = static ( hero, slot ) => new DeadlockAbilityBloodBlast( hero, slot ),
			["citadel_ability_stomp"] = static ( hero, slot ) => new DeadlockAbilityStomp( hero, slot ),
			["ability_throw_sand"] = static ( hero, slot ) => new DeadlockAbilityThrowSand( hero, slot ),
			["ability_burrow"] = static ( hero, slot ) => new DeadlockAbilityBurrow( hero, slot ),
			["ability_nurse_fear"] = static ( hero, slot ) => new DeadlockAbilityFear( hero, slot ),
			["citadel_ability_lash_ultimate"] = static ( hero, slot ) => new DeadlockAbilityDeathSlam( hero, slot ),
			["citadel_ability_shieldedsentry"] = static ( hero, slot ) => new DeadlockAbilitySentry( hero, slot ),
			["citadel_ability_tangotether"] = static ( hero, slot ) => new DeadlockAbilityTangoTether( hero, slot ),
			["citadel_ability_tengu_airlift"] = static ( hero, slot ) => new DeadlockAbilityAirlift( hero, slot ),
			["citadel_ability_flying_strike"] = static ( hero, slot ) => new DeadlockAbilityFlyingStrike( hero, slot ),
			["ability_infinity_slash"] = static ( hero, slot ) => new DeadlockAbilityInfinitySlash( hero, slot ),
			["priest_beartrap"] = static ( hero, slot ) => new DeadlockAbilityBearTrap( hero, slot ),
			["ability_bookworm_dragonfire"] = static ( hero, slot ) => new DeadlockAbilityDragonfire( hero, slot ),
			["citadel_ability_bookworm_knightcharge"] = static ( hero, slot ) => new DeadlockAbilityBookwormKnightCharge( hero, slot ),
			["ability_doorman_doorway"] = static ( hero, slot ) => new DeadlockAbilityDoorway( hero, slot ),
			["ability_doorman_luggage_cart"] = static ( hero, slot ) => new DeadlockAbilityLuggageCart( hero, slot ),
			["ability_doorman_hotel"] = static ( hero, slot ) => new DeadlockAbilityHotel( hero, slot ),
			["ability_fencer_riposte"] = static ( hero, slot ) => new DeadlockAbilityRiposte( hero, slot ),
			["ability_fencer_ultimate"] = static ( hero, slot ) => new DeadlockAbilityFencerUltimate( hero, slot ),
			["ability_familiar_attach"] = static ( hero, slot ) => new DeadlockAbilityTagAlong( hero, slot ),
			["ability_familiar_helpinghands"] = static ( hero, slot ) => new DeadlockAbilityHelpingHands( hero, slot ),
			["ability_familiar_ability01"] = static ( hero, slot ) => new DeadlockAbilityNaptime( hero, slot ),
			["ability_unicorn_prismaticguard"] = static ( hero, slot ) => new DeadlockAbilityPrismaticGuard( hero, slot ),
			["ability_unicorn_luminousstrike"] = static ( hero, slot ) => new DeadlockAbilityLuminousStrike( hero, slot ),
			["ability_unicorn_dazzlingorb"] = static ( hero, slot ) => new DeadlockAbilityDazzlingOrb( hero, slot ),
			["ability_chessmaster_knightbuff"] = static ( hero, slot ) => new DeadlockAbilityKnightBuff( hero, slot ),
			["ability_chessmaster_forkpiece"] = static ( hero, slot ) => new DeadlockAbilityForkPiece( hero, slot ),
			["ability_chessmaster_queen"] = static ( hero, slot ) => new DeadlockAbilityQueen( hero, slot ),
			["ability_nurse_leech_therapy"] = static ( hero, slot ) => new DeadlockAbilityLeechTherapy( hero, slot ),
			["ability_nurse_adrenaline_rush"] = static ( hero, slot ) => new DeadlockAbilityAdrenalineRush( hero, slot ),
			["ability_baba_bubbling_brew"] = static ( hero, slot ) => new DeadlockAbilityBubblingBrew( hero, slot ),
			["ability_baba_ultimate_2"] = static ( hero, slot ) => new DeadlockAbilityPigeonBarrage( hero, slot ),
			["citadel_ability_lash"] = static ( hero, slot ) => new DeadlockAbilityGrapple( hero, slot ),
			["ability_bullet_flurry"] = static ( hero, slot ) => new DeadlockAbilityBulletFlurry( hero, slot ),
			["citadel_ability_projectmind"] = static ( hero, slot ) => new DeadlockAbilityProjectMind( hero, slot ),
			["citadel_ability_psychic_lift"] = static ( hero, slot ) => new DeadlockAbilityPsychicLift( hero, slot ),
			["citadel_ability_chrono_time_wall"] = static ( hero, slot ) => new DeadlockAbilityTimeWall( hero, slot ),
			["citadel_ability_chrono_kinetic_carbine"] = static ( hero, slot ) => new DeadlockAbilityKineticCarbine( hero, slot ),
			["citadel_ability_chrono_swap"] = static ( hero, slot ) => new DeadlockAbilityChronoSwap( hero, slot ),
			["ability_charged_shot"] = static ( hero, slot ) => new DeadlockAbilityChargedShot( hero, slot ),
			["ability_charged_bomb"] = static ( hero, slot ) => new DeadlockAbilityChargedBomb( hero, slot ),
			["ability_immobilize_trap"] = static ( hero, slot ) => new DeadlockAbilityImmobilizeTrap( hero, slot ),
			["ability_guided_arrow"] = static ( hero, slot ) => new DeadlockAbilityGuidedArrow( hero, slot ),
			["citadel_ability_shiv_dagger"] = static ( hero, slot ) => new DeadlockAbilityShivDagger( hero, slot ),
			["citadel_ability_shiv_defer_damage"] = static ( hero, slot ) => new DeadlockAbilityDeferDamage( hero, slot ),
			["citadel_ability_shiv_killing_blow"] = static ( hero, slot ) => new DeadlockAbilityKillingBlow( hero, slot ),
			["viscous_restorative_goo"] = static ( hero, slot ) => new DeadlockAbilityRestorativeGoo( hero, slot ),
			["viscous_telepunch"] = static ( hero, slot ) => new DeadlockAbilityTelepunch( hero, slot ),
			["viscous_goo_bowling_ball"] = static ( hero, slot ) => new DeadlockAbilityGooBowlingBall( hero, slot ),
			["synth_barrage"] = static ( hero, slot ) => new DeadlockAbilityBarrage( hero, slot ),
			["synth_plasma_flux"] = static ( hero, slot ) => new DeadlockAbilityPlasmaFlux( hero, slot ),
			["synth_affliction"] = static ( hero, slot ) => new DeadlockAbilityAffliction( hero, slot ),
			["mirage_fire_beetles"] = static ( hero, slot ) => new DeadlockAbilityFireBeetles( hero, slot ),
			["mirage_sand_phantom"] = static ( hero, slot ) => new DeadlockAbilitySandPhantom( hero, slot ),
			["mirage_teleport"] = static ( hero, slot ) => new DeadlockAbilityMirageTeleport( hero, slot ),
			["ability_explosive_barrel"] = static ( hero, slot ) => new DeadlockAbilityExplosiveBarrel( hero, slot ),
			["ability_bounce_pad"] = static ( hero, slot ) => new DeadlockAbilityBouncePad( hero, slot ),
			["ability_gravity_lasso"] = static ( hero, slot ) => new DeadlockAbilityGravityLasso( hero, slot ),
			["citadel_ability_hornet_chain"] = static ( hero, slot ) => new DeadlockAbilityHornetChain( hero, slot ),
			["citadel_ability_hornet_leap"] = static ( hero, slot ) => new DeadlockAbilityHornetLeap( hero, slot ),
			["citadel_ability_hornet_sting"] = static ( hero, slot ) => new DeadlockAbilityHornetSting( hero, slot ),
			["citadel_ability_hornet_snipe"] = static ( hero, slot ) => new DeadlockAbilityHornetSnipe( hero, slot ),
			["ability_magician_magicbolt"] = static ( hero, slot ) => new DeadlockAbilityMagicBolt( hero, slot ),
			["citadel_ability_turretclone"] = static ( hero, slot ) => new DeadlockAbilityCloneTurret( hero, slot ),
			["ability_magician_animalhexarea"] = static ( hero, slot ) => new DeadlockAbilityAnimalHex( hero, slot ),
			["ability_magician_copyult"] = static ( hero, slot ) => new DeadlockAbilityCopyUlt( hero, slot ),
			["ability_frank_shocktarget2"] = static ( hero, slot ) => new DeadlockAbilityShockTarget( hero, slot ),
			["ability_frank_selfzap"] = static ( hero, slot ) => new DeadlockAbilitySelfZap( hero, slot ),
			["ability_frank_painaura"] = static ( hero, slot ) => new DeadlockAbilityPainAura( hero, slot ),
			["ability_punkgoat_ult"] = static ( hero, slot ) => new DeadlockAbilityPunkgoatSigil( hero, slot ),
			["ability_punkgoat_goatflip"] = static ( hero, slot ) => new DeadlockAbilityGoatFlip( hero, slot ),
			["ability_punkgoat_blasted"] = static ( hero, slot ) => new DeadlockAbilityBlasted( hero, slot ),
			["ability_punkgoat_tether"] = static ( hero, slot ) => new DeadlockAbilityPunkgoatTether( hero, slot ),
			["ability_necro_hauntingskull"] = static ( hero, slot ) => new DeadlockAbilityHauntingSkull( hero, slot ),
			["ability_necro_zombiewall"] = static ( hero, slot ) => new DeadlockAbilityZombieWall( hero, slot ),
			["citadel_ability_necro_gravestone"] = static ( hero, slot ) => new DeadlockAbilityGravestone( hero, slot ),
			["ability_deadpack_chargeblast"] = static ( hero, slot ) => new DeadlockAbilityChargeBlast( hero, slot ),
			["ability_deadpack_rocketeer"] = static ( hero, slot ) => new DeadlockAbilityRocketeer( hero, slot ),
			["ability_deadpack_flamethrower"] = static ( hero, slot ) => new DeadlockAbilityFlameThrower( hero, slot ),
			["ability_deadpack_ultimate"] = static ( hero, slot ) => new DeadlockAbilityDeadpackUltimate( hero, slot ),
			["ability_werewolf_unload_gun2"] = static ( hero, slot ) => new DeadlockAbilityUnloadGun( hero, slot ),
			["ability_werewolf_kickflip"] = static ( hero, slot ) => new DeadlockAbilityKickflip( hero, slot ),
			["ability_werewolf_netshot"] = static ( hero, slot ) => new DeadlockAbilityNetShot( hero, slot ),
			["ability_werewolf_transformation"] = static ( hero, slot ) => new DeadlockAbilityTransformation( hero, slot ),
			["ability_ratking_scrap_grenade"] = static ( hero, slot ) => new DeadlockAbilityScrapGrenade( hero, slot ),
			["ability_ratking_ratnibble"] = static ( hero, slot ) => new DeadlockAbilityRatNibble( hero, slot ),
			["ability_ratking_ratarmor"] = static ( hero, slot ) => new DeadlockAbilityRatArmor( hero, slot ),
			["ability_ratking_standard_bearer"] = static ( hero, slot ) => new DeadlockAbilityStandardBearer( hero, slot ),
			["ability_artist_homingbrush"] = static ( hero, slot ) => new DeadlockAbilityHomingBrush( hero, slot ),
			["ability_artist_rollingprojectile"] = static ( hero, slot ) => new DeadlockAbilityRollingProjectile( hero, slot ),
			["ability_artist_tether"] = static ( hero, slot ) => new DeadlockAbilityArtistTether( hero, slot ),
			["citadel_ability_artist_bamboogrove"] = static ( hero, slot ) => new DeadlockAbilityBambooGrove( hero, slot ),
			["ability_viper_venom"] = static ( hero, slot ) => new DeadlockAbilityVenom( hero, slot ),
			["ability_vampirebat_batblink"] = static ( hero, slot ) => new DeadlockAbilityBatBlink( hero, slot ),
			["ability_vampirebat_batswarm"] = static ( hero, slot ) => new DeadlockAbilityBatSwarm( hero, slot ),
			["drifter_shadow_mark"] = static ( hero, slot ) => new DeadlockAbilityShadowMark( hero, slot ),
			["drifter_darkness"] = static ( hero, slot ) => new DeadlockAbilityDarkness( hero, slot ),
			["ability_incendiary_projectile"] = static ( hero, slot ) => new DeadlockAbilityIncendiary( hero, slot ),
			["ability_power_surge"] = static ( hero, slot ) => new DeadlockAbilityPowerSurge( hero, slot ),
			["ability_blood_shards"] = static ( hero, slot ) => new DeadlockAbilityBloodShards( hero, slot ),
			["ability_health_swap"] = static ( hero, slot ) => new DeadlockAbilityHealthSwap( hero, slot ),
			["citadel_ability_uppercut"] = static ( hero, slot ) => new DeadlockAbilityUppercut( hero, slot ),
			["citadel_ability_hook"] = static ( hero, slot ) => new DeadlockAbilityHook( hero, slot ),
			["citadel_ability_rocket_barrage"] = static ( hero, slot ) => new DeadlockAbilityRocketBarrage( hero, slot ),
			["citadel_ability_void_sphere"] = static ( hero, slot ) => new DeadlockAbilityVoidSphere( hero, slot ),
			["ability_ult_combo"] = static ( hero, slot ) => new DeadlockAbilityUltCombo( hero, slot ),
			["ability_priest_weaponswap"] = static ( hero, slot ) => new DeadlockAbilityWeaponSwap( hero, slot ),
			["ability_nurse_healing_needles"] = static ( hero, slot ) => new DeadlockAbilityWeaponSwap( hero, slot ),
			["ability_bookworm_knightbarrier"] = static ( hero, slot ) => new DeadlockAbilityKnightBarrier( hero, slot ),
			["ability_smoke_bomb"] = static ( hero, slot ) => new DeadlockAbilitySmokeBomb( hero, slot ),
			["citadel_ability_wraith_rapidfire"] = static ( hero, slot ) => new DeadlockAbilityRapidfire( hero, slot ),
			["citadel_ability_nano_clustergrenade"] = static ( hero, slot ) => new DeadlockAbilityClusterGrenade( hero, slot ),
			["citadel_ability_trapper_poisonjar"] = static ( hero, slot ) => new DeadlockAbilityPoisonJar( hero, slot ),
			["ability_trapper_webwall"] = static ( hero, slot ) => new DeadlockAbilityWebWall( hero, slot ),
			["ability_trapper_spidershield"] = static ( hero, slot ) => new DeadlockAbilitySpiderShield( hero, slot ),
			["ability_trapper_spiderjar"] = static ( hero, slot ) => new DeadlockAbilitySpiderWave( hero, slot ),
			["citadel_ability_wrecker_bouldergrenade"] = static ( hero, slot ) => new DeadlockAbilityWreckingBall( hero, slot ),
			["ability_wrecker_salvage"] = static ( hero, slot ) => new DeadlockAbilitySalvage( hero, slot ),
			["ability_scrap_blast"] = static ( hero, slot ) => new DeadlockAbilityScrapBlast( hero, slot ),
			["citadel_ability_wrecker_garbage_suck"] = static ( hero, slot ) => new DeadlockAbilityOverload( hero, slot ),
			["citadel_ability_kali_spinning_blade"] = static ( hero, slot ) => new DeadlockAbilitySpinningBlade( hero, slot ),
			["citadel_ability_kali_disruptive_charge"] = static ( hero, slot ) => new DeadlockAbilityDisruptiveCharge( hero, slot ),
			["ability_kali_dust_storm"] = static ( hero, slot ) => new DeadlockAbilityDustStorm( hero, slot ),
			["ability_kali_trappers_bolo"] = static ( hero, slot ) => new DeadlockAbilityTrappersBolo( hero, slot ),
			["yakuza_shakedown_target"] = static ( hero, slot ) => new DeadlockAbilityShakedown( hero, slot ),
			["yakuza_kobun"] = static ( hero, slot ) => new DeadlockAbilityKobun( hero, slot ),
			["yakuza_protection_racket"] = static ( hero, slot ) => new DeadlockAbilityProtectionRacket( hero, slot ),
			["yakuza_setting_sun"] = static ( hero, slot ) => new DeadlockAbilitySettingSun( hero, slot ),
			["thumper_ability_1"] = static ( hero, slot ) => new DeadlockAbilityBounceShot( hero, slot ),
			["thumper_ability_2"] = static ( hero, slot ) => new DeadlockAbilityBarbedStomp( hero, slot ),
			["thumper_ability_3"] = static ( hero, slot ) => new DeadlockAbilityDrone( hero, slot ),
			["thumper_ability_4"] = static ( hero, slot ) => new DeadlockAbilityCyclone( hero, slot ),
			["cadence_ability_anthem"] = static ( hero, slot ) => new DeadlockAbilityAnthem( hero, slot ),
			["cadence_ability_silencecontraptions"] = static ( hero, slot ) => new DeadlockAbilitySilenceDash( hero, slot ),
			["cadence_ability_lullaby"] = static ( hero, slot ) => new DeadlockAbilityLullaby( hero, slot ),
			["cadence_ability_crescendo"] = static ( hero, slot ) => new DeadlockAbilityCrescendo( hero, slot ),
			["fathom_breach"] = static ( hero, slot ) => new DeadlockAbilityFathomBreach( hero, slot ),
			["fathom_reefdweller_harpoon"] = static ( hero, slot ) => new DeadlockAbilityFathomHarpoon( hero, slot ),
			["fathom_lurkers_ambush"] = static ( hero, slot ) => new DeadlockAbilityFathomAmbush( hero, slot ),
			["citadel_ability_vandal_surge"] = static ( hero, slot ) => new DeadlockAbilityVandalSurge( hero, slot ),
			["citadel_ability_vandal_overflow"] = static ( hero, slot ) => new DeadlockAbilityVandalSurge( hero, slot ),
			["ability_vandal_pillar"] = static ( hero, slot ) => new DeadlockAbilityVandalPillar( hero, slot ),
			["ability_skyrunner_swingline"] = static ( hero, slot ) => new DeadlockAbilitySkyrunnerSwingline( hero, slot ),
			["citadel_ability_skyrunner_magicbeam"] = static ( hero, slot ) => new DeadlockAbilitySkyrunnerMagicBeam( hero, slot ),
			["gunslinger_salvo"] = static ( hero, slot ) => new DeadlockAbilityGunslingerSalvo( hero, slot ),
			["ability_swan_leap"] = static ( hero, slot ) => new DeadlockAbilitySwanLeap( hero, slot ),
			["operative_blindside"] = static ( hero, slot ) => new DeadlockAbilityOperativeBlindside( hero, slot ),
			["operative_umbrella_maneuver"] = static ( hero, slot ) => new DeadlockAbilityOperativeUmbrella( hero, slot ),
			["operative_revelation"] = static ( hero, slot ) => new DeadlockAbilityOperativeRevelation( hero, slot ),
		};

	/// <summary>
	/// Whether the mount has a cast for the slot's ability class; the rest stay inert. A passive slot never has one,
	/// whatever its class: the game gives it no key to press.
	/// </summary>
	public static bool Implements( DeadlockHeroData.Slot slot )
		=> slot?.Kind is { } kind && !slot.IsPassive && Casts.ContainsKey( kind );

	// The classes the player has pressed and the log has named, so each one is named once rather than once per press.
	private static readonly HashSet<string> namedMissing = new( StringComparer.Ordinal );

	/// <summary>
	/// Whether the game binds the slot a key the mount cannot answer: a class with no cast in the table, on a slot
	/// that is not a passive. The row draws it unavailable, the press refuses it and no unlock or point goes into it.
	/// </summary>
	public static bool MissingCast( DeadlockHeroData.Slot slot )
		=> slot is { IsPassive: false } && !Implements( slot );

	/// <summary>
	/// Names the class in the log the first time a player presses a key it cannot answer: the slot draws unavailable
	/// and refuses the press, so this says which ability the mount has no cast for and that it costs nothing.
	/// </summary>
	public static void NameMissingCast( DeadlockHeroData.Slot slot )
	{
		if ( slot is not { Key: { } key, Kind: { } kind } || !namedMissing.Add( kind ) ) return;
		Log.Info( $"{key}: no cast for {kind} in the mount, so the ability is unavailable and takes no ability points." );
	}

	/// <summary>
	/// The cast a slot's ability class makes, run by the hero it is given; null for a class the mount has no cast for.
	/// The framework runs its own slots this way; a cast that copies another hero's ability builds theirs.
	/// </summary>
	internal static DeadlockAbility Create( DeadlockHero hero, DeadlockHeroData.Slot slot )
		=> Implements( slot ) ? Casts[slot.Kind]( hero, slot ) : null;

	private DeadlockAbility Create( DeadlockHeroData.Slot slot ) => Create( hero, slot );
}

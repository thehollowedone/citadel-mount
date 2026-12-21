using System;
using Sandbox.Npcs;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	public static Func<(string Name, string Title)[]> AvailableHeroes { get; set; }

	// Two weapons, two magazines: the alternative weapon keeps its own clip, so putting it away and taking it out
	// again finds the rounds it had left. The weapon in hand is the one Remaining reads.
	private int primaryClip, secondaryClip;

	/// <summary>The rounds left in the clip of the weapon in hand.</summary>
	public int Remaining
	{
		get => AltWeaponHeld ? secondaryClip : primaryClip;
		private set
		{
			if ( AltWeaponHeld ) secondaryClip = value;
			else primaryClip = value;
		}
	}

	public float ReloadTime { get; private set; }
	public int PrimaryUses { get; private set; }
	public float BridgeStat( string stat ) => DeadlockBridgeBonus.For( GameObject, stat );
	/// <summary>The weapon's mouth, falling back to the eye where it is held.</summary>
	private Vector3 Muzzle => MuzzleAttachment is { } muzzle
		? muzzle.Position
		: WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );

	/// <summary>
	/// The hero model's gun-FX attachment, <c>muzzle_fx</c> on 43 of the 44 released hero models, and <c>muzzle</c> on a
	/// weapon model carried on its own. A hero with neither keeps the eye.
	/// </summary>
	private Transform? MuzzleAttachment => !body.IsValid() ? null
		: body.GetAttachment( "muzzle_fx" ) ?? body.GetAttachment( "muzzle" );

	/// <summary>What the weapon's clip holds with the gear's own clip bonuses on it.</summary>
	private int CapacityOf( DeadlockHeroData.PrimaryAction weapon )
	{
		var capacity = weapon?.Capacity ?? 0;
		if ( capacity <= 0 ) return 0;
		return (int)MathF.Ceiling( Math.Max( 1, capacity + GearClipBonus ) *
			(1 + (GearClipPercent + BridgeStat( "MODIFIER_VALUE_AMMO_CLIP_SIZE_PERCENT" )) * .01f) );
	}

	/// <summary>What the clip of the weapon in hand holds.</summary>
	public int LoadedCapacity => CapacityOf( Primary );
	private float actionDelay;
	private readonly float[] signatureTimers = new float[4];

	// How far a spin-up weapon's barrel has wound up, 0 to 1, shortening its cycle toward m_flMaxSpinCycleTime.
	private float spin;

	// Whether the trigger was held for the last shot: a pull's first shot has its own cue (m_strFirstShotSound).
	private bool heldFire;

	// Whether Reload was down at the last update, so the press inside a running reload is the item's own moment rather
	// than a second reload, and how long that reload takes, so the item's section can be placed as a share of it.
	private bool heldReload;
	private float reloadLength;

	// How far through the reload in progress, 0 to 1: the share Active Reload's section is placed in.
	private float ReloadProgress => reloadLength > 0f ? Math.Clamp( 1f - ReloadTime / reloadLength, 0f, 1f ) : 0f;

	// The weapon's live cone penalty in degrees and how long it has been since the last shot: the penalty holds
	// for the weapon's decay delay and only then narrows (m_flShootSpreadPenaltyDecayDelay).
	private float bloom;
	private float quietTime;

	// How far a spiral spread pattern has turned, so each pellet and each shot walks on around the cone.
	private float spreadTurn;

	// How far a charged weapon has wound its round up, 0 to 1 of m_flChargeUpTime, and whether the alternative
	// weapon was the one in hand last update (its button coming up puts the primary back).
	private float charge;
	private bool hadAlt;

	// The weapon whose zoom cue last played, so the cue follows the weapon that was zoomed even if another comes up.
	private DeadlockHeroData.PrimaryAction zoomCuedWeapon;
	private bool zoomCued;
	private float zoomFraction;

	/// <summary>A pellet in flight: the weapon's own speed carries it, and its lifetime's end fades it.</summary>
	private sealed class Bullet
	{
		public Vector3 Origin, Position, Velocity;
		public float Damage, Life, Range;

		/// <summary>What the buffs add to a hit as spirit damage, kept apart so it answers spirit resist, not bullets.</summary>
		public float Magic;
		public DeadlockHeroData.PrimaryAction Weapon;

		/// <summary>The speed the round flies at and the trail it leaves, when the weapon's charged round states its own.</summary>
		public float Speed;
		public string Tracer;

		/// <summary>Whether the round has already whizzed past the local hero, so the cue plays once.</summary>
		public bool Whizzed;

		/// <summary>The weapon's mouth the round left from, where its tracer starts.</summary>
		public Vector3 TracerFrom;

		/// <summary>The pull's victims, when the weapon damages any one of them once across all its pellets.</summary>
		public HashSet<Component.IDamageable> Found;
	}

	private readonly List<Bullet> bullets = [];

	/// <summary>One victim's share of a pull: its damage, the buffs' spirit part, where the last pellet landed,
	/// whether any of its pellets was a crit or found a head box, and the impact cue the shooter hears.</summary>
	private struct Hit
	{
		public float Damage, Magic;
		public Vector3 Point;
		public bool Crit, Head;
		// The nearest pellet's travel, which is the range a close-range proc measures.
		public float Distance;
		public DeadlockHeroData.PrimaryAction Weapon;
	}

	// The bullets that found a victim this update, gathered per victim so a pull reads as one hit.
	private readonly Dictionary<Component.IDamageable, Hit> hits = [];

	// The friendly units this pull's pellets found, healed once per pull however many of them landed.
	private readonly Dictionary<Component.IDamageable, (float Heal, Vector3 Point)> allyHits = [];

	// A charged slot (the game's AbilityCharges) holds its charges and recharges one every
	// AbilityCooldownBetweenCharge; uncharged slots just run their cooldown timer. The gear's BonusAbilityCharges
	// adds to the cap (Extra Charge, Rapid Recharge), which makes a single-charge slot a charged one.
	private readonly int[] signatureCharges = new int[4];
	private readonly float[] signatureRecharges = new float[4];
	// The charge cap each slot had on the last gear recalculation, so a bought charge is handed over once.
	private readonly int[] lastChargeCaps = new int[4];

	/// <summary>
	/// Whether the slot's readiness is a resource pool's rather than a charge's: its entry carries
	/// m_mapAbilityProperties' AbilityChargesConditionally, so its AbilityCharges are quarters of that pool (the
	/// jar's 4 over ResourceCost 120) and no cast can be counted off them. The arrays above never move for it.
	/// </summary>
	private static bool PoolGated( DeadlockHeroData.Slot skill )
		=> skill?.Data?.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( "AbilityChargesConditionally" ) is not null;

	/// <summary>
	/// Whether the pool that pays a gated slot covers a cast now: the jar's parts, which its own cast reads
	/// (<see cref="DeadlockSkullParts.Full"/>). A gated slot whose pool is the hero's resource is answered by
	/// <see cref="ResourceAllows"/> instead, so here it passes.
	/// </summary>
	private bool PoolCovers( DeadlockHeroData.Slot skill )
		=> skill.Key != DeadlockSkullParts.JarKey || DeadlockSkullParts.Of( this ) is { Full: true };

	/// <summary>
	/// The slot's charges at the rank it is trained to, with the gear's own extra charges folded in (the game's
	/// MODIFIER_VALUE_BONUS_ABILITY_CHARGES). AbilityCharges is one of the properties an upgrade tier raises, so a
	/// rank-1 read here would make those tiers dead.
	/// </summary>
	private int ChargesOf( DeadlockHeroData.Slot skill )
	{
		if ( skill is null )
			return 1;

		var rank = Math.Max( 1, SignatureLevel( Array.IndexOf( Data?.Signatures?.ToArray() ?? [], skill ) ) );
		var ranked = rank > 1 ? skill.At( rank ) : skill;
		return Math.Max( 1, ranked.Charges + (int)MathF.Round( MathF.Max( 0f, GearAbilityCharges ) ) );
	}

	/// <summary>
	/// The gap before a spent charge comes back: the slot's AbilityCooldownBetweenCharge at its rank (its cooldown when
	/// it states no interval), shortened by Rapid Recharge's CooldownBetweenChargeReduction.
	/// </summary>
	private float ChargeGapOf( int index, DeadlockHeroData.Slot skill )
	{
		var gap = skill.Charges > 1 ? skill.ChargeIntervalAt( SignatureLevel( index ), TechPower ) : skill.CooldownAt( SignatureLevel( index ), TechPower );
		return MathF.Max( 0f, gap * (1f - Math.Clamp( GearChargeInterval, -100f, 90f ) * .01f) );
	}

	// Ability progress: the level curve pays ability unlocks (one trains a slot) and ability points (each buys an
	// upgrade tier); the hero keeps what is left of each, and the four ranks ride one int at three bits a slot.
	[Sync( SyncFlags.FromHost )] public int AbilityPoints { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AbilityUnlocks { get; private set; }
	[Sync( SyncFlags.FromHost )] private int SlotRanks { get; set; }
	private int spentPoints, spentUnlocks;

	/// <summary>Return true only when the host mode accepted and applied the requested ability.</summary>
	public Func<DeadlockHeroData.Slot, SceneTraceResult, bool> ActivateSignature { get; set; }

	/// <summary>
	/// The gate that refused the frame's slot press, as a short token, or empty when the press cast. A press the
	/// hero swallows leaves no other trace: no cooldown, no cast, no bar.
	/// </summary>
	internal string CastRefusal { get; private set; } = "";

	/// <summary>Names a refusal and answers false, so a cast can refuse at its own gate in the same breath.</summary>
	internal bool NoteCastRefusal( string why )
	{
		CastRefusal = why;
		return false;
	}

	private void RefuseCast( string why )
	{
		if ( input.Signature is >= 1 and <= 4 ) CastRefusal = why;
	}

	public bool SelectHero( string choice )
	{
		if ( IsProxy || !Networking.IsHost || string.IsNullOrWhiteSpace( choice ) || AvailableHeroes is null ) return false;
		var options = AvailableHeroes();
		var match = options.FirstOrDefault( h => string.Equals( h.Name, choice, StringComparison.OrdinalIgnoreCase ) );
		if ( match.Name is null )
		{
			var titles = options.Where( h => string.Equals( h.Title, choice, StringComparison.OrdinalIgnoreCase ) ).Take( 2 ).ToArray();
			if ( titles.Length != 1 ) return false;
			match = titles[0];
		}
		if ( Hero == match.Name && Data?.Name == Hero ) return true;
		if ( DeadlockHeroData.Load( match.Name ) is null ) return false;
		Hero = match.Name;
		if ( controller is not null ) LoadHero();
		return true;
	}

	private void ResetActions()
	{
		actionDelay = ReloadTime = 0;
		PrimaryUses = 0;
		burstShots = 0;
		heldFire = false;
		heldReload = false;
		reloadLength = 0f;
		charge = 0f;
		hadAlt = false;
		zoomCued = false;
		zoomCuedWeapon = null;
		zoomFraction = 0f;
		recoilPitch = recoilYaw = spin = 0f;
		bloom = quietTime = spreadTurn = 0f;
		parry.Clear();
		primaryClip = CapacityOf( Data?.Primary );
		secondaryClip = CapacityOf( Data?.Secondary );
		bullets.Clear();
		hits.Clear();
		Array.Clear( signatureTimers );
		Array.Clear( signatureRecharges );
		ResetResource();
		for ( var i = 0; i < signatureCharges.Length; i++ )
			signatureCharges[i] = Data?.Signatures is { Count: 4 } signatures && signatures[i] is { } slot ? ChargesOf( slot ) : 1;
	}

	/// <summary>The hero's own casting, when no host mode brings its own.</summary>
	private bool CastSignature( DeadlockHeroData.Slot skill, SceneTraceResult aim ) => abilities?.Cast( skill, aim ) ?? false;

	/// <summary>Resolve the reticle from the shoulder, then enforce the actor's own line of sight.</summary>
	public SceneTraceResult Aim( float range )
	{
		var rotation = EyeAngles.ToRotation();
		var eye = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
		var distance = float.IsFinite( range ) ? Math.Clamp( range, 1, 50000 ) : 1;
		var shoulder = Scene.Trace.Ray( eye, eye + rotation.Right * CameraShoulder ).Radius( 8 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run().EndPosition;
		var point = Scene.Trace.Ray( shoulder, shoulder + rotation.Forward * distance )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run().EndPosition;
		var delta = point - eye;
		return Scene.Trace.Ray( eye, eye + delta.Normal * MathF.Min( delta.Length + 1, distance ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger" ).Run();
	}

	private void UpdateActions( float dt )
	{
		if ( IsProxy || !Networking.IsHost || Scene.IsEditor || !float.IsFinite( dt ) ) return;
		if ( input.Signature is >= 1 and <= 4 ) CastRefusal = "";
		TickWeaponSwap();
		TickWeaponBuffs( dt );
		TickMoveBuffs( dt );
		TickStealth();
		TickResource( dt );
		TickZoomCue();
		if ( bot is { BotEnabled: true } ) SpendForBot();
		// The game's trainorupgradeability: the key names a slot, and the slot takes whatever it can - the
		// unlock while it is untrained, otherwise the next tier's points. A cast in flight does not hold it.
		if ( input.SignatureUpgrade is >= 1 and <= 4 )
			TrainOrUpgradeSignature( input.SignatureUpgrade - 1 );
		actionDelay = MathF.Max( 0, actionDelay - dt );
		for ( int i = 0; i < signatureTimers.Length; i++ )
		{
			signatureTimers[i] = FastCooldowns ? 0 : MathF.Max( 0, signatureTimers[i] - dt );
			if ( FastCooldowns )
			{
				signatureCharges[i] = Data?.Signatures is { Count: 4 } all && all[i] is { } slot ? ChargesOf( slot ) : 1;
				continue;
			}
			if ( Data?.Signatures is not { Count: 4 } signatures || signatures[i] is not { } charged || PoolGated( charged ) ||
				signatureCharges[i] >= ChargesOf( charged ) )
				continue;
			signatureRecharges[i] -= dt;
			if ( signatureRecharges[i] > 0 ) continue;
			signatureCharges[i]++;
			signatureRecharges[i] = ChargeGapOf( i, charged );
		}
		var primary = Primary;
		// The alternative weapon takes the hands while its button is held: a reload or a burst belongs to the weapon
		// that was out, so it is dropped as the other comes up.
		if ( AltWeaponHeld != hadAlt )
		{
			hadAlt = AltWeaponHeld;
			ReloadTime = 0;
			burstShots = 0;
			actionDelay = 0;
			spin = 0;
			charge = 0;
		}
		var capacity = LoadedCapacity;
		primaryClip = Math.Min( primaryClip, CapacityOf( Data?.Primary ) );
		secondaryClip = Math.Min( secondaryClip, CapacityOf( Data?.Secondary ) );
		Remaining = BuffUnlimitedAmmo ? capacity : Math.Min( Remaining, capacity );
		TickSpread( primary, dt );
		AdvanceBullets( dt );
		if ( ReloadTime > 0 )
		{
			ReloadTime = MathF.Max( 0, ReloadTime - dt );
			if ( ReloadTime == 0 ) LoadNext( primary, capacity );
		}
		// A weapon that spins up shortens its cycle while it keeps firing and unwinds when it stops.
		if ( primary is { SpinsUp: true } )
			spin = Math.Clamp( spin + (TriggerHeld && ReloadTime <= 0 && (capacity == 0 || Remaining > 0) ? primary.SpinIncreaseRate : -primary.SpinDecayRate) * dt, 0f, 1f );
		if ( primary is not null && burstShots > 0 )
		{
			// The rest of a burst fires on its own clock, one volley every intra-burst time; a stun or a reload
			// drops what's left.
			if ( DeadlockStatus.IsStunned( GameObject ) || ReloadTime > 0 )
				burstShots = 0;
			else
			{
				burstTimer -= dt;
				while ( burstShots > 0 && burstTimer <= 0f && (capacity == 0 || Remaining > 0) )
				{
					burstShots--;
					burstTimer += primary.IntraBurst;
					FireVolley( primary, false );
				}
				if ( capacity > 0 && Remaining <= 0 ) burstShots = 0;
			}
		}
		if ( MoveState == HeroMoveState.Mantle ) { RefuseCast( "mantle" ); return; }
		if ( meleePhase != MeleePhase.None ) { RefuseCast( "melee" ); return; }
		if ( actionDelay > 0f ) { RefuseCast( "action-cooldown" ); return; }
		if ( DeadlockStatus.IsStunned( GameObject ) ) { RefuseCast( "stunned" ); return; }
		// A cast's delay and its recovery hold the hero from starting another action (MODIFIER_STATE_BUSY_WITH_ACTION,
		// the state both masks carry); the movement keys answer to the same window in WishDirection.
		var casting = abilities is { Casting: true };
		// Item actives are the game's instant casts: their bind presses fire whatever they can.
		if ( input.ActiveItems is not 0 && !casting && GetComponent<DeadlockItemActives>() is { } items )
			for ( var i = 0; i < 4; i++ )
				if ( (input.ActiveItems & (1 << i)) != 0 )
					items.Use( i );
		if ( input.Signature is >= 1 and <= 4 )
		{
			if ( casting ) { RefuseCast( "casting" ); return; }
			if ( DeadlockStatus.IsSilenced( GameObject ) ) { RefuseCast( "silenced" ); return; }
			var index = input.Signature - 1;
			// An untrained slot answers its key with nothing, the way the game's does until a point goes in it.
			if ( ActivateSignature is null || Data.Signatures[index] is not { } skill ) { RefuseCast( "unbound" ); return; }
			// A slot the mount has no cast for is refused before the rank gates: the point it would take buys nothing,
			// so the key says so instead of starting an action the cast cannot finish.
			if ( DeadlockAbilities.MissingCast( skill ) )
				{ DeadlockAbilities.NameMissingCast( skill ); RefuseCast( "no-cast" ); return; }
			if ( !SignatureTrained( index ) ) { RefuseCast( "untrained" ); return; }
			// A movement silence refuses the casts whose entry declares a movement ability, and only those: a cast
			// that moves nothing still goes through, which is what keeps it narrower than a silence.
			if ( DeadlockStatus.IsMovementSilenced( GameObject ) && DeadlockHeroData.IsMovementAbility( skill.Data ) )
				{ RefuseCast( "movement-silenced" ); return; }
			// The press that takes a swapped weapon back is not a cast, so it pays nothing; a cast the hero's own
			// resource cannot cover is refused, the way the game greys the key out.
			var toggle = IsSwapToggle( skill );
			if ( !AbilityReady( index, skill ) && !toggle ) { RefuseCast( PoolGated( skill ) ? "resource" : "cooldown" ); return; }
			if ( !toggle && !ResourceAllows( skill ) ) { RefuseCast( "resource" ); return; }
			var owner = Data;
			// Magic Reach and the other tech-range items widen the reach the cast is aimed at
			// (MODIFIER_VALUE_TECH_RANGE_PERCENT); the ability's own cast reads the same scale off its slot.
			// At the slot's rank: AbilityCastRange is a property an upgrade tier raises too.
			float skillRange = SignatureLevel( index ) > 1 ? skill.At( SignatureLevel( index ) ).Range : skill.Range;
			float Reach() => skillRange > 0 ? skillRange * MathF.Max( 0f, 1f + GearAbilityRange * .01f ) : primary?.Range ?? 4000;
			var aim = Aim( Reach() );
			// A press on what the slot already left standing goes back to it - the Magician's clone trading places
			// with the caster - and costs the slot nothing.
			if ( abilities?.Repeat( skill.Key, aim ) == true )
			{
				combatTime = OutOfCombatDelay;
				return;
			}
			// Arcane Surge pays this cast rather than the one after it: the gear it raises is in place before the
			// ability is built, and the aim is taken again with the wider reach.
			if ( !toggle && DeadlockItemActives.NotifyAbilityUsed( GameObject ) ) aim = Aim( Reach() );
			if ( !ActivateSignature( skill, aim ) )
			{
				// A cast that refused at its own gate keeps the reason it gave; this names the framework's refusal.
				if ( CastRefusal.Length == 0 )
					RefuseCast( abilities is { ClaimsMovement: true } ? "movement"
						: DeadlockAbilities.Implements( skill ) ? "ability" : "no-cast" );
				return;
			}
			// The press spent the slot on a hero whose data went out from under it; the spend belongs to that hero.
			if ( Data != owner ) { RefuseCast( "hero-changed" ); return; }
			DeadlockVents.Reveal( GameObject );
			if ( !toggle ) SpendResourceFor( skill );
			AbilitySpent( index, skill );
			if ( !toggle ) DeadlockVoice.Cast( this, index );
			combatTime = OutOfCombatDelay;
			return;
		}
		if ( primary is null ) return;
		// A disarm (Glitch, Withering Whip, Phantom Strike) takes the weapon away without touching abilities.
		if ( DeadlockStatus.IsDisarmed( GameObject ) ) return;
		// Firing interrupts a shell-fed weapon's reload; every other reload runs to its end.
		var interrupt = primary is { ReloadPerShell: true, ReloadCanCancel: true } && Remaining > 0;
		var pressed = input.Reload && !heldReload;
		heldReload = input.Reload;
		if ( ReloadTime > 0 && !interrupt )
		{
			// Active Reload: a press inside the item's highlighted section finishes the reload now, and one outside it
			// spends the item's cooldown instead. A shell-fed weapon with rounds still in it never reaches this press:
			// its reload feeds one shell at a time off the button, so the section Active Reload draws over a magazine
			// bar has no length of its own to sit in.
			DeadlockItemActives.NotifyReloadProgress( GameObject, ReloadProgress );
			if ( pressed && DeadlockItemActives.NotifyReloadPressed( GameObject, ReloadProgress, reloadLength ) )
			{
				ReloadTime = 0f;
				LoadNext( primary, capacity );
			}
			return;
		}
		if ( capacity > 0 && ReloadTime <= 0 && (Remaining == 0 || (input.Reload && Remaining < capacity)) )
		{
			// Local practice reload until a mode supplies its inventory, as long as the weapon's own reload takes.
			// A shell-fed weapon takes its pause on an empty clip, then one round at a time.
			var gear = Math.Clamp( 1 + GearReloadSpeed * .01f, .2f, 2f );
			var takes = primary.ReloadPerShell && Remaining == 0
				? MathF.Max( 0f, primary.ReloadFirstShellDelay ) + primary.ReloadDuration
				: primary.ReloadDuration;
			reloadLength = ReloadTime = MathF.Max( .05f, takes * gear );
			DeadlockItemActives.NotifyReload( GameObject );
			DeadlockMapAudio.PlayEvent( primary.ReloadSound, GameObject, Muzzle );
			if ( pendingAction is null ) Trigger( "reload" );
			return;
		}
		// A weapon that winds a heavier round up while the trigger is held has its own loop: the charge is the shot.
		if ( primary.ChargesUp && primary.ChargeUpTime > 0f )
		{
			TickCharge( primary, capacity, dt );
			return;
		}
		// A semi-auto weapon needs the trigger let go between shots; one that fires on release spends its shot as
		// the trigger comes back up.
		var firing = TriggerHeld;
		var releasing = primary is { SemiAuto: true, FireOnRelease: true } && heldFire && !firing;
		if ( !firing && !releasing )
		{
			heldFire = false;
			return;
		}
		if ( firing && primary.SemiAuto && heldFire ) return;
		if ( primary.Damage <= 0 )
		{
			heldFire = firing;
			return;
		}
		ReloadTime = 0f;
		actionDelay = ShotInterval( primary ) / FireRateScale;
		PrimaryUses++;
		FireVolley( primary, !heldFire );
		heldFire = firing;
		if ( primary.BurstCount > 1 )
		{
			// The rest of the burst fires on its own clock below, through empty clips and all.
			burstShots = primary.BurstCount - 1;
			burstTimer = primary.IntraBurst;
		}
	}

	/// <summary>
	/// The cone narrows once the weapon has been quiet for its decay delay, which a weapon states in seconds or,
	/// at -1, as its own cycle time. The tick's own pass pays the shared cone back every frame, so the weapon's
	/// penalty is kept here and mirrored into it.
	/// </summary>
	private void TickSpread( DeadlockHeroData.PrimaryAction primary, float dt )
	{
		if ( primary is null )
			return;

		quietTime += dt;
		var delay = primary.SpreadPenaltyDecayDelay < 0f ? primary.Interval : primary.SpreadPenaltyDecayDelay;
		if ( quietTime >= delay )
			bloom = MathF.Max( 0f, bloom - MathF.Max( 0f, primary.SpreadPenaltyDecay ) * dt );
	}

	/// <summary>The weapon's cycle for this shot: a spin-up weapon fires faster the longer it has wound up.</summary>
	private float ShotInterval( DeadlockHeroData.PrimaryAction primary )
		=> primary.SpinsUp && primary.MaxSpinCycleTime > 0f
			? MathX.Lerp( primary.Interval, MathF.Min( primary.MaxSpinCycleTime, primary.Interval ), spin )
			: primary.Interval;

	/// <summary>
	/// How fast the trigger runs: the weapon's cycle divided by the share the gear and the buffs add
	/// (MODIFIER_VALUE_FIRE_RATE), which is the same arithmetic for a shot and for a charged weapon's discharge.
	/// </summary>
	private float FireRateScale
		=> 1 + MathF.Max( -99, GearFireRate + BuffFireRate + BridgeStat( "MODIFIER_VALUE_FIRE_RATE" ) ) * .01f;

	/// <summary>
	/// A weapon that charges its round (m_bChargesUp): the held trigger winds it up over m_flChargeUpTime, and the round
	/// leaves at the share of it the data fires at (m_flFireAtChargePercent, waiting for the trigger to come back up when
	/// m_bChargeWaitForInputRelease says so). A trigger let go short of that share spends nothing.
	/// </summary>
	private void TickCharge( DeadlockHeroData.PrimaryAction primary, int capacity, float dt )
	{
		var held = TriggerHeld && ReloadTime <= 0 && (capacity == 0 || Remaining > 0);
		var carrying = charge > 0f;
		if ( held )
			charge = Math.Clamp( charge + dt / primary.ChargeUpTime, 0f, 1f );

		var share = Math.Clamp( primary.ChargedChargePercent, 0f, 100f ) * .01f;
		if ( primary.Damage > 0 && carrying && charge >= share && (!primary.ChargeWaitsForRelease || !held) )
		{
			ReloadTime = 0f;
			actionDelay = ShotInterval( primary ) / FireRateScale;
			PrimaryUses++;
			FireVolley( primary, !heldFire, charge );
			charge = 0f;
			heldFire = held;
			return;
		}

		if ( !held ) charge = 0f;
		heldFire = held;
	}

	/// <summary>Finishes a reload step: the whole clip, or one more round when the weapon loads shells.</summary>
	private void LoadNext( DeadlockHeroData.PrimaryAction primary, int capacity )
	{
		if ( primary is not { ReloadPerShell: true } )
		{
			Remaining = capacity;
			DeadlockMapAudio.PlayEvent( primary.ReloadEndSound, GameObject, Muzzle );
			return;
		}
		Remaining = Math.Min( capacity, Remaining + 1 );
		if ( Remaining < capacity )
		{
			ReloadTime = MathF.Max( .05f, primary.ReloadDuration * Math.Clamp( 1 + GearReloadSpeed * .01f, .2f, 2f ) );
			return;
		}
		DeadlockMapAudio.PlayEvent( primary.ReloadEndSound, GameObject, Muzzle );
	}

	/// <summary>
	/// A burst shot's reach: the weapon's range with the attack-range gear applied, but no further than its bullets
	/// fly before their lifetime runs out. A charged round states its own speed, so its reach is its own too.
	/// </summary>
	private float VolleyRange( DeadlockHeroData.PrimaryAction primary, float baseSpeed = 0f )
	{
		// The boons pay a flat addition to the reach (Bebop's 59 units a level); the gear's percent rides the whole.
		var range = primary.Range + BoonAttackRange;
		if ( GearAttackRangePercent != 0 && range > 0 ) range *= 1 + GearAttackRangePercent * .01f;
		if ( baseSpeed <= 0f ) baseSpeed = primary.BulletSpeed;
		if ( baseSpeed > 0f && primary.BulletLifetime > 0f )
			range = MathF.Min( range, SpeedOf( baseSpeed ) * primary.BulletLifetime );
		return range;
	}

	// Bullet Speed gear raises the weapon's own projectile speed, so its reach follows along.
	private float SpeedOf( float baseSpeed ) => baseSpeed * MathF.Max( .1f, 1f + GearBulletSpeedPercent * .01f );

	/// <summary>
	/// Fires one shot of the primary: its pellets from the eye, each straying inside the weapon's cone (plus its own
	/// fixed scatter offset and the bloom the recent shots earned), then flying at the weapon's own speed until they find
	/// something or their lifetime ends. What a pull finds is damaged once per victim. A charged weapon's discharge is one
	/// round of m_flChargedBulletDamage at m_flChargedBulletSpeed.
	/// </summary>
	private void FireVolley( DeadlockHeroData.PrimaryAction primary, bool first, float charge = 0f )
	{
		combatTime = OutOfCombatDelay;
		DeadlockVents.Reveal( GameObject );
		var charged = charge > 0f && primary.ChargedDamage > 0f;
		if ( primary.Capacity > 0 && !BuffUnlimitedAmmo ) Remaining = Math.Max( 0, Remaining - Math.Max( 0, primary.AmmoPerShot ) );
		NotifyWeaponShot();
		if ( pendingAction is null ) Trigger( "shoot" );
		DeadlockMapAudio.PlayEvent( first && !string.IsNullOrWhiteSpace( primary.FirstShotSound ) ? primary.FirstShotSound : primary.ShootSound, GameObject, Muzzle );
		if ( !string.IsNullOrWhiteSpace( primary.Flash ) && MuzzleAttachment is { } muzzle )
			PlayEffect( primary.Flash, muzzle.Position, EyeAngles.ToRotation(), false );

		// The cone this shot leaves: the weapon's base spread and its bloom, or nothing on a pull's first shot when
		// the weapon is built to place it exactly. A shot taken down the sights adds the weapon's aiming penalty
		// (m_AimingShootSpreadPenalty, which a weapon may state as none) instead of its standing one.
		quietTime = 0f;
		bloom += input.Zoom && primary.CanZoom ? primary.AimSpreadPenalty : primary.SpreadPenaltyPerShot;
		var cone = first && primary.FirstShotPerfect ? 0f : primary.Spread + bloom;
		if ( primary.VerticalPunch > 0f || primary.HorizontalPunch > 0f )
		{
			// The camera kicks up (and to a random side) and Tick's recovery pays it back.
			var side = Game.Random.Float( -1, 1 );
			recoilPitch += primary.VerticalPunch;
			recoilYaw += primary.HorizontalPunch * side;
			EyeAngles = new Angles( EyeAngles.pitch + primary.VerticalPunch, EyeAngles.yaw + primary.HorizontalPunch * side, 0f );
		}

		// Pellets fan around where the reticle resolves to, not around the camera's own forward.
		var eye = WorldPosition + Vector3.Up * MathX.Lerp( CameraHeight, CameraCrouchingHeight, crouchFraction );
		var speed = charged ? primary.ChargedBulletSpeed : primary.BulletSpeed;
		var tracer = charged ? primary.ChargedTracerParticle : null;
		var range = VolleyRange( primary, speed );
		var aim = Aim( range );
		var direction = aim.Hit ? (aim.EndPosition - eye).Normal : EyeAngles.ToRotation().Forward;
		var facing = Rotation.LookAt( direction );
		var found = primary.HitOncePerTarget ? new HashSet<Component.IDamageable>() : null;

		// A weapon that splits its shot sends a volley out at each of its angles (the crossbow's three across 37
		// degrees), every one of them carrying the weapon's pellets. Split Shot's item active fans the same way,
		// by its own BulletSplitShot count over its own SpreadAngleDegrees.
		var volleys = Math.Max( 1, primary.SplitShots );
		var splitAngle = primary.SplitShotAngles;
		if ( SplitShots > 0 && SplitShotAngle > 0f ) { volleys += SplitShots; splitAngle = SplitShotAngle; }
		for ( var s = 0; s < volleys; s++ )
		{
			var angle = volleys > 1 ? (s - (volleys - 1) * .5f) * splitAngle : 0f;
			var aimed = volleys > 1 ? facing * Rotation.From( 0f, angle, 0f ) : facing;
			for ( var i = 0; i < primary.Count; i++ )
			{
				var offsets = primary.ScatterOffsets;
				var scatter = offsets.Count > 0 ? offsets[Math.Min( i, offsets.Count - 1 )] : Vector2.Zero;
				var pelletCone = i == 0 && !primary.SpreadOnFirstPellet ? 0f : cone;
				var stray = Stray( primary, pelletCone );
				// The offsets are (pitch, yaw); the weapon's scatter yaw scale is the share of the yaw it keeps, which
				// is how a shotgun's pattern stands in a vertical line (m_flScatterYawScale zero).
				var yaw = scatter.y * primary.ScatterYawScale + stray.y;
				Shoot( primary, eye, (aimed * Rotation.From( scatter.x + stray.x, yaw, 0f )).Forward, range, found,
					charged ? primary.ChargedDamage : primary.Damage, speed, tracer );
			}
		}

		FlushHits();
	}

	/// <summary>
	/// Where inside its cone a pellet goes: a weapon with the consistent spiral pattern walks a fixed turn per
	/// pellet, the rest sample anywhere inside it.
	/// </summary>
	private Vector2 Stray( DeadlockHeroData.PrimaryAction primary, float cone )
	{
		if ( cone <= 0f ) return Vector2.Zero;
		if ( !primary.SpreadPattern ) return new Vector2( Game.Random.Float( -cone, cone ), Game.Random.Float( -cone, cone ) );

		var at = spreadTurn;
		spreadTurn = (at + MathF.Tau / MathF.Max( 1, primary.Count * primary.SplitShots )) % MathF.Tau;
		return new Vector2( MathF.Cos( at ), MathF.Sin( at ) ) * cone;
	}

	/// <summary>
	/// Sends one pellet on its way: at the round's own bullet speed when the data names one, else straight to what it
	/// finds. The damage and speed are the round's (a charged discharge states its own), with the gear and buffs'
	/// shares on them.
	/// </summary>
	private void Shoot( DeadlockHeroData.PrimaryAction primary, Vector3 from, Vector3 direction, float range,
		HashSet<Component.IDamageable> found, float damage, float speed, string tracer )
	{
		var bullet = new Bullet
		{
			Origin = from,
			Position = from,
			Range = range,
			Found = found,
			TracerFrom = Muzzle,
			Damage = damage * (1 + (GearDamage + BuffWeaponDamage) * .01f) * (1 + GearAllDamagePercent * .01f) *
				ResourceDamageScale * DeadlockStatus.DamageDealtScale( GameObject ),
			Magic = BuffMagicDamage,
			Life = primary.BulletLifetime,
			Velocity = direction * SpeedOf( speed ),
			Speed = SpeedOf( speed ),
			Tracer = tracer,
			Weapon = primary,
		};

		if ( speed > 0f && primary.BulletLifetime > 0f )
		{
			bullets.Add( bullet );
			return;
		}

		// No speed in the data: the pellet resolves along its whole range now.
		Resolve( bullet, from, from + direction * range );
	}

	/// <summary>Flies every bullet for one update: gravity pulls it, its travel damages what it finds, its lifetime ends it.</summary>
	private void AdvanceBullets( float dt )
	{
		var gravity = EffectiveGravity;
		for ( var i = bullets.Count - 1; i >= 0; i-- )
		{
			var bullet = bullets[i];
			bullet.Life -= dt;
			bullet.Velocity += Vector3.Down * (gravity * bullet.Weapon.BulletGravityScale * dt);

			var from = bullet.Position;
			var to = from + bullet.Velocity * dt;
			var reach = to - bullet.Origin;
			if ( reach.Length > bullet.Range )
				to = bullet.Origin + reach.Normal * bullet.Range;

			// A volley's whiz is one cue for the whole shot, so the round that plays it says so.
			if ( !bullet.Whizzed && PlayBulletWhiz( bullet.Weapon, from, to ) )
				bullet.Whizzed = true;
			if ( Resolve( bullet, from, to ) || bullet.Life <= 0f || bullet.Position.Distance( bullet.Origin ) >= bullet.Range )
				bullets.RemoveAt( i );
		}

		FlushHits();
	}

	/// <summary>Flies one pellet's segment through the scene. True when it struck something.</summary>
	private bool Resolve( Bullet bullet, Vector3 from, Vector3 to )
	{
		// A round reads the body's own hitboxes (a head box pays the crit curve), so it passes through the hurtbox
		// hull that stands in front of them.
		var trace = Scene.Trace.Ray( from, to ).Radius( bullet.Weapon.BulletRadius )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( PassableTag, "trigger", HurtboxTag ).UseHitboxes().Run();

		// A fat bullet can start inside the geometry it was fired against; it flies on rather than stopping short.
		if ( !trace.Hit || trace.StartedSolid )
		{
			bullet.Position = to;
			return false;
		}

		// The round's trail rides from the muzzle to where it ended, and the surface it landed on takes its impact.
		PlayBulletTracer( bullet.Weapon, bullet.TracerFrom, trace.EndPosition, Rotation.LookAt( bullet.Velocity.Normal ), bullet.Speed, bullet.Tracer );
		PlayBulletImpact( bullet.Weapon, trace );
		bullet.Position = trace.EndPosition;
		if ( !trace.GameObject.IsValid() || trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } receiver )
			return true;

		// A head box is what the weapon's crit curve is paid on (the game calls them headshots and weakpoints).
		var head = trace.Hitbox?.Bone?.Name is { } bone && bone.Contains( "head", StringComparison.OrdinalIgnoreCase );

		// A weapon that damages a victim once across its pellets lets only the first of them through.
		if ( bullet.Found is null || bullet.Found.Add( receiver ) )
			Collect( bullet, receiver, trace.EndPosition, (trace.EndPosition - bullet.Origin).Length, head );
		return true;
	}

	/// <summary>
	/// Books one pellet's damage on a victim, with the distance falloff, the gear's range bonuses and the weapon's
	/// crit curve applied.
	/// </summary>
	private void Collect( Bullet bullet, Component.IDamageable receiver, Vector3 point, float distance, bool head )
	{
		var primary = bullet.Weapon;

		// A weapon the game aims at its own side heals what it finds there (the nurse's needles): no falloff, no
		// range bonus, just the heal its ability names.
		if ( primary.HealsAllies && IsFriendlyPawn( receiver ) )
		{
			var healed = allyHits.GetValueOrDefault( receiver );
			allyHits[receiver] = (healed.Heal + primary.AllyHeal, point);
			return;
		}

		var t = primary.FalloffEnd > primary.FalloffStart ? InverseLerp( primary.FalloffStart, primary.FalloffEnd, distance ) : 0f;
		var damage = bullet.Damage;
		if ( GearCloseRangeDistance > 0 && distance <= GearCloseRangeDistance ) damage *= 1 + GearCloseRange * .01f;
		if ( GearLongRangeDistance > 0 && distance >= GearLongRangeDistance ) damage *= 1 + GearLongRange * .01f;
		if ( receiver is BaseCombatNpc or DeadlockMidbossDrop ) damage *= 1 + GearNonPlayerDamage * .01f;
		damage *= MathX.Lerp( primary.FalloffStartScale, primary.EndScale, Bias( t, primary.FalloffBias ) );

		// A crit is the weapon's curve at that distance, with the shooter's own crit scale on what it deals and the
		// victim's on what it takes; an NPC carries the weapon's extra bonus on top of the multiplier.
		var crit = head && primary.CanCrit;
		if ( crit )
		{
			var multiplier = primary.CritMultiplier( distance );
			if ( receiver is BaseCombatNpc ) multiplier += primary.CritNpcBonus;
			multiplier *= (Data?.CritDamageBonusScale ?? 1f) *
				(receiver is DeadlockHero victim ? victim.Data?.CritDamageReceivedScale ?? 1f : 1f);
			damage *= MathF.Max( 0f, multiplier );
		}

		var hit = hits.GetValueOrDefault( receiver );
		hit.Damage += damage;
		hit.Magic += bullet.Magic;
		hit.Point = point;
		hit.Crit |= crit;
		hit.Head |= head;
		if ( hit.Distance <= 0f || distance < hit.Distance ) hit.Distance = distance;
		hit.Weapon = primary;
		hits[receiver] = hit;
	}

	/// <summary>
	/// Hands the update's hits over: one damage event per victim whatever number of pellets found it, the buffs' spirit
	/// share as a second hit so it answers spirit resist, then the allies a healing weapon found.
	/// </summary>
	private void FlushHits()
	{
		foreach ( var (receiver, hit) in hits )
		{
			var target = (receiver as Component)?.GameObject;
			// A crit marks the victim's own number, so a hero's crit reads as a crit on every machine.
			if ( hit.Crit )
				DeadlockDamageNumbers.Annotate( GameObject, target, DeadlockDamageNumbers.DamageKind.Crit );
			// The shooter's own screen gets the weapon's hit confirm; listeners get the whiz in flight.
			PlayHitConfirm( hit.Weapon, hit.Point );
			// The hero's passives ride the shot: a flat bonus (Haze's stacks, Necro's steal, Drifter's kills), then
			// the isolation amp on this victim (Drifter's Hunger).
			var damage = hit.Damage + (abilities?.PassiveDamageBonus ?? 0f);
			damage *= abilities?.PassiveDamageScale( target ) ?? 1f;
			var info = new DamageInfo { Attacker = GameObject, Position = hit.Point, Damage = damage };
			// Weapon fire is the stock bullet family, and the head box the round found is the stock head tag, so a
			// listener reads a Deadlock shot the way it reads a Sandbox one.
			DeadlockDamage.Tag( info, "bullet" );
			if ( hit.Head ) DeadlockDamage.Tag( info, "head" );
			DeadlockStatus.ScaleIncoming( target, info );
			receiver.OnDamage( info );
			if ( hit.Magic > 0f )
			{
				var magic = new DamageInfo { Attacker = GameObject, Position = hit.Point, Damage = hit.Magic };
				magic.Tags.Add( "spirit" );
				receiver.OnDamage( magic );
				NotifyDamageDealt( target, hit.Magic, spirit: true );
			}
			// Lifesteal returns a share of what the shot landed: the gear's and the buffs' on top of the hero's own
			// (EBulletLifesteal, Necro's 8), converted at the hero's own effectiveness (the Ratking's shots only
			// return three quarters of it, EHeroBulletLifestealEffectiveness 0.75).
			var lifesteal = (GearLifesteal + BuffLifesteal + (Data?.BulletLifesteal ?? 0f)) * (Data?.BulletLifestealEffectiveness ?? 1f);
			if ( lifesteal > 0f ) Heal( damage * lifesteal * .01f );
			DeadlockItemActives.NotifyHit( GameObject, target, damage, melee: false, headshot: hit.Head, distance: hit.Distance );
			abilities?.NotifyPrimaryHit( target, damage, hit.Head );
			// The hero's own resource reads the hit from the attacker's side: Shiv's rage per point of weapon
			// damage, the Nurse's blood per bullet (and per headshot).
			NotifyDamageDealt( target, damage, spirit: false );
			NotifyBulletHit( target, hit.Head );
		}

		hits.Clear();

		foreach ( var (ally, heal) in allyHits )
		{
			switch ( ally )
			{
				case DeadlockHero hero when hero.IsValid(): hero.Heal( heal.Heal ); break;
				case BaseNpc { IsValid: true, Health: > 0 } npc: npc.Health = MathF.Min( npc.MaxHealth, npc.Health + heal.Heal ); break;
			}
			PlayEffect( Primary?.AllyHealParticle, heal.Point, Rotation.Identity, false );
		}
		allyHits.Clear();
	}

	// Whether a hit landed on the hero's own side: what a weapon the game aims at friendly units heals instead of
	// hurting.
	private bool IsFriendlyPawn( Component.IDamageable receiver )
	{
		if ( receiver is not Component unit || unit.GameObject == GameObject ) return false;
		var team = DeadlockLaneRoutes.TeamFor( unit.GameObject );
		return team is (2 or 3) && team == SpawnTeam;
	}

	/// <summary>
	/// A slot is ready while its cooldown has run out, or while a charged one still holds a charge. A slot a
	/// pool pays for has neither clock: the pool alone answers.
	/// </summary>
	private bool AbilityReady( int index, DeadlockHeroData.Slot skill )
		=> PoolGated( skill ) ? PoolCovers( skill )
			: ChargesOf( skill ) > 1 ? signatureCharges[index] > 0 : signatureTimers[index] <= 0;

	/// <summary>Which of the four signature slots this is, by the ability key it names; -1 when the hero does not bind it.</summary>
	internal int SlotIndexOf( DeadlockHeroData.Slot slot )
	{
		if ( Data?.Signatures is not { Count: 4 } signatures || slot is null ) return -1;
		for ( var i = 0; i < signatures.Count; i++ )
			if ( signatures[i] is { } bound && bound.Key == slot.Key ) return i;
		return -1;
	}

	/// <summary>The rank a signature slot is trained to: 0 untrained, 1 its first rank, up to <see cref="SignatureMaxLevel"/>.</summary>
	public int SignatureLevel( int slot ) => slot is < 0 or > 3 ? 0 : (SlotRanks >> (slot * 3)) & 7;

	/// <summary>
	/// Whether the slot can never fire: the hero's data binds no ability in it, or the mount has no cast for that
	/// ability's class. The row draws it unavailable rather than ready, the press refuses it, and neither the train
	/// key nor an upgrade buys a rank in it.
	/// </summary>
	public bool SignatureUnavailable( int slot )
		=> slot is < 0 or > 3 || Data?.Signatures is not { Count: 4 } signatures || signatures[slot] is not { } skill ||
			DeadlockAbilities.MissingCast( skill );

	/// <summary>Whether the hero has put an unlock into the slot: an untrained slot cannot be cast.</summary>
	public bool SignatureTrained( int slot ) => SignatureLevel( slot ) > 0;

	/// <summary>The rank a slot can reach: its first rank and one per upgrade tier the VData lists (four for a signature).</summary>
	public int SignatureMaxLevel( int slot )
		=> slot is >= 0 and <= 3 && Data?.Signatures is { Count: 4 } signatures && signatures[slot] is { } skill ? skill.MaxLevel : 0;

	/// <summary>What the slot's next rank costs in ability points: 0 at its cap, -1 while it is untrained.</summary>
	public int SignatureUpgradeCost( int slot )
	{
		if ( slot is < 0 or > 3 || Data?.Signatures is not { Count: 4 } signatures || signatures[slot] is not { } skill ) return -1;
		var rank = SignatureLevel( slot );
		if ( rank == 0 ) return -1;
		return rank >= skill.MaxLevel ? 0 : DeadlockHeroData.Slot.RankCost( rank + 1 );
	}

	/// <summary>
	/// Whether the slot can be trained now: untrained, with an ability unlock to spend on it and - for the
	/// ultimate - the level whose unlock it waits for (m_mapLevelInfo pays the fourth at level 8). A slot the mount
	/// has no cast for is not trainable: the unlock would buy a key that never fires.
	/// </summary>
	public bool CanTrainSignature( int slot )
	{
		if ( slot is < 0 or > 3 || Data?.Signatures is not { Count: 4 } signatures || signatures[slot] is not { } skill ) return false;
		if ( SignatureUnavailable( slot ) || SignatureLevel( slot ) > 0 || AbilityUnlocks < skill.TrainCost ) return false;
		return !skill.Ultimate || Level >= Data.UltimateLevel;
	}

	/// <summary>
	/// Whether the slot's next rank can be bought with the points the hero holds. A slot the mount has no cast for
	/// keeps the point.
	/// </summary>
	public bool CanUpgradeSignature( int slot )
	{
		var cost = SignatureUpgradeCost( slot );
		return cost > 0 && !SignatureUnavailable( slot ) && AbilityPoints >= cost;
	}

	/// <summary>Trains a slot into its first rank, spending the ability unlock that takes. Host only.</summary>
	public bool TrainSignature( int slot )
	{
		if ( !Networking.IsHost || !CanTrainSignature( slot ) ) return false;
		var skill = Data.Signatures[slot];
		spentUnlocks += skill.TrainCost;
		AbilityUnlocks = Math.Max( 0, AbilityUnlocks - skill.TrainCost );
		SetSignatureLevel( slot, 1 );
		return true;
	}

	/// <summary>Buys the slot's next upgrade tier, spending its ability points. Host only.</summary>
	public bool UpgradeSignature( int slot )
	{
		if ( !Networking.IsHost || !CanUpgradeSignature( slot ) ) return false;
		var cost = SignatureUpgradeCost( slot );
		spentPoints += cost;
		AbilityPoints = Math.Max( 0, AbilityPoints - cost );
		SetSignatureLevel( slot, SignatureLevel( slot ) + 1 );
		return true;
	}

	/// <summary>
	/// The game's own upgrade key: trains the slot while it is untrained, otherwise buys its next tier. Host
	/// only, like the two it composes.
	/// </summary>
	public bool TrainOrUpgradeSignature( int slot )
		=> CanTrainSignature( slot ) ? TrainSignature( slot ) : CanUpgradeSignature( slot ) && UpgradeSignature( slot );

	private void SetSignatureLevel( int slot, int rank )
	{
		rank = Math.Clamp( rank, 0, Math.Max( 1, SignatureMaxLevel( slot ) ) );
		SlotRanks = (SlotRanks & ~(7 << (slot * 3))) | (rank << (slot * 3));
	}

	/// <summary>
	/// An unpossessed hero spends its unlocks and points the way a player would, cheapest first: the next untrained
	/// slot, then the open tier on the earliest slot.
	/// </summary>
	private void SpendForBot()
	{
		for ( var slot = 0; slot < 4; slot++ )
			if ( CanTrainSignature( slot ) && TrainSignature( slot ) ) return;
		for ( var slot = 0; slot < 4; slot++ )
			if ( CanUpgradeSignature( slot ) && UpgradeSignature( slot ) ) return;
	}

	// The slot whose cast put a weapon in the hero's hands, or left a body it can still trade places with, stays
	// pressable while it runs on cooldown: that press takes the weapon back or goes back to the body (the game's
	// own toggle, and the Magician's clone swap).
	private bool IsSwapToggle( DeadlockHeroData.Slot skill )
		=> (SwappedBy is { } source && source == skill.Key) || abilities?.Repeats( skill.Key ) == true;

	/// <summary>
	/// The whole cooldown a spent slot runs, as its rank and spirit make it with the gear's reduction on it: what
	/// <see cref="AbilitySpent"/> arms the slot with and what the HUD's cooldown sweep runs over, so the sweep and
	/// the clock it draws cannot be two numbers.
	/// </summary>
	public float SignatureCooldown( int slot )
	{
		if ( slot is < 0 or > 3 || Data?.Signatures is not { Count: 4 } signatures || signatures[slot] is not { } skill )
			return 0f;
		// The ult's own reduction reaches slot four alone; the rest lands on every slot.
		float reduction = GearCooldownReduction + GearChargedCooldown + (slot == 3 ? GearUltCooldownReduction : 0f) +
			BridgeStat( "MODIFIER_VALUE_COOLDOWN_REDUCTION_PERCENTAGE" );
		return MathF.Max( 0f, skill.CooldownAt( SignatureLevel( slot ), TechPower ) * (1 - reduction * .01f) );
	}

	/// <summary>
	/// The wait before a spent charge of the slot comes back: its charge interval at its rank and spirit, less the
	/// gear's interval reduction. The recharge loop and the row's sweep both read it.
	/// </summary>
	public float SignatureChargeGap( int slot )
		=> slot is >= 0 and <= 3 && Data?.Signatures is { Count: 4 } signatures && signatures[slot] is { } skill
			? ChargeGapOf( slot, skill ) : 0f;

	/// <summary>
	/// Whether the slot counts charges rather than one cooldown: a cap past one, the gear's extra charges folded
	/// in. The badge, the sweep and the bot's readiness all ask this rather than the entry's own AbilityCharges.
	/// </summary>
	public bool SignatureCharged( int slot )
		=> slot is >= 0 and <= 3 && Data?.Signatures is { Count: 4 } signatures && signatures[slot] is { } skill &&
			!PoolGated( skill ) && ChargesOf( skill ) > 1;

	/// <summary>
	/// Whether the slot can be pressed this frame: its cooldown out, a charge in hand, or a pool that covers the
	/// cast. The one answer the row's plate, the bot and the press take. A slot the mount cannot cast is never ready,
	/// whatever its timer says.
	/// </summary>
	public bool SignatureReady( int slot )
		=> slot is >= 0 and <= 3 && Data?.Signatures is { Count: 4 } signatures && signatures[slot] is { } skill &&
			!DeadlockAbilities.MissingCast( skill ) && AbilityReady( slot, skill );

	/// <summary>State for the HUD ability row: the slot's remaining cooldown, live charges and recharge timer.</summary>
	public float SignatureCooldownRemaining( int slot ) => signatureTimers[slot];

	/// <summary>
	/// The charges a slot has left, as the row and the bot ask it. A slot a pool pays for has no charges to
	/// count - its AbilityCharges are quarters of that pool - so the pool answers instead: one cast while it
	/// covers the cost, none until it covers one again.
	/// </summary>
	public int SignatureChargesLeft( int slot )
		=> slot is >= 0 and <= 3 && Data?.Signatures is { Count: 4 } signatures && signatures[slot] is { } skill && PoolGated( skill )
			? PoolCovers( skill ) ? 1 : 0
			: signatureCharges[slot];

	public float SignatureRechargeLeft( int slot ) => signatureRecharges[slot];

	/// <summary>Whether the slot's running cast still takes its key, which the row draws as a ready slot.</summary>
	internal bool SignatureRepeats( int slot )
		=> slot is >= 0 and <= 3 && abilities is not null && Data?.Signatures is { Count: 4 } signatures
			&& signatures[slot] is { } skill && abilities.Repeats( skill.Key );

	/// <summary>The count the slot's repeat hint reads while its cast is live, when the cast carries one.</summary>
	internal (string Context, int Left)? SignatureRepeatHint( int slot )
		=> slot is >= 0 and <= 3 && abilities is not null && Data?.Signatures is { Count: 4 } signatures
			&& signatures[slot] is { } skill ? abilities.RepeatHint( skill.Key ) : null;

	/// <summary>The modifier the slot's live cast puts at the HUD's centre, from the entry that names it.</summary>
	internal (string Name, int Count)? SignatureCentreModifier( int slot )
		=> slot is >= 0 and <= 3 && abilities is not null && Data?.Signatures is { Count: 4 } signatures
			&& signatures[slot] is { } skill ? abilities.CentreModifier( skill.Key ) : null;

	/// <summary>Refresher's item active: every signature slot comes back, charges included.</summary>
	internal void ResetSignatureCooldowns()
	{
		if ( !Networking.IsHost || Data?.Signatures is not { } signatures ) return;
		Array.Clear( signatureTimers );
		for ( var i = 0; i < signatureCharges.Length; i++ )
			signatureCharges[i] = signatures.Count > i && signatures[i] is { } slot ? ChargesOf( slot ) : 1;
		Array.Clear( signatureRecharges );
	}

	/// <summary>
	/// The gear's extra charges reach the slots already trained: buying Extra Charge hands the new charge over
	/// without waiting for the slot to recharge, and selling it takes the surplus back.
	/// </summary>
	internal void SyncSignatureCharges()
	{
		if ( Data?.Signatures is not { Count: 4 } signatures ) return;
		for ( var i = 0; i < signatureCharges.Length && i < signatures.Count; i++ )
		{
			if ( signatures[i] is not { } slot ) continue;
			var cap = ChargesOf( slot );
			var grew = cap - lastChargeCaps[i];
			lastChargeCaps[i] = cap;
			signatureCharges[i] = Math.Clamp( signatureCharges[i] + Math.Max( 0, grew ), 0, cap );
		}
	}

	private void AbilitySpent( int index, DeadlockHeroData.Slot skill )
	{
		// The pool paid for this cast, so no charge is spent and no recharge starts: a charge here is a quarter
		// of the pool, and spending one would take the slot's readiness off the pool.
		if ( PoolGated( skill ) )
			return;
		// The cooldown and the gap between charges are the slot's at its rank, with the ETechCooldown scale's own
		// share of the hero's spirit on them (zero on every ability in this build).
		if ( ChargesOf( skill ) > 1 )
		{
			signatureCharges[index]--;
			if ( signatureRecharges[index] <= 0 )
				signatureRecharges[index] = ChargeGapOf( index, skill );
			return;
		}
		signatureTimers[index] = SignatureCooldown( index );
	}

	/// <summary>
	/// A broken channel hands part of its slot's cooldown back, the game's REFUND_FULL / REFUND_HALF bits: the
	/// remaining timer shrinks by the channel's refund scale.
	/// </summary>
	internal void RefundChannelCooldown( DeadlockHeroData.Slot slot, float scale )
	{
		if ( !Networking.IsHost || Data?.Signatures is not { } signatures || scale <= 0f ) return;
		// A cast reads a leveled copy of its slot, so the slot is found by the ability it names.
		for ( var i = 0; i < signatures.Count && i < signatureTimers.Length; i++ )
			if ( signatures[i] is { } bound && bound.Key == slot.Key )
			{
				signatureTimers[i] *= 1 - Math.Clamp( scale, 0f, 1f );
				return;
			}
	}
}

using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// One cast of one of a hero's abilities: its shape from the slot's <c>_class</c>, its numbers from the
/// game's VData. <see cref="DeadlockAbilities"/> starts casts and runs them until one finishes, the hero is
/// knocked out or the hero changes.
/// </summary>
public abstract class DeadlockAbility
{
	protected DeadlockAbility( DeadlockHero hero, DeadlockHeroData.Slot slot )
	{
		Hero = hero;
		// The cast reads the slot at the rank the hero has bought it to, so a tier's numbers are in the cast's
		// own reads (Property, and the slot's damage, duration, range and cooldown) without touching them.
		level = hero.SignatureLevel( hero.SlotIndexOf( slot ) );
		Slot = slot.At( level );
		// The spirit a cast scales by: the levels' boons plus the shop's gear total (the store is the one place
		// items are summed), fixed for the cast's life.
		spiritPower = hero.TechPower;
	}

	protected DeadlockHero Hero { get; }

	/// <summary>The slot at its current rank: the numbers the cast reads, its VData entry and the text to play.</summary>
	protected DeadlockHeroData.Slot Slot { get; }

	private readonly int level;

	/// <summary>
	/// Whether a target is on another team: the game's abilities never damage or slow their own side. The map's team
	/// rule answers outside a round as well as inside one, and a body it cannot place stays a target.
	/// </summary>
	protected bool IsEnemy( GameObject target )
		=> DeadlockLaneRoutes.Hostile( Hero.GameObject, target );

	/// <summary>
	/// Whether a target is a hero on the caster's own side: what the game's HERO_FRIENDLY casts take (the knight's
	/// barrier). Read off the hero's team, so it holds in free play where no store runs.
	/// </summary>
	protected bool IsAlly( GameObject target )
		=> target.IsValid() && target.GetComponentInParent<DeadlockHero>() is { Active: true, KnockedOut: false } ally &&
			ally != Hero && ally.SpawnTeam == Hero.SpawnTeam;

	/// <summary>
	/// Whether the map places a body on the caster's own side: the ally half of a cast that reaches past heroes to the
	/// troopers around them. A body it cannot place reads no team and is nobody's ally.
	/// </summary>
	protected bool IsOwnSide( GameObject target )
	{
		var side = DeadlockLaneRoutes.TeamFor( target );
		return side is 2 or 3 && side == Hero.SpawnTeam;
	}

	/// <summary>The hero's spirit: the levels' boons and the mounted gear, read once at the cast.</summary>
	protected float SpiritPower => spiritPower;
	private readonly float spiritPower;

	/// <summary>Whether the cast drives the hero's movement itself while it runs (a charge does).</summary>
	public virtual bool ClaimsMovement => false;

	/// <summary>
	/// Whether the cast holds the hero where it stands for as long as it runs: the movement keys and whatever speed
	/// the body already carried. A channel that cannot move its caster says so with ChannelMoveSpeed 0
	/// (<see cref="DeadlockAbilityChannel.HoldsCaster"/>); a cast that drives the hero answers the hold in its own
	/// Move instead.
	/// </summary>
	public virtual bool HoldsCaster => false;

	/// <summary>The slot this cast came from, for the press that comes back to it while it runs.</summary>
	internal string SlotKey => Slot.Key;

	/// <summary>
	/// Whether a press of its slot while this cast runs goes back to the cast instead of starting another (the
	/// Magician's clone, which trades places with the caster twice); false leaves the slot to its cooldown.
	/// </summary>
	internal virtual bool TakesRepeat => false;

	/// <summary>Takes that press: true when the cast did something with it.</summary>
	internal virtual bool Repeat( SceneTraceResult aim ) => false;

	/// <summary>
	/// What a repeat's own button hint reads while the cast takes one: the context the entry's m_vecButtonHints
	/// names (<c>attacks_left</c> on the lunge) and the count left. Null for a cast whose repeat has no count.
	/// </summary>
	internal virtual (string Context, int Left)? RepeatHint => null;

	/// <summary>
	/// One of the hero's melee strikes landed on <paramref name="victim"/> while this cast ran: what the game's
	/// melee-proccing riders answer to (Blasted's wrecked).
	/// </summary>
	internal virtual void OnMeleeHit( GameObject victim, bool heavy ) { }

	/// <summary>
	/// The hero took <paramref name="damage"/> from <paramref name="hit"/> while this cast ran, after its resists:
	/// what the game's damage-triggered riders answer to (the rat armour's deflection). The hit's tags say what kind
	/// of blow it was.
	/// </summary>
	internal virtual void OnDamaged( float damage, DamageInfo hit ) { }

	/// <summary>
	/// The hero's parry caught a hit while this cast ran: what a cast whose cooldown a parry pays back answers to
	/// (the Fencer's Lunge's series).
	/// </summary>
	internal virtual void OnParry() { }

	/// <summary>
	/// How far a running cast has got, for the HUD's cast bar. Null for a cast with nothing to show: an instant
	/// one, or one whose length is not a duration the player waits through.
	/// </summary>
	internal virtual (string Name, float Elapsed, float Total, bool Channeling)? CastProgress => null;

	/// <summary>
	/// Whether the game draws its default cast bar for this ability: the ability's HUD panel sets
	/// m_bForceDrawDefaultCastBars, which asks for the cast bar over whatever element the panel ships
	/// (ability_frank_selfzap and ability_frank_revive are the two that set it).
	/// </summary>
	internal bool ForcesDefaultCastBar
		=> Slot.Data?.GetSubCollection( "m_HUDPanel" )?.GetBooleanProperty( "m_bForceDrawDefaultCastBars" ) == true;

	/// <summary>
	/// The forced bar's length: the ability's own AbilityDuration, the window the cast runs for. A cast with
	/// none leaves the bar to whatever progress it reports itself.
	/// </summary>
	internal float ForcedCastBarSeconds => MathF.Max( 0f, Slot.Duration );

	/// <summary>The name the cast bar titles this cast with: the VData's own, or the slot key where it has none.</summary>
	internal string CastName => Slot.Data?.GetStringProperty( "m_strName" ) ?? Slot.Key;

	/// <summary>
	/// The modifier the entry draws for a recast (m_UIRecastModifier): where it draws and the localisation token it
	/// shows. Null when the entry declares none.
	/// </summary>
	internal KVObject RecastModifier => Slot.Data?.GetSubCollection( "m_UIRecastModifier" );

	/// <summary>How long the framework has ticked this cast, for the forced bar's fill.</summary>
	internal float Ran { get; set; }

	/// <summary>Speed the cast adds to the hero's run while it lasts (an ice path underfoot).</summary>
	public virtual float MoveSpeedBonus => 0f;

	/// <summary>
	/// Spirit damage the cast adds to each of the hero's melee strikes while it runs (Baba's Bench Run pays
	/// MeleeSpiritDamage 26 light and HeavyMeleeSpiritDamage 75 heavy).
	/// </summary>
	internal virtual float MeleeSpiritDamage( bool heavy ) => 0f;

	/// <summary>Reach the cast adds to the hero's melee strike, in game units (the Bench Run's BonusMeleeRange, 2m).</summary>
	internal virtual float MeleeReachBonus => 0f;

	/// <summary>
	/// Share of a melee strike's damage the hero heals back against a body that is not a hero, in percent (the
	/// Bench Run's MeleeLifestealNonHeroPct, 60).
	/// </summary>
	internal virtual float MeleeLifestealNonHeroPercent => 0f;

	/// <summary>Extra run speed while out of combat, on top of <see cref="MoveSpeedBonus"/>.</summary>
	public virtual float SprintSpeedBonus => 0f;

	/// <summary>Set once the cast has done all it does; the framework then lets it go.</summary>
	public bool Finished { get; private set; }

	/// <summary>
	/// Starts the cast at the aimed point. False leaves everything as it was, the slot's cooldown with it.
	/// </summary>
	public abstract bool Cast( SceneTraceResult aim );

	/// <summary>
	/// The game's cast delay, in seconds (AbilityCastDelay): the animation between the press and the cast point.
	/// The hero is busy with the action for its length, and the press costs the slot its cooldown at once.
	/// </summary>
	internal float CastDelay => MathF.Max( 0f, Property( "AbilityCastDelay" ) );

	/// <summary>
	/// The game's post-cast recovery, in seconds (AbilityPostCastDuration): the hero stays busy with the action
	/// through it, after the cast point, while what the cast started plays out.
	/// </summary>
	internal float Recovery => MathF.Max( 0f, Property( "AbilityPostCastDuration" ) );

	/// <summary>
	/// Whether the recovery also takes the movement keys: its state mask names
	/// MODIFIER_STATE_MOVEMENT_INPUT_DISABLED, which five of the shipped post-cast windows do (the dashes and
	/// lunges) and no pre-cast one does.
	/// </summary>
	internal bool RecoveryStopsMovement
		=> Slot.Data?.GetStringProperty( "m_bitsPostCastEnabledStateMask", "" ).Contains( "MOVEMENT_INPUT_DISABLED", StringComparison.Ordinal ) == true;

	/// <summary>
	/// The states the entry's own cast mask puts on the caster for <paramref name="seconds"/>: SHOOTING_DISABLED
	/// takes the weapon away (a channel's mask names it on seven of the roster's channels - synth_pulse,
	/// ability_burrow, synth_barrage), COMBAT_ABILITIES_DISABLED the ability keys (ability_baba_hexing_brew),
	/// DASH_DISABLED the dash (ability_vampirebat_batswarm). The masks name more verbs than that (melee, items,
	/// parry, air jumps) and this package's statuses have no state for them.
	/// </summary>
	internal void HoldCastStates( string maskProperty, float seconds )
	{
		if ( seconds <= 0f || Slot.Data?.GetStringProperty( maskProperty ) is not { Length: > 0 } mask ) return;

		var spec = new DeadlockStatusSpec { Attacker = Hero.GameObject, Name = ModifierName, Duration = seconds };
		foreach ( var state in mask.Split( '|' ) )
		{
			switch ( state.Trim() )
			{
				case "MODIFIER_STATE_SHOOTING_DISABLED": spec.Disarmed = true; break;
				case "MODIFIER_STATE_COMBAT_ABILITIES_DISABLED": spec.Silenced = true; break;
				case "MODIFIER_STATE_DASH_DISABLED": spec.DashDisabled = true; break;
			}
		}
		if ( spec.Disarmed || spec.Silenced || spec.DashDisabled )
			DeadlockStatus.Apply( Hero.GameObject, spec );
	}

	/// <summary>Runs the cast each update. A cast that claims movement moves the hero from <see cref="Move"/>.</summary>
	public virtual void Tick( float dt ) { }

	public virtual void Move( float dt ) { }

	/// <summary>
	/// Stops whatever the cast keeps playing. Also the cleanup on knockouts and hero switches, so it must not
	/// assume the cast is still in shape.
	/// </summary>
	public virtual void End() { }

	protected void Finish() => Finished = true;

	/// <summary>
	/// An ability property from the game's VData with the rank's upgrade tiers on it, meters converted to game units,
	/// and the item modifiers the hero carries folded in: Magic Reach's TECH_RANGE_PERCENT on the cast reach and its
	/// TECH_RADIUS_PERCENT on every radius, Duration Extender's BONUS_ABILITY_DURATION_PERCENTAGE on the lengths.
	/// </summary>
	protected float Property( string name, float fallback = 0f )
		=> Slot.Data is null ? fallback : ThroughGear( name, Slot.Upgraded( name, DeadlockHeroData.AbilityProperty( Slot.Data, name, fallback ), level ) );

	private float ThroughGear( string name, float value )
	{
		if ( value == 0f || !Hero.IsValid() ) return value;
		if ( name == "AbilityCastRange" )
			return value * MathF.Max( 0f, 1f + Hero.GearAbilityRange * .01f );
		if ( name.EndsWith( "Radius", StringComparison.Ordinal ) )
			return value * MathF.Max( 0f, 1f + Hero.GearAbilityRadius * .01f );
		if ( name is "AbilityDuration" or "BuffDuration" or "CasterBuffDuration" or "DebuffDuration" )
			return value * MathF.Max( 0f, 1f + Hero.GearAbilityDuration * .01f );
		return value;
	}

	/// <summary>
	/// A property value with the game's spirit scaling applied, through the scale function on the property
	/// (<c>m_subclassScaleFunction</c>): a <c>scale_function_tech_damage</c> or
	/// <c>scale_function_healing_spirit_scale</c> carries <c>m_flStatScale</c>, the amount the value gains per point
	/// of spirit (the grenade's Damage is 60 at 0.6, the charge's 30 at 1.4). No such function, or spirit of zero,
	/// leaves the value as it went in; a tier that deepens the scale pays more per point of spirit.
	/// </summary>
	protected float Scaled( string property, float value )
	{
		if ( spiritPower == 0f || Slot.Data is null ) return value;
		var scale = Slot.UpgradedScale( property, DeadlockHeroData.StatScale( Slot.Data, property ), level );
		return scale == 0f ? value : value + spiritPower * scale;
	}

	/// <summary>
	/// A property's own scale at the rank being cast, without the spirit applied: what an ability multiplies a
	/// stat by (the hook's 0.7 of Bebop's light melee, the uppercut's 1), with the tier that deepens the scale folded
	/// in. A property the ability does not carry falls back.
	/// </summary>
	protected float Scale( string property, float fallback = 0f )
		=> Slot.Data?.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( property ) is null ? fallback
			: Slot.UpgradedScale( property, DeadlockHeroData.StatScale( Slot.Data, property ), level );

	/// <summary>The game's name for the modifier this ability leaves on a target (<c>ability_ice_grenade</c>).</summary>
	protected string ModifierName => Slot.Data?.GetStringProperty( "_class" ) ?? Slot.Key;

	/// <summary>
	/// The game's scale on this ability's damage against a boss: m_flBossDamageScale sits at the entry's top level,
	/// 0.5 on ten of the roster (citadel_ability_bebop_laser_beam, citadel_ability_storm_cloud), 0.2 on
	/// ability_stacking_damage, 0.75 on ability_necro_gravestone, and 1 on the other 677 that carry it.
	/// </summary>
	internal float BossDamageScale
		=> Slot.Data is null ? 1f : Slot.Data.GetFloatProperty( "m_flBossDamageScale", 1f );

	/// <summary>
	/// The game's stun for this ability at the rank being cast: its StunDuration as the bought tier leaves it. Built
	/// here rather than off the ability's VData so a tier reaches the stun; a zero duration stuns nothing, and no
	/// entry names a stun particle (none of the roster's modifiers registers StunDuration).
	/// </summary>
	protected DeadlockStatusSpec StunAtRank()
		=> new() { Attacker = Hero.GameObject, Name = ModifierName, Duration = Property( "StunDuration" ), Stunned = true };

	/// <summary>
	/// The game's movement slow for this ability at the rank being cast: SlowPercent over SlowDuration, wearing the
	/// particle its own slow modifier names.
	/// </summary>
	protected DeadlockStatusSpec SlowAtRank()
		=> new()
		{
			Attacker = Hero.GameObject,
			Name = ModifierName,
			Duration = Property( "SlowDuration" ),
			SlowPercent = Property( "SlowPercent" ),
			Particle = ModifierParticle( "SlowPercent" ),
		};

	/// <summary>
	/// The particle the status carrying <paramref name="property"/> wears, from the modifier that registers that
	/// property from the ability's values (m_vecAutoRegisterModifierValueFromAbilityPropertyName) in its
	/// m_strParticleEffect: 32 of the 77 roster modifiers that register SlowPercent name one
	/// (citadel_ability_fencer_throwblade's m_DebuffModifier: particles/abilities/fencer/fencer_sigil_debuff.vpcf).
	/// </summary>
	private string ModifierParticle( string property )
		=> StatusModifier( Slot.Data, property )?.GetStringProperty( "m_strParticleEffect" );

	private static KVObject StatusModifier( KVObject node, string property )
	{
		if ( node is null ) return null;
		foreach ( var (_, child) in node.Children )
		{
			if ( child is not { IsCollection: true } ) continue;
			if ( child.GetArray( "m_vecAutoRegisterModifierValueFromAbilityPropertyName" ) is { } registered )
				foreach ( var entry in registered )
					if ( (string)entry == property ) return child;
			if ( StatusModifier( child, property ) is { } nested ) return nested;
		}
		return null;
	}

	/// <summary>
	/// Damages every damageable in the sphere but the hero, the way the game's area hits do, applying
	/// <paramref name="status"/> to each with the game's own numbers. Targets higher than <paramref name="height"/>
	/// over the center (a leap's impact height) are missed.
	/// </summary>
	protected void DamageArea( Vector3 center, float radius, float damage, float height = 0f, DeadlockStatusSpec status = null )
	{
		if ( damage <= 0f || radius <= 0f ) return;
		damage *= Hero.ResourceDamageScale;
		DeadlockMapAudio.PlayEvent( Slot.ImpactSound, center );

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;
			if ( !IsEnemy( target ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			// An area hit is the engine's blast family, the one a listener cuts by damage rather than by force.
			DeadlockDamage.Tag( hit, "explosion" );
			DeadlockStatus.ScaleIncoming( target, hit );
			receiver.OnDamage( hit );
			Hero.NotifyAbilityHit( target, damage );
			DeadlockStatus.Apply( target, status );
		}
	}

	/// <summary>
	/// Applies <paramref name="status"/> to every damageable in the sphere but the hero, without touching their
	/// health: the auras that burn or slow on their own cadence while the cast runs (the flame dash's trail, the
	/// wall's slow).
	/// </summary>
	protected void StatusArea( Vector3 center, float radius, DeadlockStatusSpec status, float height = 0f )
	{
		if ( status is null || radius <= 0f ) return;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;
			if ( !IsEnemy( target ) ) continue;

			DeadlockStatus.Apply( target, status );
		}
	}

	/// <summary>
	/// The enemies a cone catches: within <paramref name="range"/> of the hero and no further than
	/// <paramref name="coneAngle"/> degrees off <paramref name="facingYaw"/>, nearest first, at most
	/// <paramref name="limit"/> of them (zero takes the lot). The game measures its cones from the caster's middle
	/// to the victim's, which is what the vertical offset does.
	/// </summary>
	protected List<GameObject> ConeTargets( float facingYaw, float coneAngle, float range, int limit = 0 )
		=> ConeTargets( Hero.WorldPosition, facingYaw, coneAngle, range, limit );

	/// <summary>The same cone with its own origin, for the shipped sweeps that sit behind the caster instead.</summary>
	protected List<GameObject> ConeTargets( Vector3 origin, float facingYaw, float coneAngle, float range, int limit = 0 )
	{
		var caught = new List<GameObject>();
		if ( range <= 0f || coneAngle <= 0f ) return caught;

		var half = coneAngle * 0.5f;
		var eye = origin + Vector3.Up * (Hero.StandingHeight * 0.6f);

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( origin, range + 64f ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( target ) ) continue;

			var toVictim = (target.WorldPosition + Vector3.Up * 32f) - eye;
			if ( toVictim.Length > range + 64f ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( toVictim ), facingYaw ) ) > half ) continue;

			caught.Add( target );
		}

		if ( caught.Count == 0 ) return caught;
		caught.Sort( ( a, b ) => (a.WorldPosition - origin).Length.CompareTo( (b.WorldPosition - origin).Length ) );
		if ( limit > 0 && caught.Count > limit )
			caught.RemoveRange( limit, caught.Count - limit );
		return caught;
	}

	/// <summary>
	/// Hits everything the cone catches for <paramref name="damage"/> and leaves <paramref name="status"/> on each,
	/// the way the game's cone abilities do, and returns how many units it caught.
	/// </summary>
	protected int DamageCone( float facingYaw, float coneAngle, float range, float damage, DeadlockStatusSpec status = null,
		int limit = 0, string victimParticle = null )
	{
		damage *= Hero.ResourceDamageScale;
		var facing = Rotation.FromYaw( facingYaw );
		var hits = 0;
		foreach ( var target in ConeTargets( facingYaw, coneAngle, range, limit ) )
		{
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
				Hero.NotifyAbilityHit( target, damage );
				if ( !string.IsNullOrWhiteSpace( victimParticle ) )
					Play( victimParticle, target.WorldPosition, facing, false );
			}
			DeadlockStatus.Apply( target, status );
			hits++;
		}
		return hits;
	}

	/// <summary>
	/// The enemies a segment catches: as close to the from→end line as <paramref name="radius"/>, the game's own
	/// reach for its line and beam casts.
	/// </summary>
	protected List<GameObject> LineTargets( Vector3 from, Vector3 end, float radius, int limit = 0 )
	{
		var caught = new List<GameObject>();
		if ( radius <= 0f ) return caught;

		var box = new BBox( Vector3.Min( from, end ) - Vector3.One * (radius + 64f), Vector3.Max( from, end ) + Vector3.One * (radius + 64f) );
		foreach ( var target in Hero.Scene.FindInPhysics( box ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( !IsEnemy( target ) ) continue;
			if ( SegmentDistance( target.WorldPosition + Vector3.Up * 32f, from, end ) > radius ) continue;

			caught.Add( target );
			if ( limit > 0 && caught.Count >= limit ) break;
		}
		return caught;
	}

	/// <summary>
	/// Hits everything a segment catches for <paramref name="damage"/> and leaves <paramref name="status"/> on each,
	/// returning how many units it caught.
	/// </summary>
	protected int DamageLine( Vector3 from, Vector3 end, float radius, float damage, DeadlockStatusSpec status = null, int limit = 0 )
	{
		damage *= Hero.ResourceDamageScale;
		var hits = 0;
		foreach ( var target in LineTargets( from, end, radius, limit ) )
		{
			if ( damage > 0f )
			{
				var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
				hit.Tags.Add( "ability" );
				DeadlockStatus.ScaleIncoming( target, hit );
				target.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
				Hero.NotifyAbilityHit( target, damage );
			}
			DeadlockStatus.Apply( target, status );
			hits++;
		}
		return hits;
	}

	/// <summary>
	/// The enemy a cast aimed at: the nearest one to <paramref name="point"/> within <paramref name="radius"/>, the
	/// way the game's unit-targeted casts take the body under the crosshair. Null: nothing is there.
	/// </summary>
	protected GameObject AimedUnit( Vector3 point, float radius )
	{
		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( point, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			var distance = (unit.WorldPosition - point).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = unit;
		}
		return best;
	}

	/// <summary>
	/// Throws a body the way the game's tosses do, under the cast's own <see cref="Air"/>: a hero's controller takes
	/// the velocity as a punch and flies on, and a lane trooper, which has no controller of its own, is moved by the
	/// carry instead of keeping its footing. False: the body is neither.
	/// </summary>
	protected bool Toss( GameObject body, Vector3 velocity )
		=> body.IsValid() && Hero.Launches.Toss( body, velocity, Air );

	/// <summary>
	/// The air physics this cast's tosses put on what they throw, from its own entry: FallSpeedMax, a terminal fall
	/// speed in metres a second (0.3m on drifter_shadow_mark, 10 on ability_chessmaster_forkpiece, 20 on
	/// ability_werewolf_kickflip); AirDrag, a rate a second (3 on drifter_shadow_mark, 0.8 on ability_werewolf_kickflip);
	/// TossDuration, the length they rule the flight (0.5 on citadel_ability_uppercut, 1 on
	/// ability_chessmaster_forkpiece). An entry that names none of them (ability_bookworm_knightbarrier,
	/// viscous_restorative_goo) leaves the plain punch.
	/// </summary>
	private DeadlockBodyCarry.Air Air
		=> new( MetresPerSecond( "FallSpeedMax" ), Property( "AirDrag" ), Property( "TossDuration" ) );

	// FallSpeedMax is metres a second whether or not the entry spells it; the tier ladder applies over that value.
	private float MetresPerSecond( string name )
		=> Slot.Data is null ? 0f : Slot.Upgraded( name, DeadlockHeroData.AbilitySpeed( Slot.Data, name ), level );

	/// <summary>Distance from a point to a from→end segment, what the line casts sweep by.</summary>
	protected static float SegmentDistance( Vector3 point, Vector3 from, Vector3 end )
	{
		var across = end - from;
		var along = Math.Clamp( Vector3.Dot( point - from, across ) / MathF.Max( Vector3.Dot( across, across ), 1f ), 0f, 1f );
		return (point - (from + across * along)).Length;
	}

	/// <summary>
	/// One-shot playback of an event the cast names outside its cast/impact pair. The game's loop events (the
	/// channel's m_strChannelLoopSound, a projectile's .Lp) ride <see cref="Loop"/>; a one-shot play of those would
	/// never stop, so they stay silent here.
	/// </summary>
	protected static void PlaySound( string eventName, Vector3 at )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, at );
	}

	/// <summary>
	/// The caster's own cue: a wind-up, a cast, a dash. It plays on the hero and follows it, so a cue that outlasts
	/// the moment it marks does not hang where the hero was standing.
	/// </summary>
	protected void PlaySound( string eventName )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, Hero.GameObject, Hero.WorldPosition );
	}

	/// <summary>A one-shot on a body the cast moves: a thrown body, an ally it carries.</summary>
	protected void PlaySound( string eventName, GameObject emitter, Vector3 at )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, emitter, at );
	}

	/// <summary>
	/// A loop the cast holds from the event it names, until the cast is over. It follows <paramref name="emitter"/>
	/// itself, so a channel's hum rides the caster and a throw's flight rides the thrown body.
	/// </summary>
	protected DeadlockSoundVoice Loop( string eventName, GameObject emitter, Vector3 at )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) || DeadlockMapAudio.PlayEventLoop( eventName, emitter, at ) is not { } voice ) return null;
		loops.Add( voice );
		return voice;
	}

	/// <summary>The caster's own loop: the channel's hum, the rocketeer's engine.</summary>
	protected DeadlockSoundVoice Loop( string eventName )
		=> Loop( eventName, Hero.GameObject, Hero.WorldPosition );

	/// <summary>A loop held at a point that does not move: an armed trap, a turret's own hum.</summary>
	protected DeadlockSoundVoice Loop( string eventName, Vector3 at )
		=> Loop( eventName, null, at );

	private readonly List<DeadlockSoundVoice> loops = [];

	/// <summary>Stops every loop the cast still holds, once the cast is over (the framework calls this after End).</summary>
	internal void StopLoops()
	{
		foreach ( var voice in loops )
			voice.Stop();
		loops.Clear();
	}

	/// <summary>
	/// The body the cast's own entry targets, resolved under the reticle before <see cref="Cast"/> runs.
	/// <see cref="LockTarget"/> fills it; a cast that acts on one unit reads it instead of the aim point.
	/// </summary>
	protected GameObject TargetedUnit { get; private set; }

	/// <summary>
	/// Whether the cast acts on one body. The entry answers first: m_eAbilityTargetingLocation UNIT with a
	/// target-assist cone (m_flTargetingConeAngle), rather than a sweep that takes every unit it catches
	/// (m_bCollectNearbyTargetsWithCone). The classes that act on the caster or on a placed point say so.
	/// </summary>
	internal virtual bool TargetsUnit
		=> Slot.Data is { } data &&
			data.GetStringProperty( "m_eAbilityTargetingLocation" ) == "CITADEL_ABILITY_TARGETING_LOCATION_UNIT" &&
			data.GetFloatProperty( "m_flTargetingConeAngle", 0f ) > 0f &&
			!data.GetBooleanProperty( "m_bCollectNearbyTargetsWithCone" );

	/// <summary>
	/// Resolves the body the entry's targeting contract names and answers whether the cast may run: the unit under
	/// the reticle, else the nearest one inside the entry's assist cone, of a class its m_nAbilityTargetTypes names
	/// and no further than the cast reaches. False refuses the press before it pays a cooldown, which is what stops
	/// a unit-targeted cast being thrown at empty ground.
	/// </summary>
	internal bool LockTarget( SceneTraceResult aim )
	{
		TargetedUnit = null;
		if ( !TargetsUnit ) return true;

		var reach = Property( "AbilityCastRange" );
		if ( reach <= 0f ) return true;

		var types = Slot.Data?.GetStringProperty( "m_nAbilityTargetTypes" ) ?? "";
		TargetedUnit = NearestTarget( aim, reach, types );
		return TargetedUnit.IsValid();
	}

	// What the reticle is on, else what stands in a small sphere around the aim point (a trace that stopped on the
	// ground in front of a body), else the nearest named body inside the entry's assist cone.
	private GameObject NearestTarget( SceneTraceResult aim, float reach, string types )
	{
		bool OnTarget( GameObject body ) =>
			body.IsValid() && body != Hero.GameObject && !Hero.GameObject.IsDescendant( body ) &&
			body.GetComponentInParent<Component.IDamageable>() is not null &&
			DeadlockUnitTargeting.Matches( Hero.GameObject, body, types ) &&
			(body.WorldPosition - Hero.WorldPosition).Length <= reach;

		if ( OnTarget( aim.GameObject ) ) return aim.GameObject;

		GameObject best = null;
		var closest = float.MaxValue;
		foreach ( var body in Hero.Scene.FindInPhysics( new Sphere( aim.EndPosition, 64f ) ) )
		{
			if ( !OnTarget( body ) ) continue;
			var distance = (body.WorldPosition - aim.EndPosition).Length;
			if ( distance >= closest ) continue;
			closest = distance;
			best = body;
		}
		if ( best.IsValid() ) return best;

		var cone = Slot.Data?.GetFloatProperty( "m_flTargetingConeAngle", 0f ) ?? 0f;
		if ( cone <= 0f ) return null;
		closest = reach;
		foreach ( var body in Hero.Scene.FindInPhysics( new Sphere( Hero.WorldPosition, reach ) ) )
		{
			if ( !OnTarget( body ) ) continue;
			var to = body.WorldPosition - Hero.WorldPosition;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( to ), Hero.EyeAngles.yaw ) ) > cone * 0.5f ) continue;
			if ( to.Length >= closest ) continue;
			closest = to.Length;
			best = body;
		}
		return best;
	}

	/// <summary>
	/// The unit a unit-targeted cast takes: the enemy the aim landed on when it stands in the cast's reach and inside
	/// the targeting cone, else the nearest enemy the cone catches - the game's own target assist, which is what lets
	/// a unit-target cast fire without a precise shot. Null leaves the cast with nothing to work on.
	/// </summary>
	protected GameObject UnitTarget( SceneTraceResult aim, float range, float coneAngle )
	{
		if ( range <= 0f ) return null;

		if ( AimedUnit( aim.EndPosition, 64f ) is { } aimed &&
			(aimed.WorldPosition - Hero.WorldPosition).Length <= range &&
			MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( aimed.WorldPosition - Hero.WorldPosition ), Hero.EyeAngles.yaw ) ) <= coneAngle * 0.5f )
			return aimed;

		var caught = ConeTargets( Hero.EyeAngles.yaw, coneAngle, range, 1 );
		return caught.Count > 0 ? caught[0] : null;
	}

	/// <summary>
	/// The friendly hero a unit-targeted cast takes, the ally side of <see cref="UnitTarget"/>: the one the aim landed
	/// on when it stands in reach and inside the cone the game aims with (m_flTargetingConeAngle, 45 for the knight's
	/// barrier), else the nearest ally the cone catches. The caster counts when something points at it (the game's
	/// ALLOW_SELF_CAST). Null: no ally there.
	/// </summary>
	protected GameObject AllyTarget( SceneTraceResult aim, float range, float coneAngle )
	{
		if ( range <= 0f ) return null;

		var aimed = aim.GameObject.IsValid() ? aim.GameObject.GetComponentInParent<DeadlockHero>() : null;
		if ( aimed is { Active: true, KnockedOut: false } picked &&
			(aimed == Hero || IsAlly( picked.GameObject )) &&
			(aimed.WorldPosition - Hero.WorldPosition).Length <= range &&
			MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( aimed.WorldPosition - Hero.WorldPosition ), Hero.EyeAngles.yaw ) ) <= coneAngle * 0.5f )
			return aimed.GameObject;

		GameObject best = null;
		var closest = range;
		foreach ( var ally in Hero.Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( ally == Hero || !IsAlly( ally.GameObject ) ) continue;
			var to = ally.WorldPosition - Hero.WorldPosition;
			if ( to.Length < 1f || to.Length > closest ) continue;
			if ( MathF.Abs( MathX.DeltaDegrees( DeadlockHero.YawOf( to ), Hero.EyeAngles.yaw ) ) > coneAngle * 0.5f ) continue;
			closest = to.Length;
			best = ally.GameObject;
		}
		return best;
	}

	/// <summary>Plays one of the cast's particles through the hero's own effect plumbing.</summary>
	protected DeadlockParticleEffect Play( string path, Vector3 origin, Rotation facing, bool follow,
		Transform? body = null, GameObject parent = null )
		=> Hero.PlayEffect( path, origin, facing, follow, body, parent: parent );

	private Model heroModel;
	private DeadlockAnimationGraph heroGraph;
	private bool changedBody;

	/// <summary>
	/// Wears another body for the cast: a form change whose model the ability's data names (Cat Form's cat, the
	/// Lycan Curse's wolf), with that model's own animgraph the way the hero's body is built. A model the mount hasn't
	/// recorded a graph for leaves the body as it was; <see cref="WearOwnBody"/> puts the hero back.
	/// </summary>
	protected void WearBody( string path )
	{
		if ( changedBody || string.IsNullOrWhiteSpace( path ) || !Hero.Body.IsValid() ) return;

		var model = Model.Load( DeadlockMounts.Path( path ) );
		if ( !model.IsValid() || !model.TryGetData<DeadlockAnimGraphs>( out var graphs ) ||
			graphs?.Graphs is not { Count: > 0 } references ) return;

		var animator = Hero.Body.GameObject.GetComponent<DeadlockAnimator>();
		heroModel = Hero.Body.Model;
		heroGraph = animator?.Graph;

		Hero.Body.Model = model;
		if ( animator.IsValid() )
			animator.Graph = DeadlockAnimationGraph.Find( references[0].Graph );
		changedBody = true;
	}

	/// <summary>Puts the hero's own body and graph back after <see cref="WearBody"/>.</summary>
	protected void WearOwnBody()
	{
		if ( !changedBody ) return;
		changedBody = false;
		if ( !Hero.Body.IsValid() ) return;

		Hero.Body.Model = heroModel;
		if ( Hero.Body.GameObject.GetComponent<DeadlockAnimator>() is { } animator )
			animator.Graph = heroGraph;
	}
}

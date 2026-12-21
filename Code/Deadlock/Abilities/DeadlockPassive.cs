using System;

namespace Deadlock;

/// <summary>
/// A hero's passive slot, alive for as long as the hero's data is loaded: the game's own always-on ability, built
/// when the hero loads and released when it changes or is knocked out. Host only, a client builds none. Nothing here
/// is ever cast: the passive answers the events the hero's own files report (a weapon hit, damage taken, a kill, a
/// knockout), which is the shape scripts/abilities.vdata gives these abilities - every one of them activates on
/// <c>CITADEL_ABILITY_ACTIVATION_PASSIVE</c> and names no key.
/// <para>
/// The numbers come from the ability's own entry, with the spirit scale its properties carry, the way a cast reads
/// its own.
/// </para>
/// </summary>
public abstract class DeadlockPassive
{
	private readonly DeadlockHero hero;

	protected DeadlockPassive( DeadlockHero hero, DeadlockHeroData.Slot slot )
	{
		this.hero = hero;
		baseSlot = slot;
		Retune( hero.SignatureLevel( hero.SlotIndexOf( slot ) ) );
	}

	private readonly DeadlockHeroData.Slot baseSlot;
	private int level;

	/// <summary>
	/// Puts the passive on a rank: the bought tier's numbers from here on, without dropping what it is carrying
	/// (Haze's stacks, Drifter's kills).
	/// </summary>
	internal void Retune( int rank )
	{
		level = rank;
		Slot = baseSlot.At( rank );
	}

	protected DeadlockHero Hero => hero;

	public DeadlockHeroData.Slot Slot { get; private set; }

	/// <summary>Whether the passive is doing anything right now: knocked out, it is quiet.</summary>
	protected bool Alive => hero.IsValid() && hero.Active && !hero.KnockedOut;

	/// <summary>An ability property from the game's VData, in the units the ability's own reader uses, with the tiers bought up to the rank folded in.</summary>
	protected float Property( string name, float fallback = 0f )
		=> Slot.Data is null ? fallback : Slot.Upgraded( name, DeadlockHeroData.AbilityProperty( Slot.Data, name, fallback ), level );

	/// <summary>
	/// A property with the game's spirit scaling on it (the burn's DPS at 0.66 a point, Crackshot's Damage at 0.9). A
	/// passive runs the whole time, so it reads the hero's spirit as it stands, not a cast's snapshot; a tier that
	/// deepens the scale pays more per point.
	/// </summary>
	protected float Scaled( string property, float value )
	{
		if ( Slot.Data is null ) return value;
		var scale = Slot.UpgradedScale( property, DeadlockHeroData.StatScale( Slot.Data, property ), level );
		var spirit = hero.TechPower;
		return scale == 0f || spirit == 0f ? value : value + spirit * scale;
	}

	/// <summary>One of the ability's own modifiers, by the name the VData gives the sub-collection.</summary>
	protected KVObject Modifier( string name ) => Slot.Data?.GetSubCollection( name );

	/// <summary>Whether a unit is on another team (a passive never procs on its own side).</summary>
	protected bool IsEnemy( GameObject target )
		=> DeadlockLaneRoutes.Hostile( hero.GameObject, target );

	/// <summary>Called once, with the hero loaded and alive.</summary>
	internal virtual void Apply() { }

	/// <summary>Called when the hero changes: nothing of the passive may outlive it.</summary>
	internal virtual void Release() { }

	/// <summary>
	/// The cast bar this passive asks for while it holds the hero down: the game's forced default bar over its own
	/// window (the revive's RespawnDelay). Null when it is holding nothing.
	/// </summary>
	internal virtual (string Name, float Elapsed, float Total, bool Channeling)? BarProgress => null;

	/// <summary>The hero's own update, while it stands.</summary>
	internal virtual void Tick( float dt ) { }

	/// <summary>A pellet of the hero's weapon struck a unit, for the damage the volley summed onto it.</summary>
	internal virtual void OnPrimaryHit( GameObject target, float damage, bool headshot ) { }

	/// <summary>The hero took damage, after its resists. Incoming damage the passive cares about is the raw number.</summary>
	internal virtual void OnDamaged( float damage ) { }

	/// <summary>The hero killed another hero. A passive that pays for any kill also hears <see cref="OnNpcKill"/>.</summary>
	internal virtual void OnKill( GameObject victim ) { }

	/// <summary>The hero killed a body that is not a hero: a trooper, a camp's creature, an objective.</summary>
	internal virtual void OnNpcKill( GameObject victim ) { }

	/// <summary>
	/// The hero was knocked out. False leaves the knockout to the hero's own recovery; true means the passive holds it
	/// (Victor's reanimation) and <see cref="HoldRespawn"/> answers for it from then on.
	/// </summary>
	internal virtual bool OnDeath() => false;

	/// <summary>Advances a held knockout: true keeps the hero down, false lets the hero come back.</summary>
	internal virtual bool HoldRespawn() => false;

	/// <summary>Flat weapon damage the passive adds to each hit (Haze's stacks, Necro's steal, Drifter's kills).</summary>
	internal virtual float DamageBonus => 0f;

	/// <summary>Scale on the hero's weapon damage against one target (Drifter's isolation amp).</summary>
	internal virtual float DamageScale( GameObject target ) => 1f;

	/// <summary>Health a second the passive regenerates (Abrams' Beefy).</summary>
	internal virtual float HealthRegen => 0f;

	/// <summary>Scale on the hero's slide speed (Vyper's Snake Dash).</summary>
	internal virtual float SlideScale => 1f;

	/// <summary>Spirit resist the passive is holding (Necro's stolen resist).</summary>
	internal virtual float TechResist => 0f;

	/// <summary>Deals ability damage to one unit, the way a cast's area hit does.</summary>
	protected void Damage( GameObject target, float amount )
	{
		if ( amount <= 0f || !target.IsValid() || !IsEnemy( target ) ) return;
		if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) return;

		var hit = new DamageInfo { Attacker = hero.GameObject, Position = target.WorldPosition, Damage = amount };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( target, hit );
		receiver.OnDamage( hit );
	}

	/// <summary>
	/// Damages every enemy in a sphere, the way an ability's burst does: the same team rule, height cut-off and status
	/// the mount's casts apply.
	/// </summary>
	protected void DamageAround( Vector3 center, float radius, float amount, DeadlockStatusSpec status = null, float height = 0f )
	{
		if ( radius <= 0f ) return;

		foreach ( var target in hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == hero.GameObject || hero.GameObject.IsDescendant( target ) ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;
			if ( !IsEnemy( target ) ) continue;
			Damage( target, amount );
			DeadlockStatus.Apply( target, status );
		}
	}

	/// <summary>Plays one of the passive's own particles through the hero's effect plumbing.</summary>
	protected void Play( string path, Vector3 origin, Rotation facing, bool follow = false, GameObject parent = null )
	{
		if ( !string.IsNullOrWhiteSpace( path ) )
			hero.PlayEffect( path, origin, facing, follow, parent: parent );
	}

	/// <summary>Plays one of the passive's one-shot sound events (a loop would never stop).</summary>
	protected static void Sound( string eventName, Vector3 at )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, at );
	}

	/// <summary>The hero's own cue: it plays on the hero and follows it.</summary>
	protected void Sound( string eventName )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, Hero.GameObject, Hero.WorldPosition );
	}

	/// <summary>The cue of a body the passive moves: a target it procs on, a body it raises.</summary>
	protected void Sound( string eventName, GameObject emitter, Vector3 at )
	{
		if ( DeadlockMapAudio.IsOneShot( eventName ) ) DeadlockMapAudio.PlayEvent( eventName, emitter, at );
	}

	/// <summary>An ability's modifier where the VData keeps it in an array (m_AutoIntrinsicModifiers), or null.</summary>
	protected KVObject FirstIntrinsic
	{
		get
		{
			if ( Slot.Data is not { } data ) return null;
			var array = data["m_AutoIntrinsicModifiers"];
			return array is { IsArray: true } && array.Count > 0 ? array[0] : null;
		}
	}

	/// <summary>The passive for one slot, by the entry it names or the class it wears, or null for one with no mechanic here.</summary>
	internal static DeadlockPassive Create( DeadlockHero hero, DeadlockHeroData.Slot slot ) => slot.Key switch
	{
		// By the entry, not its class: the wither wears ability_necro_hauntingskull's class, which is Necro's jar.
		"ability_necro_wither" => new DeadlockWither( hero, slot ),
		_ => ByClass( hero, slot ),
	};

	/// <summary>The passive an ability class names, for the entries whose class is the ability's own.</summary>
	private static DeadlockPassive ByClass( DeadlockHero hero, DeadlockHeroData.Slot slot ) => slot.Kind switch
	{
		"ability_afterburn" => new DeadlockAfterburn( hero, slot ),
		"citadel_ability_passive_beefy" => new DeadlockBeefy( hero, slot ),
		"ability_stacking_damage" => new DeadlockStackingDamage( hero, slot ),
		"ability_crackshot" => new DeadlockCrackshot( hero, slot ),
		"ability_snake_dash" => new DeadlockSnakeDash( hero, slot ),
		"ability_vampirebat_lovebites" => new DeadlockLovebites( hero, slot ),
		"ability_drifter_hunger" => new DeadlockHunger( hero, slot ),
		"ability_frank_revive" => new DeadlockRevive( hero, slot ),
		"ability_necro_fear" => new DeadlockStolenStats( hero, slot ),
		// The one castable slot with a passive in it: Mirage's Sand Phantom casts nothing and procs off its bullets.
		"mirage_sand_phantom" => new DeadlockSandPhantom( hero, slot ),
		// Casts on a key like every other ultimate; the passive is the rage bar its cast spends.
		"ability_werewolf_transformation" => new DeadlockLycanCurse( hero, slot ),
		_ => null,
	};
}

using System;

namespace Deadlock;

/// <summary>
/// One cast of one of a hero's abilities: its shape comes from the game's own ability class (the slot's
/// <c>_class</c>), its numbers from the game's VData. <see cref="DeadlockAbilities"/> starts the casts and runs
/// them until they finish, the hero is knocked out or the hero changes.
/// </summary>
public abstract class DeadlockAbility
{
	protected DeadlockAbility( DeadlockHero hero, DeadlockHeroData.Slot slot )
	{
		Hero = hero;
		Slot = slot;
		// The shop keeps the gear's spirit total (the store owns the one place the items are summed). A cast
		// exists for one cast, so this is its spirit for life.
		spiritPower = hero.Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active )?.TechPower( hero.GameObject ) ?? 0f;
	}

	protected DeadlockHero Hero { get; }
	protected DeadlockHeroData.Slot Slot { get; }

	private DeadlockStore store;

	/// <summary>The pawn's store, for the team checks the game's area effects and heals obey.</summary>
	protected DeadlockStore Store => store ??= Hero.Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active );

	/// <summary>Whether a target is on another team (the game's abilities never damage or slow their own side).</summary>
	protected bool IsEnemy( GameObject target )
		=> Store is not { } team || team.Team( target ) != team.Team( Hero.GameObject );

	/// <summary>
	/// The hero's spirit from its mounted gear, read once at the cast. Scales the casts' damage and healing the
	/// game's way, per the scale function on each property.
	/// </summary>
	protected float SpiritPower => spiritPower;
	private readonly float spiritPower;

	/// <summary>Whether the cast drives the hero's movement itself while it runs (a charge does).</summary>
	public virtual bool ClaimsMovement => false;

	/// <summary>Speed the cast adds to the hero's run while it lasts (an ice path underfoot).</summary>
	public virtual float MoveSpeedBonus => 0f;

	/// <summary>Extra run speed while out of combat, on top of <see cref="MoveSpeedBonus"/>.</summary>
	public virtual float SprintSpeedBonus => 0f;

	/// <summary>Set once the cast has done all it does; the framework then lets it go.</summary>
	public bool Finished { get; private set; }

	/// <summary>
	/// Starts the cast at the aimed point. False leaves everything as it was, the slot's cooldown with it.
	/// </summary>
	public abstract bool Cast( SceneTraceResult aim );

	/// <summary>Runs the cast each update. A cast that claims movement moves the hero from <see cref="Move"/>.</summary>
	public virtual void Tick( float dt ) { }

	public virtual void Move( float dt ) { }

	/// <summary>
	/// Stops whatever the cast keeps playing. Also the cleanup on knockouts and hero switches, so it must not
	/// assume the cast is still in shape.
	/// </summary>
	public virtual void End() { }

	protected void Finish() => Finished = true;

	/// <summary>An ability property from the game's VData, meters converted to game units.</summary>
	protected float Property( string name, float fallback = 0f )
		=> Slot.Data is null ? fallback : DeadlockHeroData.AbilityProperty( Slot.Data, name, fallback );

	/// <summary>
	/// A property value with the game's own spirit scaling applied. The game scales an ability property through the
	/// scale function on it (<c>m_subclassScaleFunction</c>): a <c>scale_function_tech_damage</c> or a
	/// <c>scale_function_healing_spirit_scale</c> carries <c>m_flStatScale</c>, the amount the value gains per point
	/// of spirit (the grenade's Damage is 60 at 0.6, the charge's 30 at 1.4). A property with no such function, or
	/// gear spirit of zero, comes back as it went in.
	/// </summary>
	protected float Scaled( string property, float value )
	{
		if ( spiritPower == 0f || Slot.Data is null ) return value;
		var scale = Slot.Data.GetSubCollection( "m_mapAbilityProperties" )?.GetSubCollection( property )?
			.GetSubCollection( "m_subclassScaleFunction" )?.GetFloatProperty( "m_flStatScale" ) ?? 0f;
		return scale == 0f ? value : value + spiritPower * scale;
	}

	/// <summary>
	/// Damages every damageable in the sphere but the hero, the way the game's area hits do, applying
	/// <paramref name="status"/> to each and leaving it stunned or slowed by the game's own numbers. Targets higher
	/// than <paramref name="height"/> over the center (a leap's impact height) are missed.
	/// </summary>
	protected void DamageArea( Vector3 center, float radius, float damage, float height = 0f, DeadlockStatusSpec status = null )
	{
		if ( damage <= 0f || radius <= 0f ) return;
		DeadlockMapAudio.PlayEvent( Slot.ImpactSound, center );

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || target.IsDescendant( Hero.GameObject ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;
			if ( !IsEnemy( target ) ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			receiver.OnDamage( hit );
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
			if ( !target.IsValid() || target == Hero.GameObject || target.IsDescendant( Hero.GameObject ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is null ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;
			if ( !IsEnemy( target ) ) continue;

			DeadlockStatus.Apply( target, status );
		}
	}

	/// <summary>Distance from a point to a from→end segment, what the line casts sweep by.</summary>
	protected static float SegmentDistance( Vector3 point, Vector3 from, Vector3 end )
	{
		var across = end - from;
		var along = Math.Clamp( Vector3.Dot( point - from, across ) / MathF.Max( Vector3.Dot( across, across ), 1f ), 0f, 1f );
		return (point - (from + across * along)).Length;
	}

	/// <summary>
	/// One-shot playback of an event the cast names outside its cast/impact pair. The game's loop events (the
	/// channel's m_strChannelLoopSound, a projectile's .Lp) ride their own sources; a one-shot play of those would
	/// never stop, so they stay silent here.
	/// </summary>
	protected static void PlaySound( string eventName, Vector3 at )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) ) return;
		if ( eventName.EndsWith( "Loop", StringComparison.OrdinalIgnoreCase ) || eventName.EndsWith( ".Lp", StringComparison.OrdinalIgnoreCase ) ) return;
		DeadlockMapAudio.PlayEvent( eventName, at );
	}

	/// <summary>Plays one of the cast's particles through the hero's own effect plumbing.</summary>
	protected DeadlockParticleEffect Play( string path, Vector3 origin, Rotation facing, bool follow,
		Transform? body = null, GameObject parent = null )
		=> Hero.PlayEffect( path, origin, facing, follow, body, parent: parent );
}

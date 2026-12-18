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
	}

	protected DeadlockHero Hero { get; }
	protected DeadlockHeroData.Slot Slot { get; }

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
	/// Damages every damageable in the sphere but the hero, the way the game's area hits do, applying
	/// <paramref name="status"/> to each and leaving it stunned or slowed by the game's own numbers. Targets higher
	/// than <paramref name="height"/> over the center (a leap's impact height) are missed.
	/// </summary>
	protected void DamageArea( Vector3 center, float radius, float damage, float height = 0f, DeadlockStatusSpec status = null )
	{
		if ( damage <= 0f || radius <= 0f ) return;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || target.IsDescendant( Hero.GameObject ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver ) continue;
			if ( height > 0f && target.WorldPosition.z - center.z > height ) continue;

			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = damage };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			receiver.OnDamage( hit );
			DeadlockStatus.Apply( target, status );
		}
	}

	/// <summary>Plays one of the cast's particles through the hero's own effect plumbing.</summary>
	protected DeadlockParticleEffect Play( string path, Vector3 origin, Rotation facing, bool follow,
		Transform? body = null, GameObject parent = null )
		=> Hero.PlayEffect( path, origin, facing, follow, body, parent: parent );
}

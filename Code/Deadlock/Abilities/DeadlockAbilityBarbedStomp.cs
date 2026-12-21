using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Thumper's second ability (thumper_ability_2): a stomp that sends a wave out along the look to StompRange (25m),
/// stepping one BarbedWireRadius (4m) every ImpactInterval (0.1) so each impact tiles the ground the one before it
/// covered. Each step strikes what stands within that radius and no higher than VerticalDifferenceTolerance (2.5m)
/// over it for Damage (125, spirit-scaled), once per wave, and leaves its own patch of barbed wire.
/// <para>
/// The wire stands AbilityDuration (6): every BarbedWireTickRate (0.5) it slows what is in it by BarbedWireSlow (40)
/// per cent and burns BarbedWireDPS (10, spirit-scaled), and charges BarbedWireDamagePerMeter (30) for each metre a
/// body travels through it. The entry's m_BarbedWireAuraModifier is the aura those two carry; its
/// GLOW_THROUGH_WALLS_TO_ENEMY state has no reader here. TechCleaveExpireTime (0.2) is the game's window on a
/// victim's cleave, and a wave that strikes each body once has nothing to expire it.
/// </para>
/// </summary>
public sealed class DeadlockAbilityBarbedStomp : DeadlockAbility
{
	private Vector3 direction;
	private float stepCarry;
	private float travelled;
	private float wireLeft;
	private float wireCarry;
	private readonly List<Vector3> wire = [];
	private readonly HashSet<GameObject> struck = [];
	private readonly Dictionary<GameObject, Vector3> lastSeen = [];

	public DeadlockAbilityBarbedStomp( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "StompRange" ) <= 0f || WireRadius <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		stepCarry = 0f;
		travelled = 0f;
		wireLeft = 0f;
		wireCarry = 0f;
		wire.Clear();
		struck.Clear();
		lastSeen.Clear();
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		var range = Property( "StompRange" );

		// The wave walks its range one wire radius per impact interval, so consecutive impacts leave no ground between them.
		if ( travelled < range )
		{
			stepCarry -= dt;
			while ( stepCarry <= 0f && travelled < range )
			{
				Step();
				stepCarry += MathF.Max( Property( "ImpactInterval", 0.1f ), 0.01f );
			}
			if ( travelled < range ) return;

			wireLeft = Slot.Duration;
			return;
		}

		wireLeft -= dt;
		if ( wireLeft <= 0f )
		{
			Finish();
			return;
		}

		wireCarry -= dt;
		if ( wireCarry > 0f ) return;
		wireCarry = MathF.Max( Property( "BarbedWireTickRate", 0.5f ), 0.05f );
		WireAura( wireCarry );
	}

	// One impact of the wave where it has reached, striking what it rolls over and leaving the wire behind it.
	private void Step()
	{
		var at = Ground( Hero.WorldPosition + direction * travelled );
		Play( Slot.Data?.GetStringProperty( "m_StompParticle" ), at, Rotation.LookAt( direction ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strStompExplosionSound" ), at );
		Play( WireParticle, at, Rotation.Identity, false );
		wire.Add( at );

		var damage = Scaled( "Damage", Property( "Damage" ) );
		foreach ( var unit in InWire( at ) )
			if ( struck.Add( unit ) )
				Hit( unit, damage );

		travelled += WireRadius;
	}

	private void WireAura( float seconds )
	{
		var inWire = new HashSet<GameObject>();
		foreach ( var point in wire )
			foreach ( var unit in InWire( point ) )
				inWire.Add( unit );

		// A body that has left the wire forgets where it stood, so walking back in pays only for the metres walked in it.
		foreach ( var unit in new List<GameObject>( lastSeen.Keys ) )
			if ( !inWire.Contains( unit ) )
				lastSeen.Remove( unit );

		var modifier = Slot.Data?.GetSubCollection( "m_BarbedWireAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );
		var burn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = modifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = seconds * 1.2f,
			SlowPercent = Property( "BarbedWireSlow", 40f ),
			DamagePerSecond = Scaled( "BarbedWireDPS", Property( "BarbedWireDPS", 10f ) ),
			TickInterval = MathF.Max( Property( "BarbedWireTickRate", 0.5f ), 0.05f ),
			Particle = modifier?.GetStringProperty( "m_strParticleEffect" ),
		};
		var perMetre = Scaled( "BarbedWireDamagePerMeter", Property( "BarbedWireDamagePerMeter", 30f ) );

		foreach ( var unit in inWire )
		{
			DeadlockStatus.Apply( unit, burn );

			var here = unit.WorldPosition;
			if ( perMetre > 0f && lastSeen.TryGetValue( unit, out var before ) && (here - before).Length > 1f )
				Hit( unit, perMetre * (here - before).Length / DeadlockHeroData.UnitsPerMeter );
			lastSeen[unit] = here;
		}
	}

	private IEnumerable<GameObject> InWire( Vector3 at )
	{
		var height = Property( "VerticalDifferenceTolerance", 2.5f * DeadlockHeroData.UnitsPerMeter );
		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( at, WireRadius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;
			if ( height > 0f && unit.WorldPosition.z - at.z > height ) continue;
			yield return unit;
		}
	}

	private void Hit( GameObject unit, float damage )
	{
		if ( damage <= 0f ) return;

		damage *= Hero.ResourceDamageScale;
		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = damage };
		hit.Tags.Add( "ability" );
		DeadlockDamage.Tag( hit, "explosion" );
		DeadlockStatus.ScaleIncoming( unit, hit );
		unit.GetComponentInParent<Component.IDamageable>().OnDamage( hit );
		Hero.NotifyAbilityHit( unit, damage );
	}

	// The wire sits on the ground the wave crosses, however far below the caster that ground is.
	private Vector3 Ground( Vector3 at )
	{
		var drop = Hero.Scene.Trace.Ray( at + Vector3.Up * 64f, at - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		return drop.Hit && !drop.StartedSolid ? drop.EndPosition : at;
	}

	private float WireRadius => Property( "BarbedWireRadius", 4f * DeadlockHeroData.UnitsPerMeter );

	private string WireParticle => Slot.Data?.GetSubCollection( "m_BarbedWireAuraModifier" )?.GetStringProperty( "m_AoEParticle" );
}

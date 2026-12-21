using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Thumper's ultimate (thumper_ability_4): a cyclone cast where the hero stands that runs TornadoSpeed (350) along the
/// look for Duration (4), riding DistanceAboveGround (2m) over the ground it crosses. Every quarter second it draws
/// what stands inside Radius (15m) toward itself at InitialForce (300) plus PushAccel (1000) for each second it has
/// been up, a body that walks on its own going no faster than PushNPCSpeed (800). It climbs to ground higher than its
/// own at once and settles onto ground lower than it at DropDownRate (2) metres a second, which is the ClimbHeight
/// (1m) the entry gives the trace room for; the victims wear the aura's own particle and the ending plays its
/// m_sEndSound. The entry carries no damage, so the cyclone carries none.
/// </summary>
public sealed class DeadlockAbilityCyclone : DeadlockAbility
{
	private GameObject cyclone;
	private DeadlockParticleEffect body;
	private Vector3 direction;
	private float left;
	private float age;
	private float pullCarry;
	private readonly List<GameObject> pulled = [];

	public DeadlockAbilityCyclone( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Radius" ) <= 0f || Property( "Duration" ) <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		left = Property( "Duration", 4f );
		age = 0f;
		pullCarry = 0f;
		pulled.Clear();

		cyclone = new GameObject( true, "Cyclone" );
		cyclone.WorldPosition = Hero.WorldPosition + Vector3.Up * Property( "DistanceAboveGround", 2f * DeadlockHeroData.UnitsPerMeter );
		body = Play( StatusParticle, cyclone.WorldPosition, Rotation.Identity, false, parent: cyclone );

		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !cyclone.IsValid() || left <= 0f )
		{
			Finish();
			return;
		}

		left -= dt;
		age += dt;
		Advance( dt );
		pullCarry -= dt;
		if ( pullCarry > 0f ) return;
		pullCarry = 0.25f;
		Pull( Property( "InitialForce", 300f ) + Property( "PushAccel", 1000f ) * age );
	}

	public override void End()
	{
		var place = cyclone.IsValid() ? cyclone : Hero.GameObject;
		PlaySound( Slot.Data?.GetSubCollection( "m_PullAOEModifier" )?.GetStringProperty( "m_sEndSound" ), place, place.WorldPosition );

		// The carry holds a body until it reaches its anchor; a cyclone that is gone must not keep dragging them.
		foreach ( var unit in pulled )
			if ( unit.IsValid() )
				Hero.Launches.Release( unit );
		pulled.Clear();

		DeadlockHero.StopEffect( ref body );
		if ( cyclone.IsValid() )
			cyclone.Destroy();
		cyclone = null;
	}

	private void Advance( float dt )
	{
		var at = cyclone.WorldPosition + direction * (Property( "TornadoSpeed", 350f ) * dt);
		var above = Property( "DistanceAboveGround", 2f * DeadlockHeroData.UnitsPerMeter );
		var room = Property( "ClimbHeight", 1f * DeadlockHeroData.UnitsPerMeter );

		var drop = Hero.Scene.Trace.Ray( at + Vector3.Up * (above + room), at - Vector3.Up * (above * 2f + room) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		if ( drop.Hit && !drop.StartedSolid )
		{
			var ground = drop.EndPosition.z + above;
			at = at.WithZ( ground >= at.z ? ground : MathF.Max( ground, at.z - Property( "DropDownRate", 2f ) * DeadlockHeroData.UnitsPerMeter * dt ) );
		}

		cyclone.WorldPosition = at;
	}

	private void Pull( float speed )
	{
		var radius = Property( "Radius", 15f * DeadlockHeroData.UnitsPerMeter );
		var npcCap = Property( "PushNPCSpeed", 800f );
		var modifier = Slot.Data?.GetSubCollection( "m_PullAOEModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );
		var worn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = modifier?.GetStringProperty( "_my_subclass_name" ) ?? Slot.Key,
			Duration = 0.3f,
			Particle = modifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( cyclone.WorldPosition, radius ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is null || !IsEnemy( unit ) ) continue;

			// A hero's controller is drawn in at the entry's own speed; a body that walks on its own is held to PushNPCSpeed.
			var drawn = unit.GetComponentInParent<DeadlockHero>().IsValid() ? speed : MathF.Min( speed, npcCap );
			Hero.Launches.Pull( unit, cyclone.WorldPosition, drawn );
			if ( !pulled.Contains( unit ) )
				pulled.Add( unit );

			DeadlockStatus.Apply( unit, worn );
		}
	}

	private string StatusParticle
		=> Slot.Data?.GetSubCollection( "m_PullAOEModifier" )?.GetStringProperty( "m_strParticleStatusEffect" );
}

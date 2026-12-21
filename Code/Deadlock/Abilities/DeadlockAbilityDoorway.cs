using System;

namespace Deadlock;

/// <summary>
/// The Doorman's Doorway (ability_doorman_doorway): a door goes down at the aimed point, within DoorwayDistance
/// (65m), and its pair at the caster, both standing for AbilityDuration (15) and wearing the game's own models and
/// place, open and expire particles and sounds. A hero that walks into either door comes out of the other, the game's
/// walk-through without the momentum it carries through the portal.
/// </summary>
public sealed class DeadlockAbilityDoorway : DeadlockAbility
{
	private const float OpeningRadius = 48f;
	private const float StepCooldown = 0.5f;

	private GameObject here;
	private GameObject there;
	private Vector3 near;
	private Vector3 far;
	private float left;
	private float carry;
	private DeadlockParticleEffect place;

	public DeadlockAbilityDoorway( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Slot.Duration <= 0f ) return false;

		var across = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var reach = Scaled( "DoorwayDistance", Property( "DoorwayDistance", 65f * DeadlockHeroData.UnitsPerMeter ) );
		far = across.Length > reach && across.Length > 1f ? Hero.WorldPosition + across.Normal * reach : aim.EndPosition;
		near = Hero.WorldPosition - Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal * 32f;

		here = Door( near, Hero.EyeAngles.yaw );
		there = Door( far, DeadlockHero.YawOf( far - near ) );
		left = Slot.Duration;
		carry = StepCooldown;

		place = Play( Slot.Data?.GetStringProperty( "m_PlaceDoorParticle" ), far, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		Play( Slot.Data?.GetStringProperty( "m_CastParticle" ), near, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_DoorPlaceSound" ), far );
		PlaySound( Slot.Data?.GetStringProperty( "m_DoorStartCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		carry -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		if ( carry > 0f ) return;

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( near, OpeningRadius ) ) )
		{
			if ( Step( unit, far ) ) return;
		}

		foreach ( var unit in Hero.Scene.FindInPhysics( new Sphere( far, OpeningRadius ) ) )
		{
			if ( Step( unit, near ) ) return;
		}
	}

	private bool Step( GameObject unit, Vector3 to )
	{
		if ( !unit.IsValid() ) return false;
		if ( unit.GetComponentInParent<DeadlockHero>() is not { Active: true } hosted ) return false;
		if ( DeadlockStatus.IsStunned( unit ) || DeadlockStatus.IsHeld( unit ) ) return false;

		carry = StepCooldown;
		PlaySound( Slot.Data?.GetStringProperty( "m_DoorOpenStartSound" ), unit.WorldPosition );
		PlaySound( Slot.Data?.GetStringProperty( "m_DoorOpenEndSound" ), to );
		hosted.WorldPosition = to + Vector3.Up * 8f;
		hosted.Controller.Velocity = Vector3.Zero;
		return true;
	}

	private GameObject Door( Vector3 at, float yaw )
	{
		var door = new GameObject( true, "Doorway" );
		door.WorldPosition = at;
		door.WorldRotation = Rotation.FromYaw( yaw );

		var model = Slot.Data?.GetStringProperty( "m_hDoorModel" );
		if ( !string.IsNullOrWhiteSpace( model ) )
			door.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );

		return door;
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref place );
		if ( here.IsValid() ) here.Destroy();
		if ( there.IsValid() ) there.Destroy();
		here = null;
		there = null;
		PlaySound( Slot.Data?.GetStringProperty( "m_DoorExpireSound" ), far );
		Play( Slot.Data?.GetStringProperty( "m_DoorDestructionParticle" ), far, Rotation.Identity, false );
		left = 0f;
	}
}

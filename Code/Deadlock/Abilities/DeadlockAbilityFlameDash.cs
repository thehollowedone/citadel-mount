using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Infernus' Flame Dash (ability_flame_dash): a burst of speed along the hero's look at the game's own dash speed
/// (12m/s on the ground, 8m/s in the air) that drops the game's ground flame every GroundAuraSpacing (1m) behind
/// it. Each patch burns for GroundFlameDuration (4) at the game's DPS (30, spirit-scaled) out to FlameAuraRadius
/// (4.5m), applied every TickRate (0.5) through the game's own burn modifier, and keeps burning after the dash ends
/// on the wall it hits or its duration. The game's jump boost and slow resistance ride systems this package
/// doesn't reach.
/// </summary>
public sealed class DeadlockAbilityFlameDash : DeadlockAbility
{
	public override bool ClaimsMovement => dashLeft > 0f;

	private Vector3 direction;
	private float dashLeft;
	private float patchCarry;
	private float auraCarry;
	private GameObject trailRoot;
	private DeadlockParticleEffect flame;
	private readonly List<(GameObject Patch, float Left)> patches = [];

	public DeadlockAbilityFlameDash( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DashSpeed" ) <= 0f || Property( "DPS" ) <= 0f ) return false;
		if ( string.IsNullOrWhiteSpace( TrailParticle ) ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		dashLeft = Slot.Duration;
		patchCarry = 0f;
		auraCarry = 0f;
		patches.Clear();
		trailRoot = new GameObject( true, "Flame Trail" );
		trailRoot.WorldPosition = Hero.WorldPosition;
		flame = Play( TrailParticle, Hero.WorldPosition, Rotation.LookAt( direction ), true );
		PlaySound( StartSound, Hero.WorldPosition );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( dashLeft <= 0f ) return;
		var controller = Hero.Controller;

		dashLeft -= dt;
		// A held stun or a knockout ends the dash where it is, the fire staying behind.
		if ( DeadlockStatus.IsHeld( Hero.GameObject ) )
			dashLeft = 0f;

		var speed = controller.IsOnGround ? Property( "DashSpeed" ) : Property( "DashAirSpeed", Property( "DashSpeed" ) );
		var velocity = direction * speed;
		velocity = velocity.WithZ( controller.IsOnGround ? 0f : controller.Velocity.z - Hero.EffectiveGravity * dt );
		controller.Velocity = velocity;
		controller.Move();

		// The game drops its ground flame a spacing apart along the dash.
		patchCarry -= speed * dt;
		if ( patchCarry <= 0f )
		{
			patchCarry = PatchSpacing;
			DropPatch();
		}

		// The dash stops at the first wall, the fire staying behind.
		if ( WallAhead( speed, dt ) )
			dashLeft = 0f;
	}

	public override void Tick( float dt )
	{
		// The dropped patches burn their own seconds; the game's re-applied burn modifier does the damage.
		auraCarry -= dt;
		if ( auraCarry <= 0f )
		{
			auraCarry = MathF.Max( Property( "TickRate", 0.5f ), 0.05f );
			if ( dashLeft > 0f )
				StatusArea( Hero.WorldPosition, AuraRadius, Burn );
			foreach ( var (patch, _) in patches )
				if ( patch.IsValid() )
					StatusArea( patch.WorldPosition, AuraRadius, Burn );
		}

		for ( var i = patches.Count - 1; i >= 0; i-- )
		{
			var (patch, left) = patches[i];
			left -= dt;
			if ( !patch.IsValid() || left <= 0f )
			{
				if ( patch.IsValid() )
					patch.Destroy();
				patches.RemoveAt( i );
			}
			else
			{
				patches[i] = (patch, left);
			}
		}

		if ( dashLeft <= 0f && patches.Count == 0 )
			Finish();
	}

	public override void End()
	{
		dashLeft = 0f;
		patches.Clear();
		DeadlockHero.StopEffect( ref flame );
		if ( trailRoot.IsValid() )
			trailRoot.Destroy();
		trailRoot = null;
	}

	/// <summary>The first wall in the dash's path: true ends the dash into it.</summary>
	private bool WallAhead( float speed, float dt )
	{
		var hull = new BBox( new Vector3( -Hero.Radius, -Hero.Radius, 0f ), new Vector3( Hero.Radius, Hero.Radius, Hero.StandingHeight * 0.8f ) );
		var trace = Hero.Scene.Trace.Box( hull, Hero.WorldPosition, Hero.WorldPosition + direction * (speed * dt + 8f) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		// A slope the controller will step up isn't a wall to stop at.
		return trace.Hit && !trace.StartedSolid && trace.GameObject.IsValid() && MathF.Abs( trace.Normal.z ) <= 0.7f;
	}

	private void DropPatch()
	{
		var patch = new GameObject( true, "Flame" );
		patch.SetParent( trailRoot, false );
		patch.WorldPosition = Hero.WorldPosition;
		Play( GroundParticle, Hero.WorldPosition, Rotation.LookAt( direction ), false, parent: patch );
		patches.Add( (patch, Property( "GroundFlameDuration", 4f )) );
	}

	private float AuraRadius => Property( "FlameAuraRadius", 4.5f * DeadlockHeroData.UnitsPerMeter );

	private float PatchSpacing => MathF.Max( Property( "GroundAuraSpacing", 1f * DeadlockHeroData.UnitsPerMeter ), 8f );

	private KVObject BurnModifier => Slot.Data?.GetSubCollection( "m_FlameDashModifier" )?.GetSubCollection( "m_GroundAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );

	private DeadlockStatusSpec Burn => new()
	{
		Attacker = Hero.GameObject,
		Name = BurnModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
		Duration = Property( "GroundFlameDuration", 4f ),
		DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
		TickInterval = MathF.Max( Property( "TickRate", 0.5f ), 0.05f ),
		Particle = BurnModifier?.GetStringProperty( "m_strParticleEffect" ),
	};

	private string TrailParticle => Slot.Data?.GetSubCollection( "m_FlameDashModifier" )?.GetStringProperty( "m_FlameAuraParticle" );

	private string GroundParticle => Slot.Data?.GetSubCollection( "m_FlameDashModifier" )?.GetSubCollection( "m_GroundAuraModifier" )?.GetStringProperty( "m_GroundParticle" );

	private string StartSound => Slot.Data?.GetSubCollection( "m_FlameDashModifier" )?.GetStringProperty( "m_sStartSound" );
}

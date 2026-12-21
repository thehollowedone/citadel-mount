using System;

namespace Deadlock;

/// <summary>
/// Necro's Grasping Wall (ability_necro_zombiewall): a wall of ZombieWallLength (14m) rises at the aimed ground
/// within AbilityCastRange (24m) after ZombieWallDeployTime (0.8) and stands for the ability's AbilityDuration (5).
/// It takes Damage (90, spirit-scaled) off everything it grabs for ImmobilizeDuration (1s), then holds everything
/// within reach of it slowed by SlowPercent (40) while it stands. The game's wall is a body that blocks movement and
/// its zombies bite what they hold; nothing here blocks a path, so the grab, its damage and the wall's slow are what
/// it does.
/// </summary>
public sealed class DeadlockAbilityZombieWall : DeadlockAbility
{
	private Vector3 center;
	private Vector3 start;
	private Vector3 end;
	private float deployIn;
	private float left;
	private float carry;
	private bool risen;
	private DeadlockParticleEffect wall;

	public DeadlockAbilityZombieWall( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Scaled( "Damage", Slot.Damage ) <= 0f || Slot.Duration <= 0f ) return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 24f * DeadlockHeroData.UnitsPerMeter );
		center = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;

		// The wall crosses the cast: it runs across the line the hero aimed along.
		var across = Rotation.FromYaw( DeadlockHero.YawOf( aim.EndPosition - Hero.WorldPosition ) + 90f ).Forward;
		var half = Property( "ZombieWallLength", 14f * DeadlockHeroData.UnitsPerMeter ) * 0.5f;
		start = center - across * half;
		end = center + across * half;

		deployIn = Property( "ZombieWallDeployTime", 0.8f );
		left = Slot.Duration;
		carry = 0f;
		risen = false;
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !risen )
		{
			deployIn -= dt;
			if ( deployIn > 0f ) return;
			Rise();
			risen = true;
		}

		left -= dt;
		if ( left <= 0f )
		{
			Finish();
			return;
		}

		carry -= dt;
		if ( carry > 0f ) return;
		carry = MathF.Max( Property( "TickRate", 0.1f ), 0.05f );

		// The wall keeps everything within its reach slowed for as long as it stands.
		foreach ( var target in LineTargets( start, end, Reach ) )
			DeadlockStatus.Apply( target, Slow );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref wall );
		left = 0f;
		risen = false;
	}

	private void Rise()
	{
		Play( Slot.Data?.GetSubCollection( "m_deploymentInfo" )?.GetStringProperty( "m_previewParticle" ), center, Rotation.LookAt( end - start ), false );
		wall = Play( Slot.Data?.GetSubCollection( "m_GroundAuraModifier" )?.GetStringProperty( "m_GroundParticle" ), center,
			Rotation.LookAt( end - start ), false );
		PlaySound( Slot.Data?.GetSubCollection( "m_GroundAuraModifier" )?.GetStringProperty( "m_sStartSound" ), center );
		PlaySound( Slot.ImpactSound, center );

		// The grab takes what the risen wall reaches, and holds it where it stands.
		DamageLine( start, end, Reach,
			Scaled( "Damage", Slot.Damage ), new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = ImmobilizeModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "ImmobilizeDuration", 1f ),
				Root = true,
				Particle = ImmobilizeModifier?.GetStringProperty( "m_strParticleEffect" ),
			} );
	}

	/// <summary>How far off the wall its slow reaches, a body's own width beyond the game's aura radius.</summary>
	private float Reach => MathF.Max( Property( "AuraRadius", 0.75f * DeadlockHeroData.UnitsPerMeter ), 32f ) + Hero.Radius;

	private DeadlockStatusSpec Slow => new()
	{
		Attacker = Hero.GameObject,
		Name = Slot.Key + ".slow",
		Duration = Property( "DebuffDuration", 0.5f ),
		SlowPercent = Property( "SlowPercent", 40f ),
	};

	private KVObject ImmobilizeModifier => Slot.Data?.GetSubCollection( "m_ImmobilizeModifier" );
}

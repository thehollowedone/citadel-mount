using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Bookworm's Dragon Fire (ability_bookworm_dragonfire): a dragon is conjured at the caster and flies along the
/// aim for DragonTravelRange (20m) at DragonRangePerSecond (500), burning every enemy within DragonSearchRadius (8.5m)
/// for DPS (30, spirit-scaled) on TickRate (0.3). Every GroundAuraSpacing (2m) of its flight it drops ground fire that
/// burns whatever stands in Radius (4m) for GroundFlameDuration (3). The game's breath cone (DragonConeRange,
/// Damage) and its TechArmor reduction on the burn ride shapes this package doesn't carry; the dragon's own body is
/// the game's model.
/// </summary>
public sealed class DeadlockAbilityDragonfire : DeadlockAbility
{
	private GameObject dragon;
	private Vector3 at;
	private float flown;
	private float carry;
	private readonly List<Fire> fires = [];

	private struct Fire
	{
		public Vector3 At;
		public float Left;
	}

	public DeadlockAbilityDragonfire( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "DragonTravelRange" ) <= 0f ) return false;

		at = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.6f);
		flown = 0f;
		carry = 0f;
		fires.Clear();

		dragon = new GameObject( true, "Dragon Fire" );
		dragon.WorldPosition = at;
		dragon.WorldRotation = Rotation.FromYaw( Hero.EyeAngles.yaw );
		var model = Slot.Data?.GetStringProperty( "m_ProjectileModel" );
		if ( !string.IsNullOrWhiteSpace( model ) )
			dragon.Components.Create<ModelRenderer>().Model = Model.Load( DeadlockMounts.Path( model ) );

		Play( Slot.Data?.GetStringProperty( "m_DragonCastParticle" ), at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		Play( Slot.Data?.GetStringProperty( "m_DragonSpawnParticle" ), at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		DropFire( at );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		var step = MathF.Min( Property( "DragonRangePerSecond", 500f ) * dt,
			Property( "DragonTravelRange", 20f * DeadlockHeroData.UnitsPerMeter ) - flown );
		if ( step > 0f )
		{
			var direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
			flown += step;
			Place( at + direction * step );
			at += direction * step;

			if ( StepFire( at ) )
				DropFire( at );
		}

		carry -= dt;
		if ( carry <= 0f )
		{
			carry = MathF.Max( Property( "TickRate", 0.3f ), 0.05f );
			Burn();
		}

		BurnFires( dt );

		if ( dragon.IsValid() )
			dragon.WorldRotation = Rotation.FromYaw( Hero.EyeAngles.yaw );

		if ( step <= 0f && fires.Count == 0 )
			Finish();
	}

	private void Place( Vector3 to )
	{
		if ( !dragon.IsValid() ) return;

		var trace = Hero.Scene.Trace.Ray( dragon.WorldPosition, to + Vector3.Up * 64f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		dragon.WorldPosition = trace.Hit ? trace.HitPosition : to;
	}

	/// <summary>The dragon's own breath: everything under it while it passes takes the game's DPS.</summary>
	private void Burn()
	{
		var radius = Property( "DragonSearchRadius", 8.5f * DeadlockHeroData.UnitsPerMeter );
		var burn = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = carry * 1.5f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = carry,
			Particle = FiredModifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		StatusArea( at, radius, burn );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
	}

	private void DropFire( Vector3 where )
	{
		var trace = Hero.Scene.Trace.Ray( where + Vector3.Up * 32f, where - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		fires.Add( new Fire { At = (trace.Hit ? trace.HitPosition : where) + Vector3.Up * 8f, Left = Property( "GroundFlameDuration", 3f ) } );
		Play( Slot.ImpactParticle, fires[^1].At, Rotation.Identity, false );
	}

	/// <summary>Whether the dragon has flown far enough to leave another patch of ground fire.</summary>
	private bool StepFire( Vector3 where )
	{
		if ( fires.Count == 0 ) return true;

		var spacing = Property( "GroundAuraSpacing", 2f * DeadlockHeroData.UnitsPerMeter );
		return (where - fires[^1].At).Length >= spacing;
	}

	private void BurnFires( float dt )
	{
		var radius = Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter );
		var fire = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = 0f,
			DamagePerSecond = Scaled( "DPS", Property( "DPS" ) ),
			TickInterval = MathF.Max( Property( "TickRate", 0.3f ), 0.05f ),
			Particle = FiredModifier?.GetStringProperty( "m_strParticleEffect" ),
		};

		for ( var i = fires.Count - 1; i >= 0; i-- )
		{
			var patch = fires[i];
			patch.Left -= dt;
			if ( patch.Left <= 0f )
			{
				fires.RemoveAt( i );
				continue;
			}

			fire.Duration = patch.Left;
			StatusArea( patch.At, radius, fire );
			fires[i] = patch;
		}
	}

	private KVObject FiredModifier => Slot.Data?.GetSubCollection( "m_GroundAuraModifier" )?.GetSubCollection( "m_modifierProvidedByAura" );

	public override void End()
	{
		if ( dragon.IsValid() ) dragon.Destroy();
		dragon = null;
		fires.Clear();
		PlaySound( Slot.Data?.GetStringProperty( "m_strExpiredSound" ), at );
	}
}

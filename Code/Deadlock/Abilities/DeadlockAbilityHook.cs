using System;

namespace Deadlock;

/// <summary>
/// Bebop's Hook (citadel_ability_hook): a hook thrown out to AbilityCastRange (30m) at the weapon's 2850 speed and
/// its 33 unit reach, latching the first hero, trooper or neutral it meets. The catch takes the weapon's scale of
/// Bebop's light melee (0.7) and is reeled in at the throw's own speed, then left slowed SlowPercent (72) for
/// RestrictionDuration (0.5). The game's throw can be aborted and holds its victim off the ground on the way in;
/// this drags it along the ground, and its bullet amp on the first shot after the catch is not applied.
/// </summary>
public sealed class DeadlockAbilityHook : DeadlockAbilityProjectile
{
	private readonly DeadlockBodyCarry carry = new();
	private GameObject caught;
	private float reel;

	public DeadlockAbilityHook( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override string ProjectileName => "Hook";

	protected override bool HasPayload => true;

	public override bool Cast( SceneTraceResult aim )
	{
		if ( !base.Cast( aim ) ) return false;
		caught = null;
		reel = 0f;
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		return true;
	}

	public override void Tick( float dt )
	{
		// The catch rides in on the carry until it reaches Bebop or the reel runs out.
		if ( caught.IsValid() )
		{
			reel -= dt;
			carry.Step( dt, 0f );
			if ( carry.Holds( caught ) && reel > 0f ) return;
			Release();
			Finish();
			return;
		}

		base.Tick( dt );
	}

	protected override void Detonate( SceneTraceResult trace, Vector3 at )
	{
		var unit = trace.GameObject.IsValid() ? trace.GameObject.GetComponentInParent<Component.IDamageable>() : null;
		if ( unit is null || !IsEnemy( trace.GameObject ) )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_strHookImpactGeoSound" ) ?? Slot.ImpactSound, at );
			Finish();
			return;
		}

		caught = trace.GameObject;
		reel = Property( "HookImpactDelay", 0.5f ) + 2f;

		var hit = new DamageInfo { Attacker = Hero.GameObject, Position = trace.GameObject.WorldPosition, Damage = HookDamage };
		hit.Tags.Add( "ability" );
		DeadlockStatus.ScaleIncoming( trace.GameObject, hit );
		unit.OnDamage( hit );

		// The reel pulls the catch to the spot in front of Bebop the hook came from.
		var across = (trace.GameObject.WorldPosition - Hero.WorldPosition).WithZ( 0f );
		var direction = across.Length > 1f ? across.Normal : Hero.WorldRotation.Forward;
		carry.Pull( caught, Hero.WorldPosition + direction * (Hero.Radius + 40f), ThrowSpeed );

		Play( Slot.Data?.GetStringProperty( "m_HookRetrieveParticle" ), at, Rotation.LookAt( -direction ), false );
		PlaySound( trace.GameObject.GetComponentInParent<DeadlockHero>().IsValid()
			? Slot.Data?.GetStringProperty( "m_strHookSuccessSound" )
			: Slot.Data?.GetStringProperty( "m_strHookNPCSound" ), at );
	}

	/// <summary>What the catch keeps after the reel: the game's slow for its own length.</summary>
	private void Release()
	{
		if ( !caught.IsValid() ) return;
		DeadlockStatus.Apply( caught, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = TargetModifier?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
			Duration = Property( "RestrictionDuration", 0.5f ),
			SlowPercent = Property( "SlowPercent", 72f ),
		} );
		carry.Release( caught );
		caught = null;
	}

	public override void End()
	{
		carry.Clear();
		caught = null;
		base.End();
	}

	/// <summary>The catch's damage: the game's own share of Bebop's light melee hit.</summary>
	private float HookDamage => (Hero.Data?.LightMeleeDamage ?? 0f) * Scale( "Damage" );

	private KVObject TargetModifier => Slot.Data?.GetSubCollection( "m_TargetModifier" );
}

using System;

namespace Deadlock;

/// <summary>
/// The Boss's Setting Sun (yakuza_setting_sun): the aim is marked for TargetingDuration (1.0) at a point inside
/// Range (25m), then the shot comes down over ShootDuration (1.5). Everything within CenterRadius (5m) of the marked
/// point takes CenterDamage (250, upgraded to 450); everything out to Radius (10m) takes OuterDamage (100). The
/// strike's own particle plays where it lands and hears the entry's explosion cue. The entry's SecondHit (0) and
/// StunDuration (0) name a follow-up blow and a stun it does not deal at any rank, and the camera preview offsets
/// belong to the game's ultimate camera, which this package doesn't drive.
/// </summary>
public sealed class DeadlockAbilitySettingSun : DeadlockAbility
{
	private DeadlockParticleEffect reticle;
	private DeadlockParticleEffect strike;
	private Vector3 center;
	private float aim;
	private float shot;
	private bool fired;

	public DeadlockAbilitySettingSun( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aimTrace )
	{
		var range = Property( "Range" );
		var radius = Property( "Radius" );
		if ( range <= 0f || radius <= 0f || Property( "CenterDamage" ) <= 0f ) return false;

		var across = (aimTrace.EndPosition - Hero.WorldPosition).WithZ( 0f );
		if ( across.Length < 1f ) across = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		center = across.Length > range
			? (Hero.WorldPosition + across.Normal * range).WithZ( aimTrace.EndPosition.z )
			: aimTrace.EndPosition;

		aim = MathF.Max( Property( "TargetingDuration", 1f ), 0.05f );
		shot = MathF.Max( Property( "ShootDuration", 1.5f ), 0.05f );
		fired = false;

		var thinker = Slot.Data?.GetSubCollection( "m_SettingSunThinkerModifier" );
		reticle = Play( thinker?.GetStringProperty( "m_TargetParticle" ), center, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !fired )
		{
			aim -= dt;
			if ( aim > 0f ) return;
			fired = true;
			Fire();
			return;
		}

		shot -= dt;
		if ( shot <= 0f ) Finish();
	}

	// The shot: the inner ring takes the center damage, the ring around it the outer, and no body takes both.
	private void Fire()
	{
		DeadlockHero.StopEffect( ref reticle );
		var thinker = Slot.Data?.GetSubCollection( "m_SettingSunThinkerModifier" );
		strike = Play( thinker?.GetStringProperty( "m_ExplodeParticle" ), center, Rotation.Identity, false );
		Play( thinker?.GetStringProperty( "m_LingerParticle" ), center, Rotation.Identity, false );
		Play( thinker?.GetStringProperty( "m_LayerParticle" ), center, Rotation.Identity, false );
		PlaySound( Slot.ImpactSound, center );
		Play( Slot.ImpactParticle, center, Rotation.Identity, false );

		var centerRadius = Property( "CenterRadius" );
		var outerRadius = Property( "Radius" );
		var inner = Scaled( "CenterDamage", Property( "CenterDamage" ) ) * Hero.ResourceDamageScale;
		var outer = Scaled( "OuterDamage", Property( "OuterDamage" ) ) * Hero.ResourceDamageScale;
		var stun = Property( "StunDuration" ) > 0f ? StunAtRank() : null;

		foreach ( var target in Hero.Scene.FindInPhysics( new Sphere( center, outerRadius ) ) )
		{
			if ( !target.IsValid() || target == Hero.GameObject || Hero.GameObject.IsDescendant( target ) ) continue;
			if ( target.GetComponentInParent<Component.IDamageable>() is not { } receiver || !IsEnemy( target ) ) continue;

			var near = (target.WorldPosition - center).Length <= centerRadius;
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = target.WorldPosition, Damage = near ? inner : outer };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( target, hit );
			receiver.OnDamage( hit );
			Hero.NotifyAbilityHit( target, hit.Damage );
			DeadlockStatus.Apply( target, stun );
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref reticle );
		DeadlockHero.StopEffect( ref strike );
	}
}

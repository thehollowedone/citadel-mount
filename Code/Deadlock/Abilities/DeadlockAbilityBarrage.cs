using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Synth's Barrage (synth_barrage): a channel of AbilityChannelTime (2) that sends ProjectileAmount (4) warheads every
/// m_flAttackInterval (0.5), fanned across the crosshair's line, each bursting for DamagePerProjectile (32,
/// spirit-scaled) in Radius (4.5m) and slowing what it catches MoveSlowPercent (24) for SlowDuration (1.5), wearing
/// the channel and impact effects and the game's launch and hit sounds. The game stacks an amp on the caster
/// (AmpPercentPerStack, AmpDuration) and its own air drag on the caster's movement; both ride rules this package
/// doesn't run.
/// </summary>
public sealed class DeadlockAbilityBarrage : DeadlockAbilityChannel
{
	private readonly List<DeadlockAbilityBolt> bolts = [];
	private Vector3 direction;
	private float nextVolley;
	private DeadlockParticleEffect channel;

	public DeadlockAbilityBarrage( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 2f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DamagePerProjectile" ) <= 0f ) return false;

		direction = Rotation.From( Hero.EyeAngles ).Forward;
		nextVolley = 0f;
		channel = Play( Slot.Data?.GetStringProperty( "m_ChannelParticle" ), Hero.WorldPosition, Rotation.From( Hero.EyeAngles ), true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ) );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		Fly( dt );

		nextVolley -= dt;
		if ( nextVolley > 0f ) return;
		nextVolley = MathF.Max( Slot.Data?.GetFloatProperty( "m_flAttackInterval", 0.5f ) ?? 0.5f, 0.05f );
		Volley();
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref channel );
		foreach ( var bolt in bolts )
			bolt.Destroy();
		bolts.Clear();
	}

	/// <summary>One volley: the ability's own count of warheads, fanned across the aim's line.</summary>
	private void Volley()
	{
		var count = Math.Clamp( (int)Property( "ProjectileAmount", 4f ), 1, 16 );
		var speed = Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )
			?.GetFloatProperty( "m_flSpeed", 0f ) is > 0f and var given ? given : 1200f;
		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);

		for ( var i = 0; i < count; i++ )
		{
			// The volley fans out around the aim: the game's own shells leave in a spread, not on one line.
			var yaw = count > 1 ? MathX.Lerp( -6f, 6f, i / (float)(count - 1) ) : 0f;
			var heading = Rotation.FromYaw( Hero.EyeAngles.yaw + yaw ).Forward;
			var velocity = heading.WithZ( direction.z ) * speed;
			bolts.Add( new DeadlockAbilityBolt( "Barrage Warhead", from, velocity, 6f, 2f ) );
		}

		Play( Slot.CastParticle, from, Rotation.From( Hero.EyeAngles ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strProjectileLaunchSound" ), from );
	}

	/// <summary>Flies every warhead out, bursting the ones that land.</summary>
	private void Fly( float dt )
	{
		for ( var i = bolts.Count - 1; i >= 0; i-- )
		{
			var bolt = bolts[i];
			if ( !bolt.Fly( dt, Hero.GameObject, Hero.EffectiveGravity * 0.4f, out var hit, out var at ) ) continue;

			bolts.RemoveAt( i );
			Burst( hit, at );
		}
	}

	private void Burst( SceneTraceResult hit, Vector3 at )
	{
		Play( Slot.ImpactParticle, at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitConfirmationSound" ), at );
		DamageArea( at, Property( "Radius", 4.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "DamagePerProjectile", Property( "DamagePerProjectile" ) ), status: new DeadlockStatusSpec
			{
				Attacker = Hero.GameObject,
				Name = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "_my_subclass_name", Slot.Key ) ?? Slot.Key,
				Duration = Property( "SlowDuration", 1.5f ),
				SlowPercent = Property( "MoveSlowPercent" ),
				Particle = Slot.Data?.GetSubCollection( "m_DebuffModifier" )?.GetStringProperty( "m_strParticleEffect" ),
			} );
	}
}

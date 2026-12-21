using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// The Doorman's Luggage Cart (ability_doorman_luggage_cart): a cart rolls off along the aim at m_flCartSpeedFast
/// (1000) for AbilityDuration (6), running over every enemy it reaches for CartDamage (60, spirit-scaled) and StunDuration,
/// wearing the game's cart trail, its hit and wall-slam sounds and its expire cue. The game throws a carried ally with
/// the cart and shoves what it hits aside; nothing here carries or pushes another body, so the run is the damage.
/// </summary>
public sealed class DeadlockAbilityLuggageCart : DeadlockAbility
{
	private Vector3 at;
	private Vector3 direction;
	private float left;
	private float speed;
	private DeadlockParticleEffect trail;
	private readonly HashSet<GameObject> struck = [];

	public DeadlockAbilityLuggageCart( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		var damage = Scaled( "CartDamage", Property( "CartDamage" ) );
		if ( damage <= 0f || Slot.Duration <= 0f ) return false;

		direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
		at = Hero.WorldPosition + direction * 32f;
		speed = DataFloat( "m_flCartSpeedFast", 1000f );
		left = Slot.Duration;
		struck.Clear();

		Play( Slot.Data?.GetStringProperty( "m_CartCastParticle" ), at, Rotation.LookAt( direction ), false );
		trail = Play( CartParticle, at, Rotation.LookAt( direction ), false );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		left -= dt;
		if ( left <= 0f )
		{
			PlaySound( Slot.Data?.GetStringProperty( "m_CartExpireSound" ), at );
			Finish();
			return;
		}

		var from = at;
		var to = from + direction * (speed * dt);
		var wall = Hero.Scene.Trace.Ray( from + Vector3.Up * 24f, to + Vector3.Up * 24f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();

		at = wall.Hit ? wall.EndPosition - direction * 16f : to;
		Strike( from, at );

		if ( !wall.Hit || MathF.Abs( wall.Normal.z ) > 0.7f ) return;

		Play( Slot.Data?.GetStringProperty( "m_WallImpactParticle" ), wall.HitPosition, Rotation.LookAt( wall.Normal ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strWallSlamSound" ), wall.HitPosition );
		Finish();
	}

	private void Strike( Vector3 from, Vector3 to )
	{
		var radius = DataFloat( "m_flTraceRadius", 2f * DeadlockHeroData.UnitsPerMeter ) + Hero.Radius;
		foreach ( var unit in Hero.Scene.FindInPhysics(
			new BBox( Vector3.Min( from, to ) - Vector3.One * (radius + 64f), Vector3.Max( from, to ) + Vector3.One * (radius + 64f) ) ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<Component.IDamageable>() is not { } victim ) continue;
			if ( !IsEnemy( unit ) || struck.Contains( unit ) ) continue;
			if ( SegmentDistance( unit.WorldPosition + Vector3.Up * 32f, from, to ) > radius ) continue;

			struck.Add( unit );
			var hit = new DamageInfo { Attacker = Hero.GameObject, Position = unit.WorldPosition, Damage = Scaled( "CartDamage", Property( "CartDamage" ) ) };
			hit.Tags.Add( "ability" );
			DeadlockStatus.ScaleIncoming( unit, hit );
			victim.OnDamage( hit );
			DeadlockStatus.Apply( unit, StunAtRank() );
			PlaySound( unit.GetComponentInParent<DeadlockHero>() is { Active: true }
				? Slot.Data?.GetStringProperty( "m_CartHitSound" )
				: Slot.Data?.GetStringProperty( "m_CartHitAllySound" ), unit.WorldPosition );
		}
	}

	private string CartParticle
		=> Slot.Data?.GetSubCollection( "m_mapProjectileInfos" )?.GetSubCollection( "primary" )?.GetStringProperty( "m_particle" );

	public override void End()
	{
		DeadlockHero.StopEffect( ref trail );
		struck.Clear();
		left = 0f;
	}

	/// <summary>A number the ability keeps outside its properties, as the game writes it on the ability itself.</summary>
	private float DataFloat( string name, float fallback ) => Slot.Data?.GetFloatProperty( name, fallback ) ?? fallback;

}

using System;

namespace Deadlock;

/// <summary>
/// The Bookworm's Knight Charge (citadel_ability_bookworm_knightcharge): the caster winds up for AbilityChannelTime
/// (0.7) and then the knights ride out along the aim in KnightCount (5) files KnightChargeWidth (1.7m) wide,
/// KnightPositionSpread (1.8m) apart, riding to the first wall for Damage (125, spirit-scaled) and StunDuration (1)
/// on everything they pass, and healing each friendly hero they pass within AllyRadius (4m) for HealAmount (125,
/// spirit-scaled). They are bodies of their own - the game's mounted knight (models/particle/bookworm_horse_knight
/// .vmdl), one per rider - and the charge rides WaveCount (2) waves, the second WavePositionStagger (-15m) behind
/// the first. The game carries its riders along a navmesh route with its own hops, which this ride replaces with a
/// straight lane per knight.
/// </summary>
public sealed class DeadlockAbilityBookwormKnightCharge : DeadlockAbilityChannel
{
	private const string KnightModel = "models/particle/bookworm_horse_knight.vmdl";

	private float elapsed;
	private DeadlockParticleEffect windup;

	public DeadlockAbilityBookwormKnightCharge( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	protected override float ChannelTime => Property( "AbilityChannelTime", 0.7f );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "KnightChargeWidth" ) <= 0f ) return false;

		elapsed = 0f;
		windup = Play( Slot.Data?.GetStringProperty( "m_KnightChargeChannelParticle" ), Hero.WorldPosition, Rotation.Identity, true );
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		return true;
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;
		if ( elapsed + dt < ChannelTime ) return;

		Charge();
		Finish();
	}

	private void Charge()
	{
		var direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward.WithZ( 0f ).Normal;
		var from = Hero.WorldPosition;
		var reach = Property( "AbilityCastRange", 600f * DeadlockHeroData.UnitsPerMeter );
		var wall = Hero.Scene.Trace.Ray( from + Vector3.Up * 32f, from + direction * reach + Vector3.Up * 32f )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		var end = wall.Hit ? wall.EndPosition : from + direction * reach;

		Play( Slot.Data?.GetStringProperty( "m_KnightChargeCastParticle" ), from, Rotation.LookAt( direction ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strKnightChargeExplosionSound" ), end );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ), from );

		var waves = Math.Max( 1, (int)Property( "WaveCount", 2f ) );
		var knights = Math.Max( 1, (int)Property( "KnightCount", 5f ) );
		var half = Property( "KnightChargeWidth", 1.7f * DeadlockHeroData.UnitsPerMeter ) * 0.5f + Hero.Radius;
		var spread = Property( "KnightPositionSpread", 1.8f * DeadlockHeroData.UnitsPerMeter );
		var stagger = Property( "WavePositionStagger", -15f * DeadlockHeroData.UnitsPerMeter );
		var across = Vector3.Cross( Vector3.Up, direction ).Normal;
		var damage = Scaled( "Damage", Property( "Damage" ) );
		var heal = Scaled( "HealAmount", Property( "HealAmount" ) );
		var allyRadius = Property( "AllyRadius", 4f * DeadlockHeroData.UnitsPerMeter );
		var speed = Property( "KnightJumpSpeed", 900f );
		var stun = new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = Property( "StunDuration", 1f ),
			Stunned = true,
		};

		for ( var wave = 0; wave < waves; wave++ )
		{
			// Each wave rides from where the last one started, staggered back along the aim.
			var waveFrom = from + direction * (stagger * wave);
			var waveEnd = end + direction * (stagger * wave);
			var ride = (waveEnd - waveFrom).Length;

			for ( var i = 0; i < knights; i++ )
			{
				var lane = (i - (knights - 1) * 0.5f) * spread;
				var laneFrom = waveFrom + across * lane;
				var laneEnd = waveEnd + across * lane;
				DamageLine( laneFrom, laneEnd, half, damage, stun );

				var knight = DeadlockSummon.Spawn( Hero, laneFrom, "Knight", KnightModel );
				knight.HoldPoint = laneEnd;
				knight.Speed = MathF.Max( speed, 1f );
				knight.HoverHeight = 0f;
				knight.Chase = false;
				knight.Lifetime = ride / MathF.Max( speed, 1f ) + .5f;

				// The entry's own cue for a horse finishing its ride; it names none for one cut down on the way.
				knight.Ended = ( body, reason ) =>
				{
					if ( reason == DeadlockSummonEnd.Expired )
						PlaySound( Slot.Data?.GetStringProperty( "m_strExpireSound" ), body.WorldPosition );
				};
			}

			if ( heal > 0f )
				HealLine( waveFrom, waveEnd, allyRadius, heal );
		}
	}

	// Every friendly hero the ride passes is healed the charge's own amount.
	private void HealLine( Vector3 from, Vector3 end, float radius, float heal )
	{
		var box = new BBox( Vector3.Min( from, end ) - Vector3.One * (radius + 64f), Vector3.Max( from, end ) + Vector3.One * (radius + 64f) );
		foreach ( var unit in Hero.Scene.FindInPhysics( box ) )
		{
			if ( !unit.IsValid() || unit == Hero.GameObject || Hero.GameObject.IsDescendant( unit ) ) continue;
			if ( unit.GetComponentInParent<DeadlockHero>() is not { Active: true } host ) continue;
			if ( IsEnemy( unit ) ) continue;
			if ( SegmentDistance( unit.WorldPosition + Vector3.Up * 32f, from, end ) > radius ) continue;

			host.Heal( heal );
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref windup );
		elapsed = 0f;
	}
}

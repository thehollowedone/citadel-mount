using System;

namespace Deadlock;

/// <summary>
/// Seven's Storm Cloud (citadel_ability_storm_cloud): a channeled cloud over the hero that widens from its
/// InitialRadius (10m) to its Radius (30m) over ExpandTime (3.5) while it rains the game's DPS (95, spirit-scaled)
/// every DamageInterval (0.3) on everything under it, and drops the game's lightning strike - one, per
/// LightningStrikes - LightningStrikeDelay (0.25) into the channel, for its LightningStrikeDamage (75,
/// spirit-scaled) in LightningStrikeRadius (7m). The hero stands still under it (ChannelMoveSpeed 0); a stun or a
/// knockout ends the channel. The game's strike knockback and its flight controls ride systems this package
/// doesn't reach.
/// </summary>
public sealed class DeadlockAbilityStormCloud : DeadlockAbilityChannel
{
	private DeadlockParticleEffect cloud;
	private DeadlockParticleEffect ring;
	private float radius;
	private float elapsed;
	private float damageCarry;
	private bool struck;

	public DeadlockAbilityStormCloud( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	// The game keeps a storm cloud's length in AbilityChannelTime, not the AbilityDuration an ice beam uses.
	protected override float ChannelTime => Property( "AbilityChannelTime", Slot.Duration );

	protected override bool Begin( SceneTraceResult aim )
	{
		if ( Property( "DPS" ) <= 0f || Property( "Radius" ) <= 0f ) return false;
		var modifier = Slot.Data?.GetSubCollection( "m_StormCloudModifier" );
		var cloudParticle = modifier?.GetStringProperty( "m_DrawFriendly" );
		if ( string.IsNullOrWhiteSpace( cloudParticle ) ) return false;

		// The cloud hangs over the hero and follows them; the ground ring marks what it already covers.
		cloud = Play( cloudParticle, Hero.WorldPosition + Vector3.Up * Property( "CloudHeight", 120f ), Rotation.Identity, true );
		ring = Play( modifier?.GetStringProperty( "m_AoEFriendly" ), Hero.WorldPosition, Rotation.Identity, true );
		PlaySound( Slot.Data?.GetStringProperty( "m_strChannelLoopSound" ), Hero.WorldPosition );
		DeadlockStatus.Apply( Hero.GameObject, new DeadlockStatusSpec
		{
			Attacker = Hero.GameObject,
			Name = Slot.Key,
			Duration = ChannelTime,
			Particle = modifier?.GetStringProperty( "m_strParticleStatusEffect" ),
		} );

		// The game channels its own loop action, which the cast action gives way to.
		Hero.Trigger( Slot.Data?.GetStringProperty( "m_strAG2ChannelingAction" ) ?? Slot.CastAction );
		elapsed = 0f;
		damageCarry = 0f;
		struck = false;
		radius = Property( "InitialRadius", 10f * DeadlockHeroData.UnitsPerMeter );
		return cloud.IsValid();
	}

	protected override void ChannelTick( float dt )
	{
		elapsed += dt;

		// The cloud widens from its initial radius over the game's expand time, and rains on what's under it.
		var expand = MathF.Max( Property( "ExpandTime", 3.5f ), 0.01f );
		radius = MathX.Lerp( Property( "InitialRadius", 10f * DeadlockHeroData.UnitsPerMeter ),
			Property( "Radius", 30f * DeadlockHeroData.UnitsPerMeter ), MathF.Min( elapsed / expand, 1f ) );

		damageCarry -= dt;
		if ( damageCarry <= 0f )
		{
			damageCarry = MathF.Max( Property( "DamageInterval", 0.3f ), 0.05f );
			DamageArea( Hero.WorldPosition, radius, Scaled( "DPS", Property( "DPS" ) ) * damageCarry );
		}

		// The game's strike lands once, early in the channel, wherever the cloud already covers.
		if ( !struck && elapsed >= Property( "LightningStrikeDelay", 0.25f ) )
		{
			struck = true;
			if ( Property( "LightningStrikes", 0f ) > 0f )
				Strike();
		}
	}

	private void Strike()
	{
		var modifier = Slot.Data?.GetSubCollection( "m_LightningStrikeAOEModifier" );
		var at = Hero.WorldPosition + Rotation.FromYaw( Random.Shared.NextSingle() * 360f ).Forward * (radius * 0.5f);
		Play( modifier?.GetStringProperty( "m_GroundParticle" ), at, Rotation.Identity, false );
		Play( modifier?.GetStringProperty( "m_StrikeParticle" ), at, Rotation.Identity, false );
		PlaySound( modifier?.GetStringProperty( "m_sStartSound" ), at );
		DamageArea( at, Property( "LightningStrikeRadius", 7f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "LightningStrikeDamage", Property( "LightningStrikeDamage" ) ) );
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref cloud );
		DeadlockHero.StopEffect( ref ring );
		PlaySound( Slot.Data?.GetSubCollection( "m_StormCloudModifier" )?.GetStringProperty( "m_sExpiredSound" ), Hero.WorldPosition );
	}
}

using System;

namespace Deadlock;

/// <summary>
/// McGinnis' Sentry (citadel_ability_shieldedsentry): the turret goes down at the aimed point, within
/// AbilityCastRange (20m), after the game's TurretDeployTime (0.25). It stands TurretLifetime (35s) on
/// TurretBaseHealth (100), turning at TrackingSpeed (430 degrees a second) and firing TurretAttackDelay (0.2) apart
/// for TurretDPS (24) a second out to TurretAttackRange (30m) inside AttackConeAngle (10), at
/// NonHeroDamagePercentOutgoing (65) against anything that isn't a hero, falling from TurretAttackFalloffStart
/// (20m) to TurretAttackFalloffEnd (30m). Its body is <see cref="DeadlockSentry"/>, which wears the ability's
/// TechResist (35) and MeleeResist (35) the way the shielded turret does.
/// </summary>
public sealed class DeadlockAbilitySentry : DeadlockAbility
{
	private Vector3 at;
	private float deployIn;
	private bool placed;

	public DeadlockAbilitySentry( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "TurretBaseHealth" ) <= 0f || Property( "TurretLifetime" ) <= 0f || Property( "TurretDPS" ) <= 0f )
			return false;

		var ahead = (aim.EndPosition - Hero.WorldPosition).WithZ( 0f );
		var range = Property( "AbilityCastRange", 20f * DeadlockHeroData.UnitsPerMeter );
		at = ahead.Length > range ? Hero.WorldPosition + ahead.Normal * range : aim.EndPosition;

		deployIn = Property( "TurretDeployTime", 0.25f );
		placed = false;
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastSound" ) );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Tick( float dt )
	{
		if ( placed ) return;

		deployIn -= dt;
		if ( deployIn > 0f ) return;

		placed = true;
		Deploy();
		Finish();
	}

	private void Deploy()
	{
		var turret = new GameObject( true, "Sentry" );
		turret.WorldPosition = at;
		turret.WorldRotation = Rotation.FromYaw( Hero.EyeAngles.yaw );

		var deployment = Slot.Data?.GetSubCollection( "m_deploymentInfo" );
		var model = deployment?.GetStringProperty( "m_previewModel" );
		if ( !string.IsNullOrWhiteSpace( model ) )
		{
			var renderer = turret.Components.Create<ModelRenderer>();
			renderer.Model = Model.Load( DeadlockMounts.Path( model ) );
			renderer.WorldScale = Vector3.One * deployment.GetFloatProperty( "m_flPreviewModelScale", 0.8f );
		}

		var hull = turret.Components.Create<BoxCollider>();
		hull.Scale = new Vector3( 64f, 64f, 64f );
		hull.Static = true;

		var body = turret.Components.Create<DeadlockSentry>();
		body.Owner = Hero;
		body.MaxHealth = body.Health = Property( "TurretBaseHealth" );
		body.Lifetime = Property( "TurretLifetime" );
		body.Dps = Property( "TurretDPS" );
		body.Range = Property( "TurretAttackRange", 30f * DeadlockHeroData.UnitsPerMeter );
		body.AttackDelay = Property( "TurretAttackDelay", 0.2f );
		body.ConeAngle = Property( "AttackConeAngle", 10f );
		body.TrackingSpeed = Property( "TrackingSpeed", 430f );
		body.NonHeroDamagePercent = Property( "NonHeroDamagePercentOutgoing", 100f );
		body.FalloffStart = Property( "TurretAttackFalloffStart", 20f * DeadlockHeroData.UnitsPerMeter );
		body.FalloffEnd = Property( "TurretAttackFalloffEnd", 30f * DeadlockHeroData.UnitsPerMeter );
		body.FalloffEndScale = Property( "m_flDamageFalloffEndScale", .65f );
		body.TechResistPercent = Property( "TechResist", 0f );
		body.MeleeResistPercent = Property( "MeleeResist", 0f );
		body.ShotSound = Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" )
			?.GetStringProperty( "m_strShootSound" );

		Play( deployment?.GetStringProperty( "m_previewParticle" ), at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
	}
}

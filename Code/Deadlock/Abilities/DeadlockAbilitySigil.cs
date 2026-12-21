using System;

namespace Deadlock;

/// <summary>
/// The Fencer's Sigil (ability_fencer_throwblade): the blade lands m_flForwardPlacementDistance (300) ahead after
/// the game's AbilityCastDelay (0.5) and bursts for Damage (85, spirit-scaled) in SigilRadius (6.5m), slowing what
/// it catches by SlowPercent (24) for SlowDuration (4) and wearing the sigil's mark, burst and slow particles. The
/// hero's step back off the throw (m_flMinDisengageAmountBack 0.5) is movement the game gives the blade's owner;
/// the cast here leaves the hero where it stands.
/// </summary>
public sealed class DeadlockAbilitySigil : DeadlockAbility
{
	private Vector3 at;
	private float delay;
	private bool placed;

	public DeadlockAbilitySigil( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool Cast( SceneTraceResult aim )
	{
		if ( Property( "Damage" ) <= 0f || Property( "SigilRadius" ) <= 0f ) return false;

		// The sigil is placed ahead of the hero along its look and settles on the ground there.
		var direction = Rotation.FromYaw( Hero.EyeAngles.yaw ).Forward;
		var ahead = Hero.WorldPosition + direction * (Slot.Data?.GetFloatProperty( "m_flForwardPlacementDistance", 300f ) ?? 300f);
		var ground = Hero.Scene.Trace.Ray( ahead + Vector3.Up * 64f, ahead - Vector3.Up * Property( "TraceToGroundDistance", 1000f ) )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		at = ground.Hit ? ground.HitPosition : ahead;

		Play( Slot.Data?.GetStringProperty( "m_MarkParticle" ), at, Rotation.FromYaw( Hero.EyeAngles.yaw ), false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strCastDelaySound" ), at );
		Hero.Trigger( Slot.CastAction );
		delay = Property( "AbilityCastDelay", 0.5f );
		placed = true;
		return true;
	}

	public override void Tick( float dt )
	{
		if ( !placed ) return;

		delay -= dt;
		if ( delay > 0f ) return;

		placed = false;
		Play( Slot.Data?.GetStringProperty( "m_ExplodeParticle" ), at, Rotation.Identity, false );
		PlaySound( Slot.Data?.GetStringProperty( "m_strHitSound" ), at );
		DamageArea( at, Property( "SigilRadius", 6.5f * DeadlockHeroData.UnitsPerMeter ),
			Scaled( "Damage", Property( "Damage" ) ), status: SlowAtRank() );
		Finish();
	}

	public override void End() => placed = false;
}

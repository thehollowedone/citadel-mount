using System;

namespace Deadlock;

/// <summary>
/// Fathom's Reefdweller Harpoon (fathom_reefdweller_harpoon): the harpoon takes the first surface the aim reaches
/// inside AbilityCastRange (30m) - a wall or a ceiling - and reels the hero in along it at ReelSpeed (1500), letting go
/// when the hero is WallLatchIdealDist (5) off the anchor. Its two charges come from the entry's own AbilityCharges, and
/// the shot is fired from the weapon infos' tracer at the weapon's bullet speed (3500). The entry's wall-latch settle
/// (WallLatchSettleTime, WallLatchSettleDist) shapes nothing here because the anchor is a single point rather than a
/// surface. Two arms of the entry are not modelled: the invisibility the pull borrows from Lurker's Ambush, which lives
/// on another ability's numbers, and the extra charges gained while hanging plus the BonusFireRate/DetachBuffDuration
/// the release pays, which belong to a wall-latch state this cast does not stand in.
/// </summary>
public sealed class DeadlockAbilityFathomHarpoon : DeadlockAbility
{
	private Vector3 anchor;
	private bool reeled;
	private float closest;
	private float stalled;
	private DeadlockParticleEffect line;

	public DeadlockAbilityFathomHarpoon( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	public override bool ClaimsMovement => !reeled;

	private KVObject WeaponInfo => Slot.Data?.GetSubCollection( "m_mapWeaponInfos" )?.GetSubCollection( "primary" );

	public override bool Cast( SceneTraceResult aim )
	{
		var range = Property( "AbilityCastRange", 30f * DeadlockHeroData.UnitsPerMeter );
		if ( range <= 0f ) return false;

		var from = Hero.WorldPosition + Vector3.Up * (Hero.StandingHeight * 0.7f);
		var to = from + (aim.EndPosition - from).Normal * range;
		var trace = Hero.Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( Hero.GameObject )
			.WithoutTags( DeadlockHero.PassableTag, "trigger" )
			.Run();
		if ( !trace.Hit ) return Hero.NoteCastRefusal( "harpoon-miss" );

		anchor = trace.EndPosition;
		reeled = false;
		closest = float.MaxValue;
		stalled = 0f;
		line = Play( WeaponInfo?.GetStringProperty( "m_szBulletTravelTracerParticle" ),
			anchor, Rotation.LookAt( (anchor - from).Normal ), false );
		Play( WeaponInfo?.GetStringProperty( "m_strWeaponImpactEffect" ), anchor,
			Rotation.LookAt( trace.Normal ), false );
		PlaySound( WeaponInfo?.GetSubCollection( "m_mapImpactEffects" )?.GetSubCollection( "default" )
			?.GetStringProperty( "m_strSound" ), anchor );
		Hero.Trigger( Slot.CastAction );
		return true;
	}

	public override void Move( float dt )
	{
		if ( reeled ) return;
		var controller = Hero.Controller;
		var to = anchor - Hero.WorldPosition;
		var distance = to.Length;
		var stop = MathF.Max( Property( "WallLatchIdealDist", 5f ), 16f );
		if ( distance <= stop )
		{
			reeled = true;
			controller.Velocity = Vector3.Zero;
			Finish();
			return;
		}

		// The reel keeps the line itself as its heading, so a harpoon above or behind still pulls the hero there.
		var speed = Property( "ReelSpeed", 1500f );
		controller.Velocity = to.Normal * MathF.Min( speed, distance / MathF.Max( dt, 0.001f ) );
		controller.Move();

		// A reel the world keeps from closing (a corner between the hero and the anchor) gives up rather than
		// dragging the hero into the wall for as long as the press was held.
		stalled = distance < closest - 1f ? 0f : stalled + dt;
		closest = MathF.Min( closest, distance );
		if ( stalled > 0.5f || DeadlockStatus.IsStunned( Hero.GameObject ) || DeadlockStatus.IsHeld( Hero.GameObject ) )
		{
			reeled = true;
			Finish();
		}
	}

	public override void End()
	{
		DeadlockHero.StopEffect( ref line );
		anchor = Vector3.Zero;
	}
}

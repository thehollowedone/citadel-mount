using System.Collections.Generic;
using System;

namespace Deadlock;

/// <summary>
/// Skyrunner's magic beam (citadel_ability_skyrunner_magicbeam): the aim takes a point inside AbilityCastRange (30m), the
/// beam stands there for AbilityDuration (6) out of the entry's own blocker model (m_BlockerModel,
/// models/abilities/magicbeam.vmdl), growing to Radius (4m) over GrowTime (0.2), and what stands in it when it forms
/// takes Damage (120, spirit-scaled). The game's BlockerScaleFactor (4m) sizes the wall the model raises; no volume here
/// blocks movement, the same limit every zone in this package carries.
/// </summary>
public sealed class DeadlockAbilitySkyrunnerMagicBeam : DeadlockAbilityZone
{
	private bool struck;

	public DeadlockAbilitySkyrunnerMagicBeam( DeadlockHero hero, DeadlockHeroData.Slot slot ) : base( hero, slot ) { }

	private KVObject BeamModifier => Slot.Data?.GetSubCollection( "m_MagicBeamModifier" );

	protected override string ZoneName => "Magic Beam";

	protected override string ZoneModel => BeamModifier?.GetStringProperty( "m_BlockerModel" );

	protected override string ZoneParticle => Slot.Data?.GetStringProperty( "m_ExplodeParticle" );

	protected override string ZoneDeploySound => Slot.Data?.GetStringProperty( "m_ExplodeSound" );

	protected override float ZoneRadius => Property( "Radius", 4f * DeadlockHeroData.UnitsPerMeter );

	protected override void Aura( List<GameObject> friendly, List<GameObject> enemy )
	{
		if ( struck || ZoneBody is not { } body || !body.IsValid() ) return;
		struck = true;
		DamageArea( body.WorldPosition, ZoneRadius, Scaled( "Damage", Slot.Damage ) );
	}
}

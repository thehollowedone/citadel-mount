using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Reads the body states a unit entry carries into an objective: the per-phase scales of a tier-three
/// patron, a walker's two empowered scales, and the one-shot effects its phase change and its death
/// play. Team three reads the Sapphire fields, team two the Amber ones.
/// </summary>
internal static class DeadlockObjectiveBody
{
	internal static void Read( DeadlockPracticeTarget target, KVObject unit, int team, bool shrine )
	{
		if ( unit is null ) return;
		bool sapphire = team == 3;
		float Amount( float value ) => float.IsFinite( value ) && value is >= 0 and <= 4 ? value : 0;
		float Scale( float value ) { var scale = Amount( value ); return scale > 0 ? scale : 1; }
		float Pool( string field ) => unit.GetObject( field )?.GetFloat( "m_nMaxHealth" ) is > 0 and <= 1000000 and var health ? health : 0;

		target.UnitScale = Scale( unit.GetFloat( "m_flModelScale", 1 ) );
		target.PhaseOneScale = Scale( unit.GetFloat( "m_flPhase1BossScale", 1 ) );
		target.PhaseTwoScale = Scale( unit.GetFloat( "m_flPhase2BossScale", 1 ) );
		target.EmpoweredScaleOne = Amount( unit.GetObject( "m_EmpoweredModifierLevel1" )?.GetFloat( "m_flModelScale" ) ?? 0 );
		target.EmpoweredScaleTwo = Amount( unit.GetObject( "m_EmpoweredModifierLevel2" )?.GetFloat( "m_flModelScale" ) ?? 0 );
		target.EmpoweredHealthOne = Pool( "m_EmpoweredModifierLevel1" );
		target.EmpoweredHealthTwo = Pool( "m_EmpoweredModifierLevel2" );
		target.TransitionEffect = unit.GetString( sapphire ? "m_SapphTransformUpExplosionParticle" : "m_AmberTransformUpExplosionParticle", "" );
		target.TransitionSound = unit.GetString( "m_PatronTransformStartSound", "" );
		target.CoreModel = unit.GetString( sapphire ? "m_SapphCoreModel" : "m_AmberCoreModel", "" );
		target.CoreOffset = unit.GetFloat( "m_flCoreVerticalOffset" );
		target.DeathEffect = shrine
			? unit.GetString( sapphire ? "m_SapphDeathParticle" : "m_AmberDeathParticle", "" )
			: unit.GetString( sapphire ? "m_SapphDeathLargeExplosionParticle" : "m_AmberDeathLargeExplosionParticle", "" );
		if ( string.IsNullOrEmpty( target.DeathEffect ) )
			target.DeathEffect = unit.GetString( "m_SentryExplosionParticle", "" );
		target.GrowScale = unit.GetFloat( "m_flMaxScale" );
		target.GrowStart = unit.GetFloat( "m_flTimeToStartScale" );
		target.GrowEnd = unit.GetFloat( "m_flTimeToEndScale" );
		target.DeathSound = shrine
			? unit.GetString( sapphire ? "m_SapphDeathSound" : "m_AmberDeathSound", "" )
			: unit.GetString( "m_DeathSound", "" );
	}
}

using System;

namespace Deadlock.Particles.Operators;

internal sealed class SetControlPointsToModelParticles( ParticleDefinitionParser parse ) : ParticleFunctionOperator( parse )
{
    private readonly int first = parse.Int32( "m_nFirstControlPoint" );
    private readonly int count = parse.Int32( "m_nNumControlPoints", 1 );

    public override void Operate( ParticleCollection particles, float frameTime, ParticleSystemState state, float strength )
    {
        // The model renderer publishes poses after pruning and before child emission.
        if ( first is < 0 or >= 64 || count <= 0 || strength <= 0 ) return;
        state.FirstModelPoint = first;
        state.ModelPointCount = Math.Min( count, 64 - first );
    }
}

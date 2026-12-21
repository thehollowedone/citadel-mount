using System;
using System.Numerics;
namespace Deadlock.Particles
{
    using Vector2 = System.Numerics.Vector2;
    using Vector3 = System.Numerics.Vector3;
    using Vector4 = System.Numerics.Vector4;

    /// <summary>
    /// Scalar results an expression can take from two vector inputs.
    /// </summary>
    /// <seealso href="https://s2v.app/SchemaExplorer/cs2/particles/VectorFloatExpressionType_t">VectorFloatExpressionType_t</seealso>
    public enum VectorFloatExpression
    {
        /// <summary>Uninitialized expression; outputs zero.</summary>
        VECTOR_FLOAT_EXPRESSION_UNINITIALIZED = -1,
        /// <summary>Dot product of the two inputs.</summary>
        VECTOR_FLOAT_EXPRESSION_DOTPRODUCT = 0,
        /// <summary>Distance between the two inputs.</summary>
        VECTOR_FLOAT_EXPRESSION_DISTANCE = 1,
        /// <summary>Squared distance between the two inputs.</summary>
        VECTOR_FLOAT_EXPRESSION_DISTANCESQR = 2,
        /// <summary>Length of input 1.</summary>
        VECTOR_FLOAT_EXPRESSION_INPUT1_LENGTH = 3,
        /// <summary>Squared length of input 1.</summary>
        VECTOR_FLOAT_EXPRESSION_INPUT1_LENGTHSQR = 4,
        /// <summary>Noise sampled at input 1, which this runtime does not evaluate.</summary>
        VECTOR_FLOAT_EXPRESSION_INPUT1_NOISE = 5,
    }
}

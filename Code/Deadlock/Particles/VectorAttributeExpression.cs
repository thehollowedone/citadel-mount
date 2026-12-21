namespace Deadlock.Particles
{
    using Vector3 = System.Numerics.Vector3;

    // The same expression can populate scratch fields during spawn and drive a live attribute later.
    sealed class VectorAttributeExpression
    {
        internal readonly struct Input
        {
            private readonly IVectorProvider provider;
            private readonly ParticleField field;
            private readonly Vector3 scale;
            private readonly bool initial;

            public Input(ParticleDefinitionParser parse, string key)
            {
                var data = parse.Data.GetSubCollection(key);
                var kind = data is { IsCollection: true } ? data.GetStringProperty("m_nType") : null;
                if (kind is "PVEC_TYPE_PARTICLE_VECTOR" or "PVEC_TYPE_PARTICLE_INITIAL_VECTOR")
                {
                    // Compiled inputs carry an unrelated default control point even for particle fields.
                    var nested = parse.Nested(data);
                    field = nested.ParticleField("m_nVectorAttribute");
                    scale = nested.Vector3("m_vVectorAttributeScale", Vector3.One);
                    initial = kind == "PVEC_TYPE_PARTICLE_INITIAL_VECTOR";
                    return;
                }

                provider = parse.VectorProvider(key, new LiteralVectorProvider(Vector3.Zero));
            }

            public Vector3 Read(ref Particle particle, ParticleCollection particles, ParticleSystemState state, bool spawn)
            {
                if (provider != null)
                    return provider.NextVector(ref particle, state);
                return scale * (initial && !spawn ? particle.GetInitialVector(particles, field) : particle.GetVector(field));
            }
        }

        public ParticleField Output { get; }
        private readonly Input first;
        private readonly Input second;
        private readonly INumberProvider lerp;
        private readonly VectorExpression expression;
        private readonly ParticleSetMethod method;

        public VectorAttributeExpression(ParticleDefinitionParser parse)
        {
            Output = parse.ParticleField("m_nOutputField", ParticleField.Color);
            first = new Input(parse, "m_vInput1");
            second = new Input(parse, "m_vInput2");
            lerp = parse.NumberProvider("m_flLerp", new LiteralNumberProvider(0f));
            expression = parse.Enum("m_nExpression", VectorExpression.VECTOR_EXPRESSION_ADD);
            method = parse.Enum("m_nSetMethod", ParticleSetMethod.PARTICLE_SET_REPLACE_VALUE);
        }

        private static float Divide(float x, float y) => y == 0f ? 0f : x / y;

        public void Apply(ref Particle particle, ParticleCollection particles, ParticleSystemState state, float strength, bool spawn)
        {
            if (strength <= 0f)
                return;
            var a = first.Read(ref particle, particles, state, spawn);
            var b = second.Read(ref particle, particles, state, spawn);
            var value = expression switch
            {
                VectorExpression.VECTOR_EXPRESSION_ADD => a + b,
                VectorExpression.VECTOR_EXPRESSION_SUBTRACT => a - b,
                VectorExpression.VECTOR_EXPRESSION_MUL => a * b,
                VectorExpression.VECTOR_EXPRESSION_DIVIDE => new Vector3(Divide(a.X, b.X), Divide(a.Y, b.Y), Divide(a.Z, b.Z)),
                VectorExpression.VECTOR_EXPRESSION_INPUT_1 => a,
                VectorExpression.VECTOR_EXPRESSION_MIN => Vector3.Min(a, b),
                VectorExpression.VECTOR_EXPRESSION_MAX => Vector3.Max(a, b),
                VectorExpression.VECTOR_EXPRESSION_CROSSPRODUCT => Vector3.Cross(a, b),
                VectorExpression.VECTOR_EXPRESSION_LERP => Vector3.Lerp(a, b, lerp.NextNumber(ref particle, state)),
                _ => Vector3.Zero
            };
            var target = spawn
                ? particle.ModifyVectorBySetMethodAtSpawn(particles, Output, value, method)
                : particle.ModifyVectorBySetMethod(particles, Output, value, method);
            particle.SetVector(Output, Vector3.Lerp(particle.GetVector(Output), target, MathUtils.Saturate(strength)));
        }
    }
}

namespace Deadlock.Particles.Initializers
{
    sealed class InitVectorAttributeExpression(ParticleDefinitionParser parse) : ParticleFunctionInitializer(parse)
    {
        private readonly VectorAttributeExpression expression = new(parse);
        // The rope preview includes an extra position offset for the particle editor.
        private readonly bool toolsOnly = parse.Data.GetStringProperty("m_nToolsState") == "PARTICLE_TOOLS_STATE_TOOLS_ONLY";
        public override ulong WrittenFields => toolsOnly ? 0 : FieldMask(expression.Output);

        public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState state)
        {
            if (!toolsOnly)
                expression.Apply(ref particle, particles, state, GetOperatorRunStrength(state), true);
            return particle;
        }
    }
}

namespace Deadlock.Particles.Operators
{
    sealed class SetVectorAttributeExpression(ParticleDefinitionParser parse) : ParticleFunctionOperator(parse)
    {
        private readonly VectorAttributeExpression expression = new(parse);

        public override void Operate(ParticleCollection particles, float frameTime, ParticleSystemState state, float strength)
        {
            foreach (ref var particle in particles.Current)
                expression.Apply(ref particle, particles, state, strength, false);
        }
    }
}

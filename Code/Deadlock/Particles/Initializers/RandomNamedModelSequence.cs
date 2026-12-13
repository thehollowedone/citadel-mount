using System;
using System.Linq;

namespace Deadlock.Particles.Initializers;

internal sealed class RandomNamedModelSequence(ParticleDefinitionParser parse) : ParticleFunctionInitializer(parse)
{
    private readonly ParticleField output = parse.ParticleField("m_nFieldOutput", ParticleField.SecondSequenceNumber);
    private readonly bool shuffle = parse.Boolean("m_bShuffle", false);
    private readonly string[] names = parse.Data.GetArray("m_names")?.Select(item => (string)item).ToArray() ?? [];
    private int[] choices = [];
    private int[] order = [];
    private int cursor;

    public override ulong WrittenFields => FieldMask(output);

    public void Bind(ParticleField field, DeadlockLegacySequence[] clips)
    {
        if (field != output || clips.Length == 0)
            return;

        choices = names.Select(name => clips.FirstOrDefault(clip => clip.Name == name))
            .OfType<DeadlockLegacySequence>().Select(clip => clip.Index).ToArray();
        order = new int[choices.Length];
        Reset();
    }

    public override void Reset()
    {
        choices.CopyTo(order, 0);
        cursor = order.Length;
    }

    public override Particle Initialize(ref Particle particle, ParticleCollection particles, ParticleSystemState state)
    {
        if (order.Length == 0)
            return particle;

        int Draw(int count) => Math.Min((int)(state.Random.Next() * count), count - 1);
        if (shuffle && cursor == order.Length)
        {
            for (var i = order.Length - 1; i > 0; i--)
            {
                var j = Draw(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            cursor = 0;
        }

        particle.SetScalar(output, order[shuffle ? cursor++ : Draw(order.Length)]);
        return particle;
    }
}

namespace Deadlock;

[Sandbox.ModelEditor.GameData( "deadlock_legacy_sequences" )]
public sealed class DeadlockLegacySequences
{
	[Hide] public List<DeadlockLegacySequence> Clips { get; set; } = [];
}

public sealed class DeadlockLegacySequence
{
	[Property] public int Index { get; set; }
	[Property] public string Name { get; set; }
	[Property] public float FramesPerSecond { get; set; }
	[Property] public bool Looping { get; set; }
}

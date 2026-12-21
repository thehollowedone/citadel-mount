namespace Deadlock;

/// <summary>Apply randomizecycle after scene load. The sequence time isn't serialized with the renderer.</summary>
[Hide]
public sealed class DeadlockRandomCycle : Component, Component.ExecuteInEditor
{
	protected override void OnStart()
	{
		if ( GameObject.GetComponent<SkinnedModelRenderer>() is { UseAnimGraph: false } skin )
			skin.Sequence.TimeNormalized = System.Random.Shared.NextSingle();
	}
}

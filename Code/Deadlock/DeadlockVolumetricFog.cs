using Sandbox;

namespace Deadlock;

/// <summary>
/// Applies the mounted map's fog controller settings after s&amp;box has set its camera defaults.
/// </summary>
[Hide]
public sealed class DeadlockVolumetricFog : BasePostProcess
{
	[Property] public float DrawDistance { get; set; } = 4096f;
	[Property] public float FadeInStart { get; set; } = 64f;
	[Property] public float FadeInEnd { get; set; } = 256f;
	[Property] public float Anisotropy { get; set; } = 1f;
	[Property] public float Scattering { get; set; } = 1f;
	[Property] public float IndirectStrength { get; set; } = 1f;

	public override bool IsCameraEffect => true;

	public override void Render()
	{
		if ( !TargetCamera.ClearFlags.Contains( ClearFlags.Color ) )
			return;

		// Keep the engine's fog quality, volume presence, and baked texture selection.
		var fog = TargetCamera.VolumetricFog;
		fog.DrawDistance = DrawDistance;
		fog.FadeInStart = FadeInStart;
		fog.FadeInEnd = FadeInEnd;
		fog.Anisotropy = Anisotropy;
		fog.Scattering = Scattering;
		fog.IndirectStrength = IndirectStrength;
	}
}

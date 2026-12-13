namespace Deadlock;

/// <summary>Drop references owned by this mount. Other scenes can still own the same engine resources.</summary>
public static class DeadlockRenderCache
{
	public static void Release()
	{
		DeadlockMaterialExpressions.ClearCache();
		DeadlockBloomLayer.ClearCache();
		DeadlockNprOutline.ClearCache();
		Particles.Renderers.ParticleTextureLayer.ClearCache();
	}
}

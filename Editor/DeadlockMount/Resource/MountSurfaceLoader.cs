namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Serves the s&amp;box surface of each Deadlock surface property under <c>surfaces/&lt;property&gt;</c>. The engine
/// runs the returned surface's <c>PostLoad</c>, which registers the property natively under the path it was loaded
/// from, so a material or a hitbox naming that path resolves to it and a trace reports the property's own name.
/// </summary>
internal sealed class MountSurfaceLoader : ResourceLoader<DeadlockMount>
{
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return Host.HasSurfaceProperty( name ) ? new MountSurfaceLoader() : null;
	}

	protected override object Load() => Host.MountedSurface( Name );
}

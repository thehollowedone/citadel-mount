using Sandbox.Rendering;

namespace Deadlock;

/// <summary>Draw after ordinary transparency on each active camera, including remote feeds.</summary>
internal sealed class DeadlockTranslucentPass( string name, int order, bool copyFrame = false )
{
	private readonly Dictionary<CameraComponent, CommandList> views = [];
	private readonly Dictionary<CameraComponent, Frustum> frusta = [];
	private readonly HashSet<CameraComponent> copied = [];
	private readonly HashSet<ModelRenderer> hidden = [];

	public void Begin( Scene scene )
	{
		foreach ( var (camera, list) in views )
		{
			list.Reset();
			if ( camera.IsValid() && camera.Active && camera.Scene == scene ) continue;
			if ( camera.IsValid() ) camera.RemoveCommandList( list );
			views.Remove( camera );
		}
		foreach ( var camera in scene.GetAllComponents<CameraComponent>() )
		{
			if ( !camera.Active || views.ContainsKey( camera ) ) continue;
			var list = new CommandList( name );
			camera.AddCommandList( list, Stage.AfterTransparent, order );
			views.Add( camera, list );
		}
		if ( views.Count == 0 ) Restore();
		if ( !copyFrame ) return;
		copied.Clear();
		frusta.Clear();
		foreach ( var camera in views.Keys ) frusta[camera] = camera.GetFrustum();
	}

	public void Draw( ModelRenderer renderer )
	{
		if ( views.Count == 0 || !renderer.IsValid() || !renderer.Active ) return;
		if ( renderer.RenderOptions.Game )
		{
			hidden.Add( renderer );
			renderer.RenderOptions.Game = false;
		}
		else if ( !hidden.Contains( renderer ) ) return;

		// Explicit command list draws bypass the camera's normal scene tag filtering.
		foreach ( var (camera, list) in views )
		{
			if ( !camera.RenderTags.IsEmpty && !renderer.GameObject.Tags.HasAny( camera.RenderTags ) ) continue;
			if ( !camera.RenderExcludeTags.IsEmpty && renderer.GameObject.Tags.HasAny( camera.RenderExcludeTags ) ) continue;
			if ( copyFrame )
			{
				if ( renderer.SceneObject is not { } obj || !frusta[camera].IsInside( obj.Bounds, true ) ) continue;
				if ( copied.Add( camera ) ) list.Attributes.GrabFrameTexture( "FrameBufferCopyTexture" );
			}
			list.DrawRenderer( renderer, new RendererSetup() );
		}
	}

	private void Restore()
	{
		foreach ( var renderer in hidden )
			if ( renderer.IsValid() ) renderer.RenderOptions.Game = true;
		hidden.Clear();
	}

	public void Detach()
	{
		foreach ( var (camera, list) in views )
		{
			if ( camera.IsValid() ) camera.RemoveCommandList( list );
			list.Reset();
		}
		views.Clear();
		frusta.Clear();
		copied.Clear();
		Restore();
	}
}

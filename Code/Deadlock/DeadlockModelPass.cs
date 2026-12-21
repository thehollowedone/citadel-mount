using System;

namespace Deadlock;

/// <summary>
/// Draws the GameObject's model a second time with other materials: a hidden child renderer (bone merged to a skinned
/// one), made only when one of the model's materials has a copy for the pass. Every other slot draws nothing.
/// </summary>
public abstract partial class DeadlockModelPass : Component, Component.ExecuteInEditor
{
	// The pbr ports that carry the passes' features, F_NPR_OUTLINE and F_BLOOM_LAYER: the official mount's compiled
	// shader, and the mount's own two halves of pbr.vfx, which general surfaces are imported onto (the toon one for
	// NPR materials, the props one for the rest). Asked by path because Shader.Schema reports no features for any
	// compiled shader: the compiler's output is SLGC, which it takes for a Slang module.
	protected const string OfficialShaderPath = "shaders/deadlock/pbr.shader";
	protected const string OwnShaderPath = "shaders/deadlock_pbr.shader";
	protected const string OwnHeroShaderPath = "shaders/deadlock_hero.shader";

	private ModelRenderer _copy;
	private ModelRenderer _body;
	private Model _model;
	private bool _copyEnabled;

	/// <summary>
	/// The child's name.
	/// </summary>
	protected abstract string PassName { get; }

	/// <summary>
	/// The pass's copy of a material, or null where the model draws nothing in this pass.
	/// </summary>
	protected abstract Material CopyOf( Material material );

	/// <summary>
	/// A material that draws nothing in this pass.
	/// </summary>
	protected abstract Material Nothing();

	/// <summary>
	/// Sets the child renderer up for the pass, once it has the model.
	/// </summary>
	protected virtual void Configure( ModelRenderer copy )
	{
	}

	protected override void OnDisabled()
	{
		DestroyCopy();
		_model = null;
	}

	protected override void OnUpdate()
	{
		if ( !_body.IsValid() )
			_body = Components.Get<ModelRenderer>();

		var body = _body;
		var model = body.IsValid() ? body.Model : null;

		if ( model != _model || (_copy is not null && !_copy.IsValid()) )
		{
			_model = model;
			DestroyCopy();

			if ( model is not null && model.Materials.Any( x => CopyOf( x ) is not null ) )
				CreateCopy( body );
		}

		if ( !_copy.IsValid() )
			return;

		// A renderer's Enabled write wakes whatever draws it; only write the change.
		if ( _copyEnabled != body.Enabled )
		{
			_copyEnabled = body.Enabled;
			_copy.Enabled = body.Enabled;
		}

		if ( _copy.MaterialGroup != body.MaterialGroup )
		{
			_copy.MaterialGroup = body.MaterialGroup;
			OverrideMaterials( body );
		}
	}

	private void CreateCopy( ModelRenderer body )
	{
		var copyObject = new GameObject( true, PassName );
		copyObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		copyObject.SetParent( GameObject, false );

		_copy = body is SkinnedModelRenderer ? copyObject.Components.Create<SkinnedModelRenderer>() : copyObject.Components.Create<ModelRenderer>();
		_copy.Model = _model;
		_copy.MaterialGroup = body.MaterialGroup;

		// Merged before anything else updates it: set up as a skinned renderer of its own first, under the body, it
		// leaves the body undrawn.
		if ( body is SkinnedModelRenderer skinned && _copy is SkinnedModelRenderer copy )
			copy.BoneMergeTarget = skinned;

		_copy.RenderType = ModelRenderer.ShadowRenderType.Off;
		Configure( _copy );
		OverrideMaterials( body );
		_copyEnabled = _copy.Enabled;
	}

	private void DestroyCopy()
	{
		if ( _copy.IsValid() )
			_copy.GameObject.Destroy();

		_copy = null;
	}

	/// <summary>
	/// Every slot gets the pass's copy of the material the body draws it with, or a material that draws nothing.
	/// </summary>
	private void OverrideMaterials( ModelRenderer body )
	{
		for ( var slot = 0; slot < _copy.Materials.Count; slot++ )
		{
			var material = body.MaterialOverride ?? body.Materials.GetOverride( slot ) ?? body.Materials.GetOriginal( slot );
			_copy.Materials.SetOverride( slot, CopyOf( material ) ?? Nothing() );
		}
	}

	/// <summary>
	/// A copy of a material with a feature turned on, cached by name.
	/// </summary>
	protected static Material CachedCopy( Dictionary<string, Material> cache, Material material, string suffix, Action<Material> setup )
	{
		var key = material.Name ?? material.ResourcePath;
		if ( key is null )
			return null;

		lock ( cache )
		{
			if ( cache.TryGetValue( key, out var copy ) && copy.IsValid() )
				return copy;

			copy = material.CreateCopy( $"{key}_{suffix}" );
			setup( copy );
			cache[key] = copy;
			return copy;
		}
	}
}

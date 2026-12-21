using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Sandbox spell items using two props from the mounted archive.</summary>
internal sealed record MountedFocus(
	string Slug, string Title, string ModelPath, Color LightColor, float Size, float Delay, float Power, string Description )
{
	internal static IReadOnlyList<MountedFocus> Catalog { get; } =
	[
		new( "oracle_pulse", "Oracle Pulse", "models/props_street/news_stand_crystal_ball_01.vmdl", new Color( 0.23f, 0.7f, 1f ), 8f, 0.38f, 16f,
			"Spell focus: a 16-damage pulse every 0.38 s, no ammo. NPCs pick it up and fire it like a rifle." ),
		new( "ember_lantern", "Ember Lantern", "models/props_market/lantern_01.vmdl", new Color( 1f, 0.43f, 0.14f ), 12f, 0.85f, 32f,
			"Spell focus: a 32-damage ember every 0.85 s, no ammo. NPCs pick it up and fire it like a rifle." )
	];

	private SkinnedModelRenderer AddVisual( GameObject root, Vector3 center )
	{
		var model = Model.Load( global::Deadlock.DeadlockMounts.Path( ModelPath ) );
		if ( model is not { IsValid: true, IsError: false } )
			throw new InvalidOperationException( $"Could not load {ModelPath}." );
		var scale = Size / Math.Max( 1f, model.Bounds.Size.Length );
		var visual = new GameObject( root, true, Title );
		visual.LocalScale = Vector3.One * scale;
		visual.LocalPosition = center - model.Bounds.Center * scale;
		var renderer = visual.Components.Create<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		return renderer;
	}

	internal void BuildModel( bool view )
	{
		var root = new GameObject( false, Title );
		var center = view ? new Vector3( 24, -10, -7 ) : new Vector3( 3, 0, 4 );
		var model = root.Components.Create<BaseWeaponModel>();
		model.Renderer = AddVisual( root, center );
		var glow = new GameObject( root, true, "Glow" );
		glow.LocalPosition = center + Vector3.Forward * (Size * 0.3f);
		var light = glow.Components.Create<PointLight>();
		light.LightColor = LightColor;
		light.Radius = 28f;
		light.Shadows = false;
		model.MuzzleGameObject = glow;
		model.MuzzleEffect = null;
		model.EjectBrass = null;
		root.Enabled = true;
	}

	internal void Build()
	{
		var root = new GameObject( false, Title );
		var focus = root.Components.Create<BaseCombatWeapon>();
		focus.DisplayName = Title;
		focus.PreferredSlot = 4;
		focus.HoldType = WeaponHolds.Item;
		focus.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
		focus.UsesAmmo = false;
		focus.PrimaryDelay = Delay;
		focus.PrimaryAutomatic = true;
		focus.Ballistics = new BaseCombatWeapon.BallisticConfig { Damage = Power };
		focus.UsableByNpcs = true;
		focus.Npc = new BaseCombatWeapon.NpcUsage { CanBePickedUp = true };
		focus.ViewModelPrefab = GameObject.GetPrefab( global::Deadlock.DeadlockMounts.Path( $"presentation/{Slug}_view.prefab" ) );
		focus.WorldModelPrefab = GameObject.GetPrefab( global::Deadlock.DeadlockMounts.Path( $"presentation/{Slug}_world.prefab" ) );
		var visual = AddVisual( root, Vector3.Up * (Size * 0.5f) );
		var box = root.Components.Create<BoxCollider>();
		box.Center = Vector3.Up * (Size * 0.5f);
		box.Scale = visual.Model.Bounds.Size * visual.GameObject.LocalScale;
		root.Components.Create<Rigidbody>().MassOverride = MountedMass.ForBounds( visual.Model.Bounds, "metal" );
		root.Enabled = true;
	}
}

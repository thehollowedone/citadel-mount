namespace Deadlock;

/// <summary>Rewards a mapped breakable once and restores its child if the map specifies a delay.</summary>
[Hide]
public sealed partial class DeadlockBreakableRespawn : Component
{
	[Property] public float Delay { get; set; }
	private Model pending;
	private Color color;
	private string material;
	private float remaining;
	private MountedBreakableProp rules;

	public static Prop AddStaticProp( GameObject target, Model model, Color tint, string skin )
	{
		target.NetworkMode = NetworkMode.Object;
		target.Network.Flags |= NetworkFlags.NoTransformSync;
		// A one-shot map prop lives directly on its entity. Respawning props already
		// have a watcher on their persistent parent, including on subsequent lives.
		if ( target.GetComponent<DeadlockEntity>().IsValid() && !target.GetComponent<DeadlockBreakableRespawn>().IsValid() )
			target.Components.Create<DeadlockBreakableRespawn>();
		var prop = target.Components.Create<Prop>();
		prop.IsStatic = true;
		prop.Model = model;
		prop.Health = 1;
		prop.Tint = tint;
		if ( !string.IsNullOrEmpty( skin ) )
			prop.MaterialGroup = skin;
		if ( DeadlockNprOutline.HasOutline( model ) )
			target.Components.Create<DeadlockNprOutline>();
		if ( DeadlockBloomLayer.HasBloom( model ) )
			target.Components.Create<DeadlockBloomLayer>();
		return prop;
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor || (Networking.IsActive && !Networking.IsHost) )
			return;

		if ( (GetComponent<Prop>() ?? GetComponentInChildren<Prop>()) is { } initial )
			Watch( initial );
	}

	private void Watch( Prop prop )
	{
		rules = prop.GetComponent<MountedBreakableProp>();

		void Broken()
		{
			prop.OnPropBreak -= Broken;
			if ( !Networking.IsHost || !IsValid ) return;
			if ( !IsProxy && GetComponent<DeadlockEntity>()?.Classname is ("citadel_breakable_prop" or "citadel_breakable_prop_hideout")
				&& GetComponentInParent<DeadlockEncounters>() is { } map )
				map.RewardBreakable( WorldPosition, rules );
			if ( Delay is not (>= 1 and <= 600) )
				return;
			pending = prop.Model;
			color = prop.Tint;
			material = prop.MaterialGroup;
			remaining = Delay;
		}
		prop.OnPropBreak += Broken;
	}

	protected override void OnUpdate()
	{
		if ( pending is null || (remaining -= Time.Delta) > 0 )
			return;
		var model = pending;
		pending = null;
		if ( !Networking.IsHost || !model.IsValid() || GetComponentInChildren<Prop>( true ) is not null )
			return;

		var child = new GameObject( false, "Breakable" );
		child.SetParent( GameObject, false );
		var respawned = AddStaticProp( child, model, color, material );
		rules?.CopyTo( child.Components.GetOrCreate<MountedBreakableProp>() );
		Watch( respawned );
		child.Enabled = true;
		if ( Networking.IsActive && !child.NetworkSpawn( true, null ) )
		{
			child.Destroy();
			pending = model;
			remaining = Delay;
		}
	}
}

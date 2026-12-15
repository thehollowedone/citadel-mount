namespace Deadlock;

[Hide]
public sealed partial class DeadlockHolidayTree : Component, Component.IPressable
{
	[Property] public List<DeadlockPracticeTarget> Presents { get; set; } = [];
	[Property] public float Distance { get; set; }
	[Property] public GameObject LabelAnchor { get; set; }
	private TextRenderer caption;
	private int lastCount = -1;
	private float remaining;
	public int Available => Presents.Count( t => t.IsValid() && t.Active && t.Capacity > 0 && t.DamageTaken < t.Capacity );

	private bool Near( IPressable.Event e ) => Active && e.Source.IsValid() && e.Source.Scene == Scene &&
		e.Source.WorldPosition.DistanceSquared( WorldPosition ) <= Distance * Distance;
	bool IPressable.CanPress( IPressable.Event e ) => Near( e );
	private const string ActionLabel = "Check presents";
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		DeadlockHud.Tooltip( this, e, new IPressable.Tooltip( ActionLabel, "redeem", null ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, ActionLabel );
	bool IPressable.Press( IPressable.Event e )
	{
		if ( !Near( e ) ) return false;
		remaining = 4;
		RefreshSign();
		return true;
	}

	protected override void OnUpdate()
	{
		if ( remaining > 0 ) remaining = System.Math.Max( 0, remaining - Time.Delta );
		RefreshSign();
	}

	private void RefreshSign()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !caption.IsValid() )
		{
			var go = new GameObject( GameObject, true, "Holiday gift sign" );
			go.NetworkMode = NetworkMode.Never;
			go.WorldPosition = LabelAnchor.IsValid() ? LabelAnchor.WorldPosition : WorldPosition + Vector3.Up * 115;
			go.LocalScale = Vector3.One * .12f;
			caption = go.Components.Create<TextRenderer>();
			caption.Billboard = LabelAnchor.IsValid() ? TextRenderer.BillboardMode.YOnly : TextRenderer.BillboardMode.Always;
		}
		caption.Enabled = remaining > 0 || ( Scene.Camera is { } camera && camera.WorldPosition.DistanceSquared( WorldPosition ) < 950 * 950 );
		var count = remaining > 0 ? Available : -2;
		if ( count == lastCount ) return;
		lastCount = count;
		var message = count switch
		{
			-2 => "Gifts from Santa 2026",
			0 => "Presents are refilling",
			1 => "1 present ready",
			_ => $"{count} presents ready"
		};
		caption.TextScope = new TextRendering.Scope( message, new Color( .83f, 1f, .96f ), 64, "Inter", 800 );
	}

	protected override void OnDisabled()
	{
		if ( caption.IsValid() ) caption.GameObject.Destroy();
		lastCount = -1;
		remaining = 0;
	}
}

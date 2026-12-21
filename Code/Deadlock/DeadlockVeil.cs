namespace Deadlock;

/// <summary>Composite dedicated doorway veils over the scene before ice and smoke.</summary>
[Hide]
public sealed partial class DeadlockVeil : Component, Component.ExecuteInEditor
{
	[Property] public List<ModelRenderer> Veils { get; set; } = [];
	private readonly DeadlockTranslucentPass pass = new( "Deadlock Veils", -2, copyFrame: true );

	// Two samples 50 ms apart are 0.6 m for a sprinting hero, and the step between them is tested as a segment, so
	// no crossing falls between two scans. A hero standing in a veil is not crossing it.
	private const float ScanInterval = .05f;

	// A veil's bounds are a curtain, flat on at least one axis: grown, so a step along its own plane still meets it.
	private const float Skin = 2f;

	private readonly Dictionary<DeadlockHero, Vector3> walked = [];
	private readonly List<DeadlockHero> gone = [];
	private float nextScan;

	protected override void OnPreRender()
	{
		pass.Begin( Scene );
		foreach ( var veil in Veils ) pass.Draw( veil );
	}

	// A veil blocks sight and nothing else, so nothing else in the mount reports a body passing through one. The
	// crossing is the step that leaves a veil's box from outside and lands inside it or cuts through it outright.
	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || Veils.Count == 0 ) return;
		if ( Time.Now < nextScan ) return;
		nextScan = Time.Now + ScanInterval;

		gone.Clear();
		foreach ( var hero in walked.Keys )
			if ( !hero.IsValid() || !hero.Active ) gone.Add( hero );
		foreach ( var hero in gone ) walked.Remove( hero );

		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			if ( !hero.Active ) continue;
			var at = hero.WorldPosition;
			if ( walked.TryGetValue( hero, out var from ) && Crossed( from, at ) )
				DeadlockItemActives.NotifyVeilCrossed( hero.GameObject );
			walked[hero] = at;
		}
	}

	private bool Crossed( Vector3 from, Vector3 to )
	{
		foreach ( var veil in Veils )
		{
			if ( !veil.IsValid() || veil.Model is not { } model ) continue;
			var box = model.Bounds.Transform( veil.WorldTransform ).Grow( Skin );
			if ( box.Contains( from, 0f ) ) continue;
			if ( box.Contains( to, 0f ) ) return true;
			var step = to - from;
			if ( step.Length > 0f && box.Trace( new Ray( from, step.Normal ), step.Length, out _ ) ) return true;
		}
		return false;
	}

	protected override void OnDisabled() => pass.Detach();
}

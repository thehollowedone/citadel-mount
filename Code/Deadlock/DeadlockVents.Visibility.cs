namespace Deadlock;

public sealed partial class DeadlockVents
{
	private readonly Dictionary<ModelRenderer, (bool Game, bool Bloom)> hidden = [];
	private readonly HashSet<ModelRenderer> needed = [];
	private string localStatus;

	public string Status( GameObject pawn )
	{
		if ( !Active || !Eligible( pawn ) ) return null;
		if ( Concealed( pawn, null ) ) return "Concealed in steam";
		if ( !sheltered.TryGetValue( pawn, out var contact ) && !affected.TryGetValue( pawn, out contact ) ) return null;
		return clock < contact.RevealedUntil ? "Revealed" : "Entering cover";
	}

	// Only suppress the remote model in this client's view. Damage, traces,
	// control and regeneration continue to use the host's live pawn.
	private void UpdateVisibility()
	{
		localStatus = null;
		if ( sheltered.Count == 0 && affected.Count == 0 )
		{
			RestoreVisible();
			return;
		}
		var viewer = heroes.FirstOrDefault( h => !h.IsProxy && h.Camera.IsValid() && h.Camera == Scene.Camera )?.GameObject ??
			Scene.GetAllComponents<PlayerController>().FirstOrDefault( pc => pc.Active && !pc.IsProxy )?.GameObject ??
			heroes.FirstOrDefault( h => !h.IsProxy )?.GameObject;
		if ( !viewer.IsValid() )
		{
			RestoreVisible();
			return;
		}
		localStatus = Status( viewer );
		var teams = GetComponent<DeadlockLaneRoutes>() is { RoundLive: true };
		foreach ( var pawn in sheltered.Keys ) Check( pawn );
		foreach ( var pawn in affected.Keys )
			if ( !sheltered.ContainsKey( pawn ) ) Check( pawn );
		RestoreVisible();

		void Check( GameObject pawn )
		{
			if ( !pawn.IsValid() || !pawn.IsProxy || !Concealed( pawn, viewer ) ||
				(teams && DeadlockLaneRoutes.TeamFor( pawn ) == DeadlockLaneRoutes.TeamFor( viewer )) ) return;
			foreach ( var renderer in pawn.GetComponentsInChildren<ModelRenderer>() )
			{
				if ( !renderer.Active ) continue;
				needed.Add( renderer );
				if ( !hidden.TryAdd( renderer, (renderer.RenderOptions.Game, renderer.RenderOptions.Bloom) ) ) continue;
				renderer.RenderOptions.Game = false;
				renderer.RenderOptions.Bloom = false;
			}
		}
	}

	private void RestoreVisible()
	{
		foreach ( var (renderer, options) in hidden )
		{
			if ( needed.Contains( renderer ) ) continue;
			if ( renderer.IsValid() )
			{
				if ( options.Game ) renderer.RenderOptions.Game = true;
				if ( options.Bloom ) renderer.RenderOptions.Bloom = true;
			}
			hidden.Remove( renderer );
		}
		needed.Clear();
	}
}

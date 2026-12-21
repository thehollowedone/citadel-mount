namespace Deadlock;

/// <summary>Stationary practice actors use the mounted hero graph without creating a local player or camera.</summary>
[Hide]
public sealed class DeadlockTraineePose : Component
{
	internal static bool TryBind( SkinnedModelRenderer body, string model, string graph )
	{
		if ( !body.IsValid() || string.IsNullOrWhiteSpace( model ) ) return false;

		var hero = Model.Load( DeadlockMounts.Path( model ) );
		if ( hero is not { IsValid: true, IsError: false, BoneCount: > 0 } ) return false;
		if ( string.IsNullOrWhiteSpace( graph ) && hero.TryGetData<DeadlockAnimGraphs>( out var graphs )
			&& graphs?.Graphs is { Count: > 0 } references )
			graph = references[0].Graph;
		var resource = DeadlockAnimationGraph.Find( graph );
		if ( resource?.Root is null || resource.Load( resource.Root ) is null ) return false;

		body.Model = hero;
		body.UseAnimGraph = false;
		// A body built for AnimGraph 2 already carries an animator from its prefab; a second one would step the
		// same skeleton twice and leave the first, graph-less one answering every lookup on the body. The
		// prefab's own is authored for the trooper model and turns itself off outside play mode, so the bind
		// takes it over: one animator, this graph, stepping itself in the editor too.
		var animator = body.GetComponent<DeadlockAnimator>() ?? body.Components.Create<DeadlockAnimator>();
		animator.Enabled = true;
		animator.UpdateAutomatically = true;
		animator.PlayInEditor = true;
		animator.Renderer = body;
		animator.Graph = resource;
		Resting( animator );
		body.Components.GetOrCreate<DeadlockTraineePose>();
		if ( DeadlockNprOutline.HasOutline( hero ) ) body.Components.GetOrCreate<DeadlockNprOutline>();
		return true;
	}

	private static void Resting( DeadlockAnimator animator )
	{
		animator.SetId( "aim_set", "idle" );
		animator.SetId( "movement_type", "" );
		animator.SetId( "base_state", "" );
		animator.SetId( "base_action", "" );
		animator.SetId( "hero_action_source", "" );
		animator.SetFloat( "forward_speed", 0 );
		animator.SetFloat( "strafe_speed", 0 );
		animator.SetFloat( "move_speed", 0 );
		animator.SetFloat( "vertical_speed", 0 );
	}

	protected override void OnEnabled()
	{
		// Parameters are local runtime state. Initialize on each peer after network spawn.
		if ( GetComponent<DeadlockAnimator>() is { } animator ) Resting( animator );
	}
}

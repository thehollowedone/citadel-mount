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
		var animator = body.Components.Create<DeadlockAnimator>();
		animator.Renderer = body;
		animator.Graph = resource;
		body.Components.Create<DeadlockTraineePose>();
		if ( DeadlockNprOutline.HasOutline( hero ) ) body.Components.Create<DeadlockNprOutline>();
		return true;
	}

	protected override void OnEnabled()
	{
		// Parameters are local runtime state. Initialize on each peer after network spawn.
		if ( GetComponent<DeadlockAnimator>() is not { } animator ) return;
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
}

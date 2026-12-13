using Sandbox.Npcs.Tasks;
using System;

namespace Deadlock;

// Mounted maps may have multiple walkable levels at the same XY and no
// navigation mesh. Plan only the next stretch, then recheck each live step.
internal sealed class EscortMarchTask( Vector3 goal, float pace ) : BaseTask
{
	private readonly record struct Node( Vector3 Position, int Parent, float Cost, int X, int Y );
	private readonly PriorityQueue<int, float> open = new();
	private readonly List<Node> nodes = [];
	private readonly HashSet<(int, int, int)> seen = [];
	private readonly Stack<Vector3> path = new();
	private float last;
	private float credit;
	private Vector3? floor;
	private float fallSpeed;
	private float nextContact;
	private const float Cell = 40;
	private const int Limit = 2600;
	private Rotation grid;

	protected override void OnStart()
	{
		var origin = Npc.WorldPosition;
		// A narrow entrance can fall between two columns. Reorient the grid
		// after an exhausted search instead of repeating the same samples.
		grid = Rotation.FromYaw( (Npc is MountedLaneTrooper unit ? unit.BlockedPlans % 4 : 0) * 22.5f );
		nodes.Add( new( origin, -1, 0, 0, 0 ) );
		seen.Add( (0, 0, Level( origin )) );
		open.Enqueue( 0, 0 );
		last = Time.Now;
	}

	private static int Level( Vector3 at ) => (int)MathF.Round( at.z / 48 );

	private bool Search()
	{
		bool final = Npc is MountedLaneTrooper { FinalStretch: true } or MountedLaneTrooper { RoundTarget: not null };
		// Keep short patrol searches cheap. A long detour also needs the
		// final approach budget so a blocked lane can replan before the
		// crowd moves again. Keep the same total node and sweep limits.
		int slice = final || (Npc is MountedLaneTrooper { LaneTeam: 2 or 3 } && nodes.Count >= 256) ? 32 : 16;
		for ( int budget = 0; budget < slice && nodes.Count < Limit && open.TryDequeue( out var index, out _ ); budget++ )
		{
			var n = nodes[index];
			float tolerance = final ? 28.4f : 145;
			// A crowded endpoint may be unreachable even when the approach has
			// an open shot. Siege still rechecks the live eye ray on arrival.
			bool reached = (goal - n.Position).WithZ( 0 ).Length <= tolerance && MathF.Abs( n.Position.z - goal.z ) <= 100;
			if ( reached || (final && Npc is MountedLaneTrooper unit && unit.HasFiringPosition( n.Position )) )
			{
				for ( int i = index; i > 0; i = nodes[i].Parent )
				{
					var node = nodes[i];
					var prev = nodes[node.Parent];
					for ( int k = 4; k > 0; k-- )
						path.Push( Vector3.Lerp( prev.Position, node.Position, k * .25f ) );
				}
				return true;
			}
			for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
			{
				int col = n.X + x, row = n.Y + y;
				if ( seen.Contains( (col, row, Level( n.Position )) ) ) continue;
				var step = grid * new Vector3( x, y, 0 ) * (Cell / 4);
				Vector3 landing = n.Position;
				bool valid = true;
				for ( int j = 0; j < 4; j++ )
				{
					if ( GroundMarchTask.TryLand( Npc, landing, landing + step, out var next ) )
						landing = next;
					else { valid = false; break; }
				}
				if ( !valid || !seen.Add( (col, row, Level( landing )) ) ) continue;
				var cost = n.Cost + landing.Distance( n.Position );
				open.Enqueue( nodes.Count, cost + 1.6f * landing.Distance( goal ) );
				nodes.Add( new( landing, index, cost, col, row ) );
			}
		}
		return false;
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || (!unit.EscortSource.IsValid() && unit.LaneTeam == 0) )
			return TaskResult.Failed;
		float dt = Math.Clamp( Time.Now - last, 0, .05f );
		last = Time.Now;
		if ( floor is { } landing )
		{
			if ( unit.GetComponent<CapsuleCollider>() is not { } hull ) return TaskResult.Failed;
			var gravity = -unit.Scene.PhysicsWorld.Gravity.z;
			if ( !float.IsFinite( gravity ) || gravity <= 0 ) return TaskResult.Failed;
			fallSpeed += gravity * dt;
			var from = unit.WorldPosition;
			var to = from.WithZ( Math.Max( landing.z, from.z - fallSpeed * dt ) );
			var scale = unit.WorldScale;
			var shape = new Capsule( hull.Start * scale, hull.End * scale, Math.Max( 1, hull.Radius * scale.x - 1 ) );
			var hit = unit.Scene.Trace.Capsule( shape, from, to ).IgnoreGameObjectHierarchy( unit.GameObject ).WithoutTags( "trigger" ).Run();
			if ( hit.StartedSolid ) return TaskResult.Failed;
			// Leave the same ground clearance used by the route sweeps.
			unit.WorldPosition = hit.Hit ? hit.EndPosition.WithZ( Math.Min( from.z, hit.EndPosition.z + 1 ) ) : to;
			if ( hit.Hit || to.z <= landing.z ) floor = null;
			return TaskResult.Running;
		}
		if ( unit.EscortSource.IsValid() && unit.EscortSource.Holding ) return TaskResult.Success;
		if ( unit.LaneTeam != 0 && Time.Now >= nextContact )
		{
			nextContact = Time.Now + .2f;
			if ( unit.LaneOpponent().IsValid() ) return TaskResult.Success;
			if ( unit.RoundTarget is { } pathGoal && unit.CanSiege( pathGoal ) ) return TaskResult.Success;
		}
		if ( path.Count == 0 && !Search() )
		{
			if ( nodes.Count < Limit && open.Count > 0 ) return TaskResult.Running;
			unit.BlockedPlans++;
			unit.PatrolBlocked();
			return TaskResult.Failed;
		}
		// Replay the same swept substeps as the planner. Fractional frame
		// steps can leave the hull stranded on a different side of a lip.
		credit += (unit.EscortSource.IsValid() ? unit.EscortSource.Pace : pace) * dt;
		while ( path.TryPeek( out var next ) )
		{
			var delta = (next - unit.WorldPosition).WithZ( 0 );
			if ( delta.Length <= .05f ) { path.Pop(); continue; }
			if ( credit < delta.Length && delta.Length <= 32 ) break;
			if ( delta.Length > 32 || !GroundMarchTask.TryLand( unit, unit.WorldPosition, next, out var at ) )
			{
				unit.BlockedSteps++;
				unit.PatrolBlocked();
				return TaskResult.Failed;
			}
			path.Pop();
			unit.WorldRotation = Rotation.LookAt( delta );
			credit -= delta.Length;
			if ( unit.WorldPosition.z - at.z > 24 )
			{
				floor = at;
				fallSpeed = credit = 0;
				unit.WorldPosition = at.WithZ( unit.WorldPosition.z );
				return TaskResult.Running;
			}
			unit.WorldPosition = at;
		}
		return path.Count == 0 ? TaskResult.Success : TaskResult.Running;
	}
}

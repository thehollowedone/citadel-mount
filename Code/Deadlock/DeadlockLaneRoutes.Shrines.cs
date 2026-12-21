using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Deadlock;

public sealed partial class DeadlockLaneRoutes
{
	public sealed class Approach
	{
		[Property] public DeadlockPracticeTarget Target { get; set; }
		[Property] public int Team { get; set; }
		[Property] public List<Vector3> Points { get; set; } = [];

		internal float DistanceSquared( Vector3 at )
		{
			float best = float.MaxValue;
			for ( int i = 1; i < Points.Count; i++ )
			{
				var offset = at - Points[i - 1];
				var segment = Points[i] - Points[i - 1];
				if ( segment.LengthSquared < .001f ) continue;
				float t = Math.Clamp( offset.Dot( segment ) / segment.LengthSquared, 0, 1 );
				best = Math.Min( best, (offset - segment * t).LengthSquared );
			}
			return best;
		}
	}

	[Property] public List<Approach> Approaches { get; set; } = [];

	internal Approach FindShrine( MountedLaneTrooper unit ) => FindShrineAt( unit, unit.WorldPosition );

	internal Approach FindShrineAt( MountedLaneTrooper unit, Vector3 position )
	{
		if ( !Active || !unit.Active || unit.Health <= 0 || unit.LaneTeam is not (2 or 3) ||
			unit.LaneIndex < 0 || unit.LaneIndex >= Tracks.Count || !(unit.ShrineDps > 0 && unit.ShrineRange > 0) ) return null;
		var points = Tracks[unit.LaneIndex].Points;
		var end = unit.LaneTeam == 2 ? points[^1] : points[0];
		var local = WorldTransform.PointToLocal( position );
		if ( local.DistanceSquared( end ) > 1200 * 1200 ) return null;
		// The generators float above street level. Their named approach paths
		// describe the firing line, including the split between middle slots.
		Approach chosen = null;
		float nearest = unit.ShrineRange * unit.ShrineRange;
		foreach ( var path in Approaches )
		{
			var target = path.Target;
			if ( path.Team != 5 - unit.LaneTeam || !target.IsValid() || !target.Active ||
				target.DamageTaken >= target.TotalHealth || !target.Hull.IsValid() || !target.Hull.Active ) continue;
			float distance = path.DistanceSquared( end );
			if ( !(distance <= nearest && path.DistanceSquared( local ) <= unit.ShrineRange * unit.ShrineRange) ) continue;
			if ( !target.Body.IsValid() || !target.Body.Active ) continue;
			nearest = distance;
			chosen = path;
		}
		return chosen;
	}
}

public sealed partial class MountedLaneTrooper
{
	[Property] public float ShrineDps { get; set; }
	[Property] public float ShrineRange { get; set; }
	public sealed class SiegeProfile
	{
		[Property] public string Name { get; set; }
		[Property] public float Range { get; set; }
		[Property] public float Damage { get; set; }
		[Property] public float EndDamage { get; set; }
		[Property] public float EndTime { get; set; }
		[Property] public float Resistance { get; set; }
	}
	[Property] public List<SiegeProfile> SiegeProfiles { get; set; } = [];

	internal SiegeProfile Against( DeadlockPracticeTarget target )
	{
		if ( !routes.IsValid() || !routes.RoundLive ) return null;
		var name = target.GetComponent<DeadlockEntity>()?.Classname switch
		{
			"info_super_trooper_spawn" => "Guardian",
			"npc_boss_tier2" => "Walker",
			"npc_barrack_boss" => "Watcher",
			"npc_boss_tier3" => target.PhaseTwo ? "PatronPhase2" : "Patron",
			_ => null
		};
		foreach ( var spec in SiegeProfiles ) if ( spec.Name == name ) return spec;
		return null;
	}

	internal float SiegeDamage( DeadlockPracticeTarget target )
	{
		var multiplier = routes.IsValid() && routes.RoundLive ? routes.SiegeMultiplier * RiftDamage : 1;
		if ( Against( target ) is not { } spec ) return ShrineDps * multiplier;
		float damage = spec.EndTime <= 0 || spec.EndDamage <= 0
			? spec.Damage
			: MathX.Lerp( spec.Damage, spec.EndDamage, Math.Clamp( routes.RoundSeconds / spec.EndTime, 0, 1 ) );
		// m_flDamageResist on the m_VS block is the victim's resist to this attacker.
		return Math.Max( damage * (1 - Math.Clamp( spec.Resistance, 0, 99 ) * .01f), 1 ) * multiplier;
	}

	// A siege is a rate, not one bill per schedule entry: the brain enters ShrineSiege again every time
	// it reselects, so the damage is charged for the time since this trooper last dealt it, and a hitch
	// banks no more than a quarter second of it.
	private float siegePaid;
	internal float SiegeStep( float now )
	{
		float step = Math.Clamp( now - siegePaid, 0, .25f );
		siegePaid = now;
		return step;
	}

	internal bool CanSiege( DeadlockLaneRoutes.Approach path ) => routes.IsValid() && path != null &&
		(routes.RoundLive ? routes.CanAttackFrom( this, path, WorldPosition ) : routes.FindShrine( this ) == path) &&
		SeesShrine( path.Target, EyePosition );

	internal DeadlockLaneRoutes.Approach RoundTarget => routes.IsValid() && routes.RoundLive ? routes.RoundGoal( this ) : null;

	internal bool HasFiringPosition( Vector3 position ) =>
		LaneTeam != 0 && routes.IsValid() &&
		(routes.RoundLive ? RoundTarget : routes.FindShrineAt( this, position )) is { } path &&
		(!routes.RoundLive || routes.CanAttackFrom( this, path, position )) &&
		SeesShrine( path.Target, position + (EyePosition - WorldPosition) );

	private bool SeesShrine( DeadlockPracticeTarget target, Vector3 eye )
	{
		// Movement-only barriers enclose the pedestal. Test the visible body
		// above it, including the crown when the lower half is obscured.
		// A shrine whose body or model the loader could not build is never in sight, so the trooper keeps
		// marching; reading through the missing model here threw on every planning step of every lane.
		if ( !target.IsValid() || !target.Body.IsValid() || target.Body.Model is not { } model ) return false;
		var bounds = model.Bounds;
		bool Clear( Vector3 point )
		{
			var ray = Scene.Trace.Ray( eye, target.Body.WorldTransform.PointToWorld( point ) )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target.GameObject )
				.WithoutTags( "trigger", "npcclip", "playerclip" ).Run();
			return !ray.Hit && !ray.StartedSolid;
		}
		return Clear( bounds.Center ) || Clear( bounds.Center + Vector3.Up * bounds.Size.z * .4f );
	}

	private BaseSchedule ApproachShrine( DeadlockLaneRoutes.Approach path )
	{
		var siege = GetSchedule<ShrineSiege>();
		siege.Approach = path;
		if ( routes.RoundLive && path.Points.Count == 1 )
		{
			if ( CanSiege( path ) ) return siege;
			var target = path.Target;
			var goal = target.ShieldActive && target.Shield.Model is { } shield
				? target.Shield.WorldTransform.PointToWorld( shield.PhysicsBounds.Center )
				: target.WorldPosition;
			return March( goal, 16, Movement.WalkSpeed, true );
		}
		if ( SeesShrine( path.Target, EyePosition ) ) return siege;

		// Reconsider cover after a short step. A distant opening can disappear
		// before we reach it, or the original position can become usable again.
		var next = WorldPosition;
		float best = float.MaxValue;
		foreach ( var p in path.Points )
		{
			var at = routes.WorldTransform.PointToWorld( p );
			float distance = at.DistanceSquared( WorldPosition );
			if ( distance >= best || distance < 24 * 24 || !SeesShrine( path.Target, at + (EyePosition - WorldPosition) ) ) continue;
			best = distance;
			next = at;
		}
		if ( best < float.MaxValue )
		{
			var delta = next - WorldPosition;
			if ( delta.Length > 100 ) next = WorldPosition + delta.Normal * 100;
			return March( next, 8, Movement.WalkSpeed, true );
		}
		// A fully blocked horizon gets a short watch interval. The task still
		// requires a fresh unobstructed trace before applying any damage.
		return siege;
	}
}

internal sealed class ShrineSiege : BaseSchedule
{
	public DeadlockLaneRoutes.Approach Approach { get; set; }
	protected override void OnStart() => AddTask( new ShrinePulse( Approach ) );
}

internal sealed class ShrinePulse( DeadlockLaneRoutes.Approach path ) : BaseTask
{
	private float elapsed;

	protected override void OnStart()
	{
		if ( path.Target.IsValid() ) Npc.Animation.SetLookTarget( path.Target.GameObject );
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || !path.Target.IsValid() ) return TaskResult.Failed;
		elapsed += Time.Delta;
		if ( elapsed < .2f ) return TaskResult.Running;
		if ( !unit.CanSiege( path ) ) return TaskResult.Success;
		elapsed = 0;
		((Component.IDamageable)path.Target).OnDamage( new DamageInfo
		{
			Attacker = unit.GameObject, Damage = unit.SiegeDamage( path.Target ) * unit.SiegeStep( Time.Now ),
			Position = path.Target.WorldPosition
		} );
		return TaskResult.Running;
	}
}

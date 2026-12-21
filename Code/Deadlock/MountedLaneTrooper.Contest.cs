using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System;

namespace Deadlock;

public sealed partial class MountedLaneTrooper
{
	[Property] public float LaneRange { get; set; }
	[Property] public float LaneDps { get; set; }
	[Property] public float LaneInterval { get; set; }
	private float nextPulse;
	public int LanePulses { get; private set; }

	private bool Opponent( MountedLaneTrooper other ) =>
		LaneTeam is 2 or 3 && other.IsValid() && other.LaneTeam == 5 - LaneTeam && other.routes == routes;

	private bool ClearContact( MountedLaneTrooper other )
	{
		if ( !Opponent( other ) || !other.Active || other.Health <= 0 || !routes.IsValid() || !routes.Active ||
			EyePosition.DistanceSquared( other.EyePosition ) > LaneRange * LaneRange ||
			GetDisposition( other.GameObject ) != Disposition.Hostile || DeadlockHero.HiddenFrom( other.GameObject, GameObject ) ) return false;
		var sight = Scene.Trace.Ray( EyePosition, other.EyePosition ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( other.GameObject ).WithoutTags( "trigger", "playerclip", "npcclip" ).Run();
		return !sight.Hit && !sight.StartedSolid;
	}

	internal MountedLaneTrooper LaneOpponent()
	{
		if ( LaneTeam == 0 || LaneInterval <= 0 || Health <= 0 || !Senses.IsValid() ) return null;
		MountedLaneTrooper best = null;
		float nearest = LaneRange * LaneRange;
		foreach ( var seen in Senses.VisibleHostiles )
		{
			if ( !seen.IsValid() || seen.GetComponentInParent<MountedLaneTrooper>() is not { } other ) continue;
			float distance = EyePosition.DistanceSquared( other.EyePosition );
			if ( distance > nearest || !ClearContact( other ) ) continue;
			nearest = distance;
			best = other;
		}
		return best;
	}

	internal void Pulse( MountedLaneTrooper other )
	{
		if ( !Networking.IsHost || Health <= 0 || Time.Now < nextPulse || !CanFire || !ClearContact( other ) ) return;
		nextPulse = Time.Now + LaneInterval;
		LanePulses++;
		NoteCombat();
		var end = other.EyePosition;
		GetComponent<MountedTrooperAnimator>()?.ShowContact( EyePosition, end, LaneTeam );
		// m_VSTrooper carries the victim's resist to this fire: 35 DPS against 42.5 is 20.1.
		((Component.IDamageable)other).OnDamage( new DamageInfo
		{
			Attacker = GameObject, Position = end,
			Damage = LaneDps * LaneInterval * OutgoingDamage * (1 - Math.Clamp( TrooperResist, -100, 100 ) * .01f)
		} );
	}

	private static readonly Dictionary<string, float> trooperResists = [];

	// The matchup block's own resist for trooper targets, read once per kind.
	private float TrooperResist => KindResist( UnitEntry );

	private static float KindResist( string entry )
	{
		if ( trooperResists.TryGetValue( entry, out var cached ) ) return cached;
		float resist = 0;
		if ( DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( entry )?.GetSubCollection( "m_VSTrooper" )
			?.GetFloatProperty( "m_flDamageResist", 0 ) is { } value && value is > -100 and < 100 )
			resist = value;
		trooperResists[entry] = resist;
		return resist;
	}
}

internal sealed class LaneVolley : BaseSchedule
{
	public MountedLaneTrooper Target { get; set; }
	protected override void OnStart() => AddTask( new LanePulse( Target ) );
}

internal sealed class LanePulse( MountedLaneTrooper target ) : BaseTask
{
	private float elapsed;

	protected override void OnStart()
	{
		if ( target.IsValid() ) Npc.Animation.SetLookTarget( target.GameObject );
	}

	protected override TaskResult OnUpdate()
	{
		if ( !Networking.IsHost || Npc is not MountedLaneTrooper unit || !target.IsValid() || !target.Active || target.Health <= 0 )
			return TaskResult.Failed;
		elapsed += Time.Delta;
		if ( elapsed < .12f ) return TaskResult.Running;
		unit.Pulse( target );
		return TaskResult.Success;
	}
}

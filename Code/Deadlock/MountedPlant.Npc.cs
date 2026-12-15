using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using System;

namespace Deadlock;

/// <summary>Host-side camp defender. Menu spawns use their own position as the leash origin.</summary>
[Hide]
public sealed partial class MountedPlantNpc : BaseNpc
{
	private const string Swipe = "camp_swipe";
	[Property] public DeadlockNeutralProfile Profile { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public int CampBounty { get; internal set; }
	[Sync( SyncFlags.FromHost )] public string CampTier { get; private set; }

	internal static string TierFor( string key ) =>
		key?.EndsWith( "_strong", StringComparison.Ordinal ) == true ? "neutral_strong" :
		key?.EndsWith( "_weak", StringComparison.Ordinal ) == true ? "neutral_weak" : "neutral_normal";

	[Property] public DeadlockAnimator Animator { get; set; }
	[Property] public bool FoldsAtRest { get; set; }
	public override string Faction => "camp_wildlife";

	private Vector3 home, origin;
	private GameObject center, target;
	private DeadlockEncounters encounters;
	private float nextScan, nextStrike, gestureUntil, engagedAt, lastMove, speed, nextCast, nextSight;
	private bool returning;
	private int side = 1;

	internal void Configure( DeadlockNeutralProfile profile, GameObject anchor, DeadlockEncounters owner )
	{
		Profile = profile;
		center = anchor;
		encounters = owner;
		if ( owner.IsValid() ) CampTier = TierFor( profile.Key );
		Health = MaxHealth = profile.Health;
		FoldsAtRest = profile.Sleep;
		if ( GetComponent<SensesLayer>( true ) is { } sensor ) sensor.SightRange = profile.Sight;
		if ( Renderer.IsValid() && !string.IsNullOrEmpty( profile.Skin ) )
			Renderer.MaterialGroup = profile.Skin;
	}

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Friendly );
		SetRelationship( Factions.Enemy, Disposition.Hostile );
		SetRelationship( Factions.Monster, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		base.OnStart();
		home = WorldPosition;
		origin = center.IsValid() ? center.WorldPosition : home;
		lastMove = Time.Now;
		// Some models list an unshipped PVE graph or a display-only idle graph first.
		if ( Renderer.IsValid() && Renderer.Model is { } model )
		{
			if ( Animator.IsValid() && model.TryGetData<DeadlockAnimGraphs>( out var graphs )
				&& graphs?.Graphs?.FirstOrDefault( x => x.Identifier == "Neutrals" ) is { } camp )
				Animator.Graph = DeadlockAnimationGraph.Find( camp.Graph );

			// Recalculate from unscaled bounds so a save and restore doesn't apply the scale twice.
			EyeHeight = System.Math.Clamp( model.Bounds.Size.z * WorldScale.z * 0.75f, 8f, 180f );
		}
		Animation.Triggered += OnGesture;
	}

	protected override void OnDestroy()
	{
		ClearSignal();
		if ( Animation.IsValid() )
			Animation.Triggered -= OnGesture;
		base.OnDestroy();
	}

	private void OnGesture( string name )
	{
		if ( name == Swipe )
			gestureUntil = Time.Now + 0.12f;
	}

	// Drive the graph from the engine's replicated look state and one-shot triggers on each peer.
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid ) return;
		if ( Networking.IsHost )
		{
			if ( Health >= 1 && Senses.IsValid() && Senses.Enabled )
				Advance( Math.Clamp( Time.Now - lastMove, 0, .1f ) );
			else if ( casting || impacts.Count > 0 || signal.IsValid() )
				CancelCast();
			lastMove = Time.Now;
		}
		if ( signal.IsValid() && Time.Now >= clearAt ) ClearSignal();
		if ( !IsValid || !Animator.IsValid() || !Animation.IsValid() )
			return;

		Animator.SetBool( "shielded", FoldsAtRest && Animator.NeutralCanDeploy && !Animation.IsLooking );
		var action = Animator.NeutralUsesShoot ? "action_shoot" : "action_melee";
		Animator.SetId( "base_action", Time.Now < gestureUntil ? action : "" );
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		var attacker = damage.Instigator;
		if ( !Networking.IsHost || !attacker.IsValid() || attacker.GetComponent<MountedPlantNpc>().IsValid() ) return;
		Provoke( attacker );
		if ( encounters.IsValid() && center.IsValid() ) encounters.AlertCamp( center, attacker );
	}

	internal void Provoke( GameObject attacker ) => SetRelationship( attacker, Disposition.Hostile, priority: 10 );
	internal GameObject Focus => target;

	protected override void Think()
	{
		if ( !Networking.IsHost || Time.Now < nextScan || !Senses.IsValid() || !Senses.Enabled ) return;
		nextScan = Time.Now + .1f;
		var hostile = Senses.FindNearestVisible( Disposition.Hostile );
		if ( DeadlockVents.HiddenFrom( hostile, GameObject ) )
			hostile = Senses.VisibleHostiles.Where( x => Alive( x ) && !DeadlockVents.HiddenFrom( x, GameObject ) )
				.MinBy( x => x.WorldPosition.DistanceSquared( WorldPosition ) );
		if ( !Alive( hostile ) || hostile.WorldPosition.Distance( origin ) > Profile.Sight + Profile.Tether )
			hostile = null;
		// Standalone practice controllers aren't registered with Sandbox player senses.
		var nearest = hostile.IsValid() ? hostile.WorldPosition.DistanceSquared( WorldPosition ) : Profile.Sight * Profile.Sight;
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
		{
			var distance = hero.WorldPosition.DistanceSquared( WorldPosition );
			if ( distance >= nearest || !Alive( hero.GameObject ) ||
				hero.WorldPosition.Distance( origin ) > Profile.Sight + Profile.Tether || !Visible( hero.GameObject ) ) continue;
			nearest = distance;
			hostile = hero.GameObject;
		}
		if ( hostile != target || (target is not null && !target.IsValid()) )
		{
			returning = !hostile.IsValid();
			CancelCast();
			target = hostile;
			if ( target.IsValid() )
			{
				returning = false;
				engagedAt = Time.Now;
				nextStrike = Math.Max( nextStrike, Time.Now + (FoldsAtRest && Animator.IsValid() && Animator.NeutralCanDeploy && !Animation.IsLooking ? 1.35f : .25f) );
			}
		}
		var focus = target.IsValid() ? target : Senses.FindNearestVisible( Disposition.Friendly );
		if ( focus.IsValid() ) Animation.SetLookTarget( focus );
		else Animation.ClearLookTarget();
	}

	private bool Alive( GameObject go ) => go.IsValid() && go.Active &&
		(go.GetComponent<BaseNpc>() is { Active: true, Health: >= 1 } || go.GetComponent<PlayerController>() is { Active: true } ||
		 go.GetComponent<DeadlockHero>() is { Active: true, Health: > 0 }) &&
		GetDisposition( go ) == Disposition.Hostile;

	private void Advance( float dt )
	{
		if ( dt <= 0 ) return;
		if ( !Alive( target ) )
		{
			CancelCast();
			if ( returning ) Move( home - WorldPosition, Profile.ReturnSpeed, dt, true );
			return;
		}

		var delta = target.WorldPosition - WorldPosition;
		var flat = delta.WithZ( 0 );
		if ( flat.Length > .01f ) Turn( flat, dt );
		bool facing = Vector3.Dot( flat.Normal, WorldRotation.Forward ) > .65f;
		// Sense at 10 Hz while moving. Always trace again during windup, delivery and impact.
		if ( (casting || impacts.Count != 0 || Time.Now >= nextStrike || Time.Now >= nextSight) && !Visible( target ) )
		{
			CancelCast();
			return;
		}
		if ( Time.Now >= nextSight ) nextSight = Time.Now + .1f;
		UpdateCast( delta.Length, facing );
		if ( !IsValid || !Alive( target ) || casting ) return;

		// Ranged units hold still initially, then alternate lateral steps. Melee-only
		// defenders close to striking distance instead of stopping at ranged spacing.
		if ( !Profile.OnlyMelee && Time.Now - engagedAt < Profile.HoldTime ) return;
		var stop = Profile.OnlyMelee ? Profile.Reach * .8f : Profile.Preferred;
		if ( flat.Length > stop + 4 )
			Move( flat.Normal * (flat.Length - stop), Profile.Speed, dt, false );
		else if ( !Profile.OnlyMelee && Profile.StrafeSpeed > 0 && (Profile.NoMelee || flat.Length > Profile.Reach) )
		{
			var phase = (int)((Time.Now - engagedAt - Profile.HoldTime) / Math.Max( .25f, Profile.StrafeTime ));
			var lateral = Vector3.Cross( flat.Normal, Vector3.Up ) * (phase % 2 == 0 ? side : -side);
			if ( !Move( lateral * 64, Profile.StrafeSpeed, dt, false ) ) side = -side;
		}
		else speed = 0;
	}

	private void Turn( Vector3 delta, float dt )
	{
		float yaw = WorldRotation.Angles().yaw;
		float gap = (Rotation.LookAt( delta.Normal ).Angles().yaw - yaw + 540) % 360 - 180;
		float step = Math.Max( 1, Profile.TurnRate ) * dt;
		WorldRotation = Rotation.FromYaw( yaw + Math.Clamp( gap, -step, step ) );
	}

	private bool Move( Vector3 delta, float pace, float dt, bool reset )
	{
		delta = delta.WithZ( 0 );
		if ( delta.Length <= 2 )
		{
			speed = 0;
			if ( reset ) returning = false;
			return true;
		}
		if ( reset ) Turn( delta, dt );
		speed = Math.Min( pace, speed + Math.Max( 1, Profile.Acceleration ) * dt );
		var to = WorldPosition + delta.Normal * Math.Min( speed * dt, delta.Length );
		if ( !reset && (to - origin).WithZ( 0 ).Length > Profile.Tether ) return false;
		return GroundMarchTask.TryStep( this, to );
	}

	protected override GameObject CreateRagdoll() => null;
}

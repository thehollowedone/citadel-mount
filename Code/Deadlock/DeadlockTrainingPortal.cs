using System;
using System.Threading.Tasks;

namespace Deadlock;

/// <summary>Use inside the training booth to follow the map's paired landmark.</summary>
[Hide]
public sealed partial class DeadlockTrainingPortal : Component, Component.IPressable
{
	[Property] public ModelCollider Volume { get; set; }
	[Property] public GameObject Arrival { get; set; }
	[Property] public bool ToTraining { get; set; }
	private readonly List<Collider> contacts = [];

	internal bool ContainsPlayer( Component pawn )
	{
		if ( !Active || Scene.IsEditor || Application.IsDedicatedServer || !Networking.IsHost ||
			(Networking.IsActive && Connection.All.Count > 1) || !pawn.IsValid() || !pawn.Active ||
			pawn.Scene != Scene || pawn.IsProxy || pawn.GetComponentInParent<DeadlockMap>().IsValid() ||
			!Volume.IsValid() || !Volume.Active || !Volume.IsTrigger ) return false;
		if ( pawn is DeadlockHero hero ) return hero.TouchesVolume( Volume );
		if ( pawn is not PlayerController player || !player.Body.IsValid() || !player.Body.MotionEnabled ||
			player.IsClimbing || player.Body.Tags.Has( "noclip" ) ) return false;
		contacts.Clear();
		Volume.GetTouching( contacts );
		foreach ( var shape in contacts )
			if ( shape.IsValid() && !shape.IsTrigger && shape.GetComponentInParent<PlayerController>() == player ) return true;
		return false;
	}

	private static Component Player( Component source )
	{
		if ( !source.IsValid() ) return null;
		return (Component)source.GetComponentInParent<PlayerController>() ?? source.GetComponentInParent<DeadlockHero>();
	}

	public Task<bool> TryTravel( Component pawn )
	{
		var map = GetComponentInParent<DeadlockMap>();
		return map.IsValid() && ContainsPlayer( pawn ) ? map.Travel( this, pawn ) : Task.FromResult( false );
	}

	private string ActionLabel => ToTraining ? "Enter training" : "Return to Hideout";
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		DeadlockHud.Tooltip( this, e, new IPressable.Tooltip( ActionLabel, "door_front", null ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, ActionLabel );

	bool IPressable.CanPress( IPressable.Event e ) => GetComponentInParent<DeadlockMap>().IsValid() && ContainsPlayer( Player( e.Source ) );

	bool IPressable.Press( IPressable.Event e )
	{
		var request = TryTravel( Player( e.Source ) );
		return !request.IsCompleted || request.IsCompletedSuccessfully && request.Result;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Networking.IsHost || !Input.Pressed( "Use" ) ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( ContainsPlayer( player ) ) { _ = TryTravel( player ); return; }
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( ContainsPlayer( hero ) ) { _ = TryTravel( hero ); return; }
	}
}

public partial class DeadlockMap
{
	private bool travelling;

	internal async Task<bool> Travel( DeadlockTrainingPortal portal, Component pawn )
	{
		var source = portal.ToTraining ? "dl_hideout" : "new_player_basics";
		var target = portal.ToTraining ? "new_player_basics" : "dl_hideout";
		int revision = _revision;
		bool Current() => this.IsValid() && Active && revision == _revision && _loadedMap == source &&
			MapName == source && portal.IsValid() && portal.Active && pawn.IsValid() && pawn.Active;
		if ( travelling || _loading is { IsCompleted: false } || !Current() ) return false;
		travelling = true;
		GameObject staging = null;
		try
		{
			// Leave the input callback before replacing a map, even when its scene is cached.
			await Task.Delay( 1 );
			if ( !Current() || !portal.ContainsPlayer( pawn ) ) return false;
			if ( PrepareResources is { } prepare ) await prepare( target, Current );
			if ( !Current() || !portal.ContainsPlayer( pawn ) ) return false;
			var file = await SceneFile.LoadAsync( $"mount://deadlock/maps/{target}.scene" );
			if ( file?.GameObjects is null || !Current() || !portal.ContainsPlayer( pawn ) ) return false;

			using var scope = Scene.Push();
			staging = new GameObject( false, "Training transition" ) { WorldTransform = WorldTransform };
			staging.Flags |= GameObjectFlags.NotSaved;
			CreateContents( file, staging );
			var exit = staging.GetComponentsInChildren<DeadlockTrainingPortal>( true ).SingleOrDefault();
			if ( !exit.IsValid() || exit.ToTraining == portal.ToTraining || !exit.Arrival.IsValid() ||
				!exit.Volume.IsValid() || !exit.Volume.IsTrigger || !Current() || !portal.ContainsPlayer( pawn ) ) return false;

			// Transfer ownership of an automatically spawned traveller across the map swap.
			bool owned = loadedRoots.Remove( pawn.GameObject );
			UnloadMap();
			if ( owned ) loadedRoots.Add( pawn.GameObject );
			MapName = _loadedMap = target;
			staging.SetParent( GameObject, true );
			loadedRoots.Add( staging );
			staging.Enabled = true;
			staging = null;
			pawn.WorldPosition = exit.Arrival.WorldPosition;
			pawn.GameObject.Transform.ClearInterpolation();
			var facing = new Angles( 0, exit.Arrival.WorldRotation.Yaw(), 0 );
			if ( pawn is PlayerController player )
			{
				player.Body.Velocity = Vector3.Zero;
				player.EyeAngles = facing;
			}
			else if ( pawn is DeadlockHero hero )
			{
				hero.EnterPracticeMap( facing );
			}
			return true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Training transition to {target} failed: {e.Message}" );
			return false;
		}
		finally
		{
			if ( staging.IsValid() ) staging.DestroyImmediate();
			travelling = false;
		}
	}
}

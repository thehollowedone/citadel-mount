namespace Deadlock;

// The relay has no incoming trigger, the gate has no physics mesh and the doorman is not mounted, so Use at
// the gate is the only way in: it starts the ride the two clips belong to, and the map's exit brushes end it.
[Hide]
public sealed partial class DeadlockHotelDoor : Component
{
	[Property] public SkinnedModelRenderer Skin { get; set; }
	[Property] public string Closed { get; set; }
	[Property] public string Open { get; set; }
	[Property] public float Delay { get; set; }
	private float remaining;
	private bool pending;

	protected override void OnStart()
	{
		if ( !Scene.IsEditor && Skin.IsValid() ) Play( Closed );
	}

	private void Play( string name )
	{
		Skin.UseAnimGraph = false;
		Skin.Sequence.Name = name;
		Skin.Sequence.Looping = false;
		Skin.Sequence.TimeNormalized = 0;
	}

	[Property] public GameObject StartMarker { get; set; }
	[Property] public ModelCollider Success { get; set; }
	[Property] public List<ModelCollider> Failures { get; set; } = new();
	public event System.Action<GameObject, bool> Exited;
	public Component Visitor { get; private set; }
	private readonly List<Collider> touching = new();
	private Vector3 origin;
	private Angles facing;

	private bool CanTravel( Component pawn ) =>
		Networking.IsHost && pawn.IsValid() && pawn.Active && pawn.Scene == Scene && !pawn.IsProxy &&
		(pawn switch
		{
			DeadlockHero h => !h.KnockedOut && h.Controller.IsValid() && h.Controller.Active,
			PlayerController p => p.Body.IsValid() && p.Body.MotionEnabled && !p.IsClimbing && !p.Body.Tags.Has( "noclip" ),
			_ => false
		});

	// The ride: the visitor is put at the victim start, and walking into one of the map's exit brushes ends
	// it at that brush's verdict. A pawn the scene cannot travel returns null instead of starting one.
	public bool TryEnter( Component pawn )
	{
		if ( !Active || Scene.IsEditor || Visitor.IsValid() || !CanTravel( pawn ) ||
			!StartMarker.IsValid() || !StartMarker.Enabled || !Available( Success ) ||
			Failures.Count == 0 || !Failures.All( Available ) || !Skin.IsValid() ) return false;
		Visitor = pawn;
		origin = pawn.WorldPosition;
		facing = pawn is PlayerController p ? p.EyeAngles : ((DeadlockHero)pawn).EyeAngles;
		Move( StartMarker.WorldPosition, StartMarker.WorldRotation.Angles() );
		StartSequence();
		return true;
	}

	private void Move( Vector3 position, Angles angles )
	{
		Visitor.WorldPosition = position;
		Visitor.GameObject.Transform.ClearInterpolation();
		if ( Visitor is PlayerController player )
		{
			player.EyeAngles = angles;
			player.Body.Velocity = Vector3.Zero;
		}
		else if ( Visitor is DeadlockHero hero )
		{
			hero.EyeAngles = angles;
			hero.Controller.Velocity = Vector3.Zero;
		}
	}

	private static bool Available( ModelCollider brush ) => brush.IsValid() && brush.Active && brush.IsTrigger;

	private bool Touches( ModelCollider brush )
	{
		if ( Visitor is DeadlockHero hero ) return hero.TouchesVolume( brush );
		touching.Clear();
		brush.GetTouching( touching );
		foreach ( var shape in touching )
			if ( shape.IsValid() && !shape.IsTrigger && shape.GetComponentInParent<PlayerController>() == Visitor ) return true;
		return false;
	}

	private void Finish( bool? success )
	{
		var pawn = Visitor;
		if ( CanTravel( pawn ) ) Move( origin, facing );
		Visitor = null;
		touching.Clear();
		if ( success.HasValue && pawn.IsValid() ) Exited?.Invoke( pawn.GameObject, success.Value );
	}

	// The gate's reach. A press from further out is meant for whatever else the player is looking at.
	private bool Reaches( Component pawn ) =>
		pawn.IsValid() && pawn.Active && pawn.Scene == Scene && !pawn.IsProxy && Skin.IsValid() &&
		pawn.WorldPosition.Distance( WorldTransform.PointToWorld( Skin.Model.Bounds.Center ) ) <= 148;

	public bool TryUse( Component source )
	{
		if ( Visitor.IsValid() || !Active || Scene.IsEditor || remaining > 0 || !Reaches( source ) ) return false;
		StartSequence();
		return true;
	}

	private void StartSequence()
	{
		Play( Closed );
		pending = true;
		remaining = Delay;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( Visitor is not null )
		{
			if ( !CanTravel( Visitor ) || !Available( Success ) || !Failures.All( Available ) || !Skin.IsValid() )
			{
				Finish( null );
				return;
			}
			if ( Touches( Success ) ) { Finish( true ); return; }
			foreach ( var brush in Failures )
				if ( Touches( brush ) ) { Finish( false ); return; }
		}
		if ( !Skin.IsValid() ) return;
		if ( !Application.IsDedicatedServer && Input.Pressed( "Use" ) )
		{
			// A ride ends at an exit brush the visitor has to walk into; a press while visiting lets them out.
			if ( Visitor.IsValid() ) { Finish( null ); return; }
			if ( remaining <= 0 )
			{
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
					if ( Reaches( player ) && (TryEnter( player ) || TryUse( player )) ) return;
				foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
					if ( Reaches( hero ) && (TryEnter( hero ) || TryUse( hero )) ) return;
			}
		}
		if ( remaining > 0 )
		{
			remaining -= Time.Delta;
			if ( pending && remaining <= 0 )
			{
				pending = false;
				Play( Open );
				remaining = Skin.Sequence.Duration;
			}
		}
	}

	protected override void OnDisabled()
	{
		Finish( null );
		pending = false;
		remaining = 0;
	}
}

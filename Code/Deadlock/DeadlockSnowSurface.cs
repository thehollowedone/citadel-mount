namespace Deadlock;

/// <summary>Local powder and tracks on exposed Midtown ground and in the Hideout snow brush.</summary>
[Hide]
public sealed partial class DeadlockSnowSurface : Component
{
	[Property] public Collider Volume { get; set; }
	[Property] public bool Outdoor { get; set; }
	[Property] public string Effect { get; set; }
	[Property] public DeadlockMapAudioSource Step { get; set; }

	private readonly List<Collider> contacts = [];
	private readonly Dictionary<GameObject, Trail> trails = [];
	private readonly List<GameObject> departed = [];

	private sealed class Trail
	{
		public GameObject Origin;
		public SkinnedModelRenderer Renderer;
		public DeadlockMapAudioSource Step;
		public SoundHandle Voice;
		public bool Seen;
		private float distance, next;

		public void Follow( Vector3 feet, SkinnedModelRenderer renderer )
		{
			Seen = true;
			if ( Renderer != renderer )
			{
				if ( Renderer.IsValid() ) Renderer.OnFootstepEvent -= Footstep;
				Renderer = renderer;
				if ( Renderer.IsValid() ) Renderer.OnFootstepEvent += Footstep;
				distance = 0;
			}

			var delta = (feet - Origin.WorldPosition).WithZ( 0 ).Length;
			Origin.WorldPosition = feet;
			// Standalone controllers and manually driven hero graphs may have no native foot events.
			if ( Renderer.IsValid() || delta <= 0 ) return;
			distance += delta;
			if ( distance < 54 ) return;
			distance %= 54;
			Crunch();
		}

		private void Footstep( SceneModel.FootstepEvent e )
		{
			if ( e.Volume > 0 ) Crunch();
		}

		private void Crunch()
		{
			if ( !Origin.IsValid() || Step == null || Time.Now < next ) return;
			next = Time.Now + .1f;
			Voice?.Stop( .04f );
			Voice = DeadlockMapAudio.PlayAt( Step, Origin, Origin.WorldPosition );
			if ( Voice is not null ) Voice.DistanceAttenuation = true;
		}

		public void Clear()
		{
			if ( Renderer.IsValid() ) Renderer.OnFootstepEvent -= Footstep;
			Voice?.Stop( .05f );
			if ( Origin.IsValid() ) Origin.Destroy();
		}
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		UpdatePowder();
		foreach ( var trail in trails.Values ) trail.Seen = false;
		contacts.Clear();
		if ( Outdoor && Step != null )
		{
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
				if ( pc.Active && pc.IsOnGround && pc.Body.IsValid() && !pc.Body.Tags.Has( "noclip" ) && OnPowder( pc.WorldPosition ) )
					Follow( pc.GameObject, pc.Renderer is { Active: true, Model: { IsValid: true, IsError: false } } ? pc.Renderer : null );
		}
		if ( Volume.IsValid() && Volume.Active && Volume.IsTrigger ) Volume.GetTouching( contacts );
		foreach ( var collider in contacts )
		{
			if ( !collider.IsValid() || collider.IsTrigger ) continue;
			if ( collider.GetComponentInParent<PlayerController>() is { Active: true, IsOnGround: true } pc &&
				pc.Body.IsValid() && !pc.Body.Tags.Has( "noclip" ) )
				Follow( pc.GameObject, pc.Renderer is { Active: true, Model: { IsValid: true, IsError: false } }
					? pc.Renderer : null );
		}
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active && hero.Controller.IsValid() && hero.Controller.IsOnGround &&
				(Outdoor ? Step != null && OnPowder( hero.WorldPosition ) : hero.TouchesVolume( Volume )) ) Follow( hero.GameObject, null );
		departed.Clear();
		foreach ( var (pawn, trail) in trails )
			if ( !trail.Seen ) departed.Add( pawn );
		foreach ( var pawn in departed )
			if ( trails.Remove( pawn, out var trail ) ) trail.Clear();
	}

	private void Follow( GameObject pawn, SkinnedModelRenderer renderer )
	{
		var feet = pawn.WorldPosition;
		if ( trails.TryGetValue( pawn, out var trail ) )
		{
			if ( trail.Seen ) return;
			if ( !trail.Origin.IsValid() || trail.Origin.WorldPosition.DistanceSquared( feet ) > 128 * 128 )
			{
				// Never feed a teleport into the emitter's speed calculation.
				trail.Clear();
				trail = null;
			}
		}
		if ( trail == null )
		{
			var origin = new GameObject( false, "Snow underfoot" ) { WorldPosition = feet };
			if ( DeadlockParticleSystem.Load( Effect ) is { } particle )
			{
				var spray = origin.Components.Create<DeadlockParticleEffect>();
				spray.Particle = particle;
				spray.Loop = true;
			}
			origin.Enabled = true;
			trails[pawn] = trail = new Trail { Origin = origin, Step = Step };
		}
		trail.Follow( feet, renderer );
	}

	protected override void OnDisabled()
	{
		ReleasePowder();
		foreach ( var trail in trails.Values ) trail.Clear();
		trails.Clear();
		departed.Clear();
		contacts.Clear();
	}
}

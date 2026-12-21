using System;
using Deadlock.Animation;
using Deadlock.Animation.ModelAnimation;
using GraphRuntime = Deadlock.Animation.ModelAnimation2.AnimationGraph;
using SoundEvent = Deadlock.Animation.SoundEvent;

namespace Deadlock;

/// <summary>
/// Animates a mounted Deadlock model with its AnimGraph 2 graph, the way the game does: a port of
/// ValveResourceFormat's AnimGraph 2 runtime (itself Esoterica's) runs the graph each frame and its pose goes onto the
/// renderer's bones. Set the graph's parameters (speeds, states, actions) to drive it.
/// </summary>
/// <remarks>
/// The graph animates the bones of its skeleton; the model's other bones (twist and helper bones) keep their bind pose
/// under their parents. The clips' sound, particle and body group events play from here, their root motion moves
/// <see cref="RootMotionTarget"/> when <see cref="ApplyRootMotion"/> is set, and every other sampled event is left in
/// <see cref="SampledEvents"/>.
/// </remarks>
[Title( "Deadlock Animator" ), Category( "Deadlock" ), Icon( "directions_run" )]
public sealed partial class DeadlockAnimator : Component, Component.ExecuteInEditor
{
	/// <summary>The renderer animated. Its own animation graph is turned off while this plays.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	[Property, Hide] public DeadlockPracticeTarget Patron { get; set; }
	[Property, Hide] public DeadlockPracticeTarget Walker { get; set; }
	private bool walkerShielded;
	private bool corePhase;
	private float transitionDuration, transitionRemaining;

	/// <summary>The graph played. Unset, the model's own graph is (the first of its <see cref="DeadlockAnimGraphs"/>).</summary>
	[Property] public DeadlockAnimationGraph Graph { get; set; }

	/// <summary>
	/// Whether the graph steps by itself every frame. Something that sets its parameters each frame (like
	/// <see cref="DeadlockHero"/>) turns this off and calls <see cref="Step"/> after setting them.
	/// </summary>
	[Property] public bool UpdateAutomatically { get; set; } = true;

	/// <summary>Whether it animates in the editor's scene view too, not only in play mode.</summary>
	[Property] public bool PlayInEditor { get; set; } = true;

	[Property, Range( 0, 4 )] public float TimeScale { get; set; } = 1f;

	/// <summary>
	/// How the graph's root moved during the last step, in the model's space: the turning and movement the clips
	/// played (turns in place, mantles) carry.
	/// </summary>
	public Transform RootMotion { get; private set; } = global::Transform.Zero;

	/// <summary>
	/// Whether <see cref="RootMotion"/> moves <see cref="RootMotionTarget"/>. Off for a model whose movement code
	/// already moves the character, since both would apply it.
	/// </summary>
	[Property] public bool ApplyRootMotion { get; set; }

	/// <summary>
	/// The object root motion moves: the character's root, with the body a child of it. Unset, this component's own
	/// GameObject.
	/// </summary>
	[Property] public GameObject RootMotionTarget { get; set; }

	/// <summary>Whether the graph's sound events play. Turn off where gameplay plays the same sounds.</summary>
	[Property] public bool PlaySoundEvents { get; set; } = true;

	/// <summary>Whether the graph's particle events play. Turn off where gameplay plays the same effects.</summary>
	[Property] public bool PlayParticleEvents { get; set; } = true;

	/// <summary>
	/// The events the last step sampled, from this graph and the ones it references, valid until the next step: sync
	/// points (<see cref="IDEvent"/>), foot phases, cloth and material attribute changes, and the graph events of
	/// states. Sound, particle and body group events are played by the animator; the rest wait for a reader.
	/// </summary>
	public SampledEventsBuffer SampledEvents => graph?.SampledEvents;

	/// <summary>Whether a graph is loaded and playing.</summary>
	public bool IsPlaying => graph is not null;
	internal bool NeutralUsesShoot { get; private set; }
	internal bool NeutralCanDeploy { get; private set; }

	// One line per model that has no graph to play, not one per animator that finds it missing.
	private static readonly HashSet<string> unbound = new( StringComparer.OrdinalIgnoreCase );

	private GraphRuntime graph;
	private Model boundModel;
	private DeadlockAnimationGraph boundGraph;
	private bool failed;

	// Per model bone: the graph bone that animates it or -1, its parent and its bind pose relative to it.
	private int[] graphBone = [];
	private int[] parentBone = [];
	private Transform[] bindLocal = [];
	private Transform[] modelSpace = [];

	private readonly Dictionary<string, float> floats = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, bool> bools = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, string> ids = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, System.Numerics.Vector4> vectors = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Sets a float parameter, such as <c>forward_speed</c>. Parameters the graph doesn't have are ignored.</summary>
	public void SetFloat( string name, float value )
	{
		floats[name] = value;
		if ( graph is not null && graph.FloatParameters.ContainsKey( name ) )
			graph.FloatParameters[name] = value;
	}

	public void SetBool( string name, bool value )
	{
		bools[name] = value;
		if ( graph is not null && graph.BoolParameters.ContainsKey( name ) )
			graph.BoolParameters[name] = value;
	}

	/// <summary>Sets an ID parameter, such as <c>base_action</c> to <c>ground_jump</c>; empty clears it.</summary>
	public void SetId( string name, string value )
	{
		value ??= string.Empty;
		ids[name] = value;
		if ( graph is not null && graph.IdParameters.ContainsKey( name ) )
			graph.IdParameters[name] = value;
	}

	public void SetVector( string name, Vector3 value )
	{
		var v = new System.Numerics.Vector4( value.x, value.y, value.z, 0f );
		vectors[name] = v;
		if ( graph is not null && graph.VectorParameters.ContainsKey( name ) )
			graph.VectorParameters[name] = v;
	}

	public float GetFloat( string name ) => graph is not null && graph.FloatParameters.TryGetValue( name, out var value ) ? value : floats.GetValueOrDefault( name );

	public string GetId( string name ) => graph is not null && graph.IdParameters.TryGetValue( name, out var value ) ? value : ids.GetValueOrDefault( name ) ?? "";

	/// <summary>The graph's parameter names, once it's loaded.</summary>
	public IReadOnlyList<string> ParameterNames => graph?.ParameterNames ?? [];

	protected override void OnEnabled()
	{
		AnimationLog.Handler ??= message => Log.Warning( message );
	}

	protected override void OnDisabled()
	{
		Release();
	}

	protected override void OnUpdate()
	{
		if ( UpdateAutomatically )
			Step( Time.Delta );
	}

	/// <summary>Advances the graph and poses the renderer's bones.</summary>
	public void Step( float timeStep )
	{
		if ( !Game.IsPlaying && !PlayInEditor )
		{
			Release();
			return;
		}

		var renderer = Renderer;
		if ( !renderer.IsValid() || renderer.Model is not { } model || renderer.SceneModel is not { } sceneModel )
			return;

		// The Endgame graph transitions forward only. Re-enter the original
		// phase when the objective resets in practice or a new match starts.
		if ( Patron.IsValid() && corePhase && !Patron.PhaseTwo ) Release();
		// The Walker graph tests its own Shielded exit event to enter the
		// unshielding branch. The stationary mount has no external exit event.
		bool unshield = Walker.IsValid() && walkerShielded && !Walker.ProtectionVisible;
		if ( unshield ) Release();
		if ( !Bind( model ) )
			return;
		if ( Walker.IsValid() )
		{
			if ( unshield ) graph.Context.TrySetInitialState( "T2 Walkers/Unshielding Transition" );
			walkerShielded = Walker.ProtectionVisible;
			SetBool( "b_Shielded", walkerShielded );
			SetId( "boss_activity", walkerShielded ? "idle_shielded" : "idle" );
		}

		if ( renderer.UseAnimGraph )
			renderer.UseAnimGraph = false;

		var world = renderer.WorldTransform;
		var worldBone = new FrameBone( world.Position, world.UniformScale, ToQuaternion( world.Rotation ) );

		FrameBone[] pose;
		var dt = MathF.Max( 0f, timeStep * TimeScale );

		try
		{
			if ( Patron.IsValid() )
			{
				if ( Patron.PhaseTwo && !corePhase ) transitionRemaining = transitionDuration;
				corePhase = Patron.PhaseTwo;
				SetId( "base_action", !corePhase ? "idle" : transitionRemaining > 0 ? "transition_to_phase_2" : "phase_2_idle" );
				transitionRemaining = MathF.Max( 0, transitionRemaining - dt );
			}
			pose = graph.Update( dt, worldBone );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{GameObject.Name}: animation graph failed: {e.Message}" );
			Release();
			failed = true;
			return;
		}

		RootMotion = ToTransform( graph.RootMotionDelta );

		if ( ApplyRootMotion )
		{
			var target = RootMotionTarget.IsValid() ? RootMotionTarget : GameObject;
			target.WorldTransform = target.WorldTransform.ToWorld( RootMotion );
		}

		DispatchEvents( dt, renderer );

		for ( var i = 0; i < graphBone.Length; i++ )
		{
			var local = graphBone[i] >= 0 && graphBone[i] < pose.Length ? ToTransform( pose[graphBone[i]] ) : bindLocal[i];
			modelSpace[i] = parentBone[i] >= 0 ? modelSpace[parentBone[i]].ToWorld( local ) : local;
			sceneModel.SetBoneOverride( i, modelSpace[i] );
		}
	}

	/// <summary>
	/// Plays the sound, particle and body group events of the step's sample. The rest stay in
	/// <see cref="SampledEvents"/>.
	/// </summary>
	private void DispatchEvents( float dt, SkinnedModelRenderer renderer )
	{
		if ( graph is null )
			return;

		var events = graph.SampledEvents;
		for ( var i = 0; i < events.Count; i++ )
		{
			var sampled = events[i];
			if ( sampled.IsGraphEvent || sampled.IsIgnored || sampled.Weight <= 0f || sampled.AnimEvent is not { } animEvent )
				continue;

			// A duration event sits in the sample for every update it lasts; it plays once, as it starts.
			if ( animEvent.DurationSeconds > 0f && sampled.PercentageThrough * animEvent.DurationSeconds > dt )
				continue;

			switch ( animEvent )
			{
				// Before its base type: a tagged sound names an animation tag, and only the unit's table knows what
				// that plays.
				case TaggedSoundEvent tagged when PlaySoundEvents:
					DeadlockTaggedSounds.Play( tagged, renderer );
					break;
				case SoundEvent sound when PlaySoundEvents:
					PlaySound( sound, renderer );
					break;
				case ParticleEvent particle when PlayParticleEvents:
					PlayParticle( particle, renderer );
					break;
				case BodyGroupEvent bodyGroup:
					renderer.SetDeadlockBodyGroup( bodyGroup.GroupName, bodyGroup.ChoiceName );
					break;
			}
		}
	}

	// A host is a client too, so only server-only events need the check.
	private static bool IsLocal( EventRelevance relevance )
		=> relevance != EventRelevance.ServerOnly || Networking.IsHost;

	// The mount models a character as one entity, so an entity's position and eye position are the renderer's.
	private static global::Transform AttachmentOrBody( SkinnedModelRenderer renderer, string name )
		=> !string.IsNullOrEmpty( name ) && renderer.GetAttachment( name ) is { } point ? point : renderer.WorldTransform;

	private static void PlaySound( SoundEvent sound, SkinnedModelRenderer renderer )
	{
		if ( IsLocal( sound.Relevance ) )
			DeadlockMapAudio.PlayEvent( sound.Name, renderer.GameObject, AttachmentOrBody( renderer, sound.Position == SoundEvent.PositionType.EntityAttachment ? sound.AttachmentName : null ).Position );
	}

	private static void PlayParticle( ParticleEvent particle, SkinnedModelRenderer renderer )
	{
		if ( IsLocal( particle.Relevance ) && DeadlockParticleSystem.Load( particle.ParticleSystem ) is { } system )
			DeadlockAnimationEffect.Play( system, AttachmentOrBody( renderer, particle.AttachmentPoint0 ), particle.DetachFromOwner ? null : renderer.GameObject );
	}

	/// <summary>Loads the graph for a model, and works out which graph bone animates which model bone.</summary>
	private bool Bind( Model model )
	{
		var source = Graph ?? FindModelGraph( model );

		if ( graph is not null && boundModel == model && boundGraph == source )
			return true;

		if ( failed && boundModel == model && boundGraph == source )
			return false;

		Release();
		boundModel = model;
		boundGraph = source;
		failed = true;

		// A model with no graph to play holds its bind pose and says nothing, which reads as the whole scene being
		// still; name the model and the graph it asked for, once per model.
		if ( source?.Root is null || source.Load( source.Root ) is not { } definition )
		{
			if ( unbound.Add( model.Name ?? "" ) )
				Log.Warning( $"{GameObject.Name}: no animation graph for {model.Name} " +
					$"({(source is null ? "the mount serves none of its references" : $"'{source.Root}' does not parse")}), so it holds its bind pose." );
			return false;
		}

		try
		{
			graph = new GraphRuntime( source.Root, definition, source );
			if ( Walker.IsValid() && !Walker.ProtectionVisible )
				graph.Context.TrySetInitialState( "T2 Walkers/Unshielded Idle" );
			if ( Patron.IsValid() )
			{
				graph.Context.TrySetInitialState( "Endgame/Phase 1" );
				var transition = graph.DataSlots.FirstOrDefault( slot => slot != null &&
					(slot.Animation.Name.Contains( "phase_one_to_phase_two_transition", StringComparison.OrdinalIgnoreCase ) ||
					 slot.Animation.Name.Contains( "patron_sapphire_phase1_transition", StringComparison.OrdinalIgnoreCase )) );
				transitionDuration = transition?.Duration ?? 0;
			}
			// Book Moth and Underhand have no deploy or melee clips. Lanterns also fly but use
			// melee, so choose the animation from the clips bound to this graph variation.
			if ( graph.BoolParameters.ContainsKey( "shielded" ) && graph.IdParameters.ContainsKey( "base_action" ) )
			{
				var context = graph.Context;
				NeutralCanDeploy = context.HasClipInBranch( "SM_Neutral_NPC/Deploy/" );
				if ( !NeutralCanDeploy )
					context.TrySetInitialState( "SM_Neutral_NPC/Active" );
				NeutralUsesShoot = !context.HasClipInBranch( "SM_Neutral_NPC/Active/SM/Melee/" )
					&& context.HasClipInBranch( "SM_Neutral_NPC/Active/SM/Movement/SM_Shoot/" );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{GameObject.Name}: animation graph '{source.Root}' failed to load: {e.Message}" );
			graph = null;
			return false;
		}

		var graphBones = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < graph.Skeleton.Bones.Length; i++ )
			graphBones.TryAdd( graph.Skeleton.Bones[i].Name, i );

		var bones = model.Bones.AllBones;
		graphBone = new int[bones.Count];
		parentBone = new int[bones.Count];
		bindLocal = new Transform[bones.Count];
		modelSpace = new Transform[bones.Count];

		for ( var i = 0; i < bones.Count; i++ )
		{
			var bone = bones[i];
			graphBone[i] = graphBones.GetValueOrDefault( bone.Name, -1 );
			parentBone[i] = bone.Parent?.Index ?? -1;
			bindLocal[i] = bone.Parent is { } parent ? parent.LocalTransform.ToLocal( bone.LocalTransform ) : bone.LocalTransform;
		}

		ApplyParameters();
		failed = false;
		return true;
	}

	private void ApplyParameters()
	{
		foreach ( var (name, value) in floats )
			if ( graph.FloatParameters.ContainsKey( name ) ) graph.FloatParameters[name] = value;

		foreach ( var (name, value) in bools )
			if ( graph.BoolParameters.ContainsKey( name ) ) graph.BoolParameters[name] = value;

		foreach ( var (name, value) in ids )
			if ( graph.IdParameters.ContainsKey( name ) ) graph.IdParameters[name] = value;

		foreach ( var (name, value) in vectors )
			if ( graph.VectorParameters.ContainsKey( name ) ) graph.VectorParameters[name] = value;
	}

	private static DeadlockAnimationGraph FindModelGraph( Model model )
	{
		if ( !model.TryGetData<DeadlockAnimGraphs>( out var graphs ) || graphs?.Graphs is not { Count: > 0 } references )
			return null;

		return DeadlockAnimationGraph.Find( references[0].Graph );
	}

	private void Release()
	{
		if ( graph is not null && Renderer.IsValid() )
		{
			Renderer.ClearPhysicsBones();
			Renderer.UseAnimGraph = true;
		}

		graph = null;
		boundModel = null;
		boundGraph = null;
		corePhase = false;
		walkerShielded = false;
		transitionDuration = transitionRemaining = 0;
		NeutralUsesShoot = false;
		NeutralCanDeploy = false;
		failed = false;
		RootMotion = global::Transform.Zero;
	}

	private static Transform ToTransform( FrameBone bone )
		=> new( bone.Position, new Rotation( bone.Angle.X, bone.Angle.Y, bone.Angle.Z, bone.Angle.W ), bone.Scale );

	private static System.Numerics.Quaternion ToQuaternion( Rotation rotation )
		=> new( rotation.x, rotation.y, rotation.z, rotation.w );
}

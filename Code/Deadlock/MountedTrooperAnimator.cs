using Sandbox.Npcs.Layers;
using System;

namespace Deadlock;

/// <summary>Play the model's embedded clips from the NPC mover's replicated state.</summary>
[Hide]
public sealed partial class MountedTrooperAnimator : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public AnimationLayer Animation { get; set; }
	/// <summary>The AnimGraph 2 player for a trooper model; the layer's state feeds its parameters.</summary>
	[Property] public DeadlockAnimator Graph { get; set; }
	[Property] public float MarchSpeed { get; set; }
	[Property] public string IdleClip { get; set; }
	[Property] public string RunClip { get; set; }
	private Vector3? previous;
	private float groundSpeed;
	private LineRenderer pulse;
	private float hidePulse;
	private float attackUntil;

	// The trooper models embed these clip names; critters carry their own through the prefab.
	private string IdleClipTarget => string.IsNullOrEmpty( IdleClip ) ? "primary_idle_has_target" : IdleClip;
	private string IdleClipNoTarget => string.IsNullOrEmpty( IdleClip ) ? "primary_idle_no_target" : IdleClip;
	private string RunClipName => string.IsNullOrEmpty( RunClip ) ? "primary_run_n" : RunClip;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ShowContact( Vector3 from, Vector3 to, int team )
	{
		attackUntil = Time.Now + .3f;
		if ( Application.IsDedicatedServer || !Active ) return;
		if ( !pulse.IsValid() )
		{
			var visual = new GameObject( GameObject, true, "Lane pulse" );
			visual.NetworkMode = NetworkMode.Never;
			pulse = visual.Components.Create<LineRenderer>();
			pulse.UseVectorPoints = true;
			pulse.Width = 1.5f;
			pulse.Lighting = false;
			pulse.CastShadows = false;
			var tint = team == 2 ? new Color( 1f, .65f, .25f ) : new Color( .3f, .8f, 1f );
			pulse.Color = new Gradient( new Gradient.ColorFrame( 0, tint ), new Gradient.ColorFrame( 1, Color.White ) );
		}
		pulse.VectorPoints = [from, to];
		pulse.Enabled = true;
		hidePulse = Time.Now + .085f;
	}

	internal void TriggerAttack() => attackUntil = Time.Now + .5f;

	protected override void OnDisabled()
	{
		if ( pulse.IsValid() ) pulse.GameObject.Destroy();
		pulse = null;
	}

	protected override void OnUpdate()
	{
		if ( pulse.IsValid() && pulse.Enabled && Time.Now >= hidePulse ) pulse.Enabled = false;
		if ( !Renderer.IsValid() || !Animation.IsValid() )
			return;

		var speed = Animation.MoveVelocity.WithZ( 0 ).Length;
		// On maps without a baked navmesh, the lane schedule takes swept steps.
		// Sample the replicated transform as the animation layer has no path velocity.
		if ( MarchSpeed > 0 )
		{
			if ( previous is { } last && Time.Delta > 0 )
			{
				var observed = (WorldPosition - last).WithZ( 0 ).Length / Time.Delta;
				groundSpeed += (Math.Min( observed, MarchSpeed * 2 ) - groundSpeed) * Math.Min( 1, Time.Delta * 12 );
				speed = Math.Max( speed, groundSpeed );
			}
			previous = WorldPosition;
		}

		if ( Graph.IsValid() )
		{
			// trooper.vnmgraph (and its medic and melee variations) drives its locomotion and shooting
			// states off run_speed and attack; there is no sequence to name.
			Graph.SetFloat( "run_speed", speed );
			Graph.SetBool( "attack", Time.Now < attackUntil );
			if ( GetComponentInChildren<BaseCombatWeapon>()?.WorldModel is { } held && held.IsValid() )
				held.WorldTransform = HandTransform( Renderer, held.WorldTransform );
			return;
		}

		var name = Animation.IsLooking || Animation.WeaponStance == AnimationLayer.WeaponStances.Ready
			? IdleClipTarget : IdleClipNoTarget;
		if ( speed > 5f )
			name = RunClipName;

		var sequence = Renderer.Sequence;
		if ( sequence.Name != name )
			sequence.Name = name;
		Renderer.PlaybackRate = speed > 5f ? Math.Clamp( speed / (MarchSpeed > 0 ? MarchSpeed : 180f), 0.5f, 1.6f ) : 1f;
		// The mounted skeleton has no Citizen hold_r bone. Bind the equipped model to its animated hand.
		if ( GetComponentInChildren<BaseCombatWeapon>()?.WorldModel is { } item && item.IsValid() )
			item.WorldTransform = HandTransform( Renderer, item.WorldTransform );
	}

	// The current trooper skeletons name the right-hand socket attachHand_R; the older candle trooper
	// carried weapon_hand_R. Fall back to the renderer when neither exists.
	private static Transform HandTransform( SkinnedModelRenderer renderer, Transform fallback )
	{
		if ( renderer.TryGetBoneTransform( "attachHand_R", out var hand ) ) return hand;
		if ( renderer.TryGetBoneTransform( "weapon_hand_R", out var old ) ) return old;
		return fallback;
	}
}

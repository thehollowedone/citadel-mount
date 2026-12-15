using System;

namespace Deadlock;

/// <summary>Sandbox shortcut assistance. The player still drives the rigidbody through the actual passage.</summary>
[Hide]
public sealed partial class DeadlockTunnel : Component
{
	public sealed class Link
	{
		[Property] public GameObject A { get; set; }
		[Property] public GameObject B { get; set; }
	}

	[Property] public DeadlockSmallRoute Routes { get; set; }
	[Property] public List<ModelCollider> Volumes { get; set; } = [];
	[Property] public List<Link> Links { get; set; } = [];
	private const string Tiny = "deadlock_tiny";
	private static readonly Vector3 Small = Vector3.One * 0.35f;
	private readonly List<Collider> contacts = [];
	private PlayerController visitor;
	private Vector3 original;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		if ( visitor.IsValid() && (!visitor.Active || visitor.IsProxy || visitor.WorldScale != Small ||
			!visitor.GameObject.Tags.Has( Tiny ) || !visitor.Body.IsValid()) ) Restore();

		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.Active || pc.IsProxy || !pc.Body.IsValid() || !pc.Body.MotionEnabled ||
				pc.Body.Tags.Has( "noclip" ) || pc.IsClimbing ) continue;
			if ( pc.GameObject.Tags.Has( Tiny ) )
			{
				bool inside = Inside( pc );
				if ( visitor == pc )
				{
					if ( (Input.Pressed( "Use" ) || (!inside && !NearEntrance( pc, 200 ))) && CanStand( pc ) )
					{
						Restore();
						continue;
					}
					Hint( "Small passage   ·   Use to stand where clear" );
				}
				if ( inside && TryGuide( pc.WorldPosition, pc.WishVelocity, out var wish ) )
					pc.WishVelocity = wish;
				continue;
			}
			if ( visitor.IsValid() || !pc.GameObject.Tags.Has( "player" ) || pc.BodyHeight != 72 ||
				(pc.WorldScale != Vector3.One && pc.WorldScale != Vector3.One * 1.35f) || !NearEntrance( pc, 140 ) ) continue;
			Hint( "Small passage   ·   Use to shrink" );
			if ( !Input.Pressed( "Use" ) ) continue;
			visitor = pc;
			original = pc.WorldScale;
			pc.WorldScale = Small;
			pc.GameObject.Tags.Add( Tiny );
		}
	}

	private void Hint( string text )
	{
		if ( Scene.Camera.IsValid() && GetComponent<DeadlockStore>()?.CoversHud != true )
			Scene.Camera.Hud.DrawText( text, 18, Color.White, new Vector2( Screen.Width * 0.5f, Screen.Height * 0.72f ), TextFlag.Center );
	}

	private bool NearEntrance( PlayerController pc, float distance )
	{
		if ( !Routes.IsValid() || !Routes.Active ) return false;
		foreach ( var e in Routes.Entrances )
			if ( e.AllowTiny && e.Trigger.IsValid() && e.Trigger.Active &&
				e.Trigger.WorldPosition.DistanceSquared( pc.WorldPosition ) <= distance * distance ) return true;
		return false;
	}

	private bool Inside( PlayerController pc )
	{
		foreach ( var volume in Volumes )
		{
			if ( !volume.IsValid() || !volume.Active || !volume.IsTrigger ) continue;
			contacts.Clear();
			volume.GetTouching( contacts );
			foreach ( var hit in contacts )
				if ( hit.IsValid() && !hit.IsTrigger && hit.GetComponentInParent<PlayerController>() == pc ) return true;
		}
		return false;
	}

	// Sewer nodes describe a plan, with Z often hundreds of units above the tunnel.
	// Compare only horizontal segments. At a fork prefer the player's intended direction.
	public bool TryGuide( Vector3 feet, Vector3 wish, out Vector3 result )
	{
		result = wish;
		var speed = wish.WithZ( 0 ).Length;
		if ( !float.IsFinite( speed ) || speed < 1 ) return false;
		var heading = wish.WithZ( 0 ) / speed;
		float best = float.MaxValue;
		foreach ( var edge in Links )
		{
			if ( !edge.A.IsValid() || !edge.B.IsValid() ) continue;
			var segment = (edge.B.WorldPosition - edge.A.WorldPosition).WithZ( 0 );
			var length = segment.Length;
			if ( !(length > 1) ) continue;
			var axis = segment / length;
			var along = Vector3.Dot( axis, heading );
			if ( MathF.Abs( along ) < 0.7f ) continue;
			var offset = (feet - edge.A.WorldPosition).WithZ( 0 );
			float progress = Vector3.Dot( offset, axis );
			if ( progress < 0 || progress > length || (along > 0 ? length - progress : progress) < 1 ) continue;
			var error = axis * progress - offset;
			float score = error.Length + 48 * (1 - MathF.Abs( along ));
			if ( error.Length > 96 || !(score < best) ) continue;
			best = score;
			result = (heading + axis * along + error / 96).Normal * speed + Vector3.Up * wish.z;
		}
		return best < float.MaxValue;
	}

	private bool CanStand( PlayerController pc )
	{
		float width = pc.BodyRadius * original.x;
		var size = new Vector3( width, width, pc.BodyHeight * original.z - 1 );
		var center = pc.WorldPosition + Vector3.Up * (size.z * 0.5f + 1);
		var trace = Scene.Trace.Box( size, center, center + Vector3.Up )
			.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger" ).Run();
		return !trace.Hit && !trace.StartedSolid;
	}

	private void Restore()
	{
		if ( visitor.IsValid() && !visitor.IsProxy )
		{
			if ( visitor.WorldScale == Small ) visitor.WorldScale = original;
			visitor.GameObject.Tags.Remove( Tiny );
		}
		visitor = null;
	}

	protected override void OnDisabled()
	{
		Restore();
		contacts.Clear();
	}
}

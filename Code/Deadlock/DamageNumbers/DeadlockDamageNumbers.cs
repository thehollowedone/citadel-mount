using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Deadlock-style floating damage numbers. The host reports hits through <see cref="Report"/>; each
/// victim carries its own synced channel (see <see cref="IChannel"/>, implemented on MountedLaneTrooper),
/// so every machine sees the sequence change and builds a local column: one number per coalesced hit
/// that pops in with the game's overshoot, stacks upward over the target's head and fades. A single
/// sightline per column keeps numbers off targets the camera cannot see.
/// </summary>
public sealed partial class DeadlockDamageNumbers : GameObjectSystem<DeadlockDamageNumbers>
{
	/// <summary>One number's presentation: plain hits in the game's weapon orange, crits and other large
	/// single hits as a bigger white number on the game's tilted red bar, recovery as a green +.</summary>
	public enum DamageKind
	{
		Normal,
		Crit,
		Heal,
		Shield
	}

	/// <summary>
	/// The synced per-victim feed. Implement on a networked component with
	/// <c>[Sync( SyncFlags.FromHost )]</c> properties and <see cref="Track"/> it from OnStart; the system
	/// watches the sequence numbers on every machine and spawns the local presentation from them.
	/// </summary>
	internal interface IChannel
	{
		/// <summary>The GameObject the numbers anchor to and the visibility ray exempts.</summary>
		GameObject Anchor { get; }
		int DamageSeq { get; }
		int HealSeq { get; }
		int LethalSeq { get; }
		float DamageAmount { get; }
		float HealAmount { get; }
		DamageKind Kind { get; }
		GameObject LethalKiller { get; }
		void PushNumber( DamageKind kind, float amount );
		void PushHeal( float amount );
		void PushLethal( GameObject killer );
	}

	// Hits inside this window merge into one number. The weapon path already aggregates pellets per
	// shot, so this only closes off same-frame and near-simultaneous extra hits; a column still
	// builds one number per shot at automatic-fire pace.
	private const float Window = .06f;

	// How long an attacker's presentation mark waits for its hit to settle.
	private const float AnnotationLife = .15f;

	private readonly Dictionary<IChannel, Pending> pending = [];
	private readonly Dictionary<GameObject, Marked> annotations = [];
	private readonly List<IChannel> expired = [];
	private readonly List<GameObject> stale = [];
	private readonly List<Tracked> tracked = [];
	private DeadlockMapAudioSource lethal;

	public DeadlockDamageNumbers( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.FinishUpdate, 0, Tick, "Damage numbers" );
	}

	private void Tick()
	{
		if ( Networking.IsHost ) FlushExpired();
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		PollChannels();
		Retire();
		if ( Scene.Camera is not { IsValid: true } camera || Screen.Width < 1 ) return;
		Draw( camera, new Vector2( Screen.Width, Screen.Height ) );
	}

	/// <summary>
	/// Reports damage dealt to target, on the host only. The victim's own channel carries the number to
	/// every machine, so targets without a channel stay silent until their type implements one; the
	/// channel-less hero paths then report through this same call. Pass the settled attacker so a mark
	/// from <see cref="Annotate"/> can override <paramref name="kind"/>.
	/// </summary>
	public static bool Report( GameObject target, float amount, DamageKind kind = DamageKind.Normal, GameObject attacker = null )
	{
		if ( !Networking.IsHost || !target.IsValid() || !float.IsFinite( amount ) || amount <= 0 ||
			target.Scene is not { IsEditor: false } scene || target.GetComponentInParent<IChannel>() is not { } channel )
			return false;
		if ( scene.GetSystem<DeadlockDamageNumbers>() is not { } numbers ) return false;
		numbers.Queue( channel, amount, kind, attacker );
		return true;
	}

	/// <summary>
	/// Marks how the next hit this attacker settles on target should present (a hero's crit or headshot
	/// call marks its damage right before applying it). Consumed by that hit's own channel report, so the
	/// attacker path never reports the number itself and one hit can't count twice.
	/// </summary>
	public static bool Annotate( GameObject attacker, GameObject target, DamageKind kind )
	{
		if ( !Networking.IsHost || !attacker.IsValid() || !target.IsValid() || kind is not (DamageKind.Normal or DamageKind.Crit) ||
			attacker.Scene is not { IsEditor: false } scene || scene.GetSystem<DeadlockDamageNumbers>() is not { } numbers )
			return false;
		numbers.annotations[attacker] = new Marked { Target = target, Kind = kind, Until = Time.Now + AnnotationLife };
		return true;
	}

	/// <summary>On a player-caused death, queues the lethal-hit confirm. Every machine receives it, and
	/// only the killer's own plays it; AI-on-AI deaths stay quiet like the game's kill feedback.</summary>
	public static bool ReportLethal( GameObject victim, GameObject killer )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !killer.IsValid() || killer == victim ||
			victim.Scene is not { IsEditor: false } scene || victim.GetComponentInParent<IChannel>() is not { } channel )
			return false;
		var pawn = killer.GetComponentInParent<PlayerController>()?.GameObject ??
			killer.GetComponentInParent<DeadlockHero>()?.GameObject;
		if ( !pawn.IsValid() || pawn.Scene != scene ) return false;
		channel.PushLethal( pawn );
		return true;
	}

	/// <summary>Registers a synced channel; call from the component's OnStart on every machine.</summary>
	internal static void Track( IChannel channel )
	{
		if ( channel is not Component { IsValid: true } component || component.Scene is not { IsEditor: false } scene ) return;
		scene.GetSystem<DeadlockDamageNumbers>()?.Register( channel );
	}

	internal static void Untrack( IChannel channel )
	{
		if ( channel is not Component { IsValid: true } component ) return;
		component.Scene.GetSystem<DeadlockDamageNumbers>()?.Unregister( channel );
	}

	private void Queue( IChannel channel, float amount, DamageKind kind, GameObject attacker )
	{
		float now = Time.Now;
		if ( attacker.IsValid() && annotations.Remove( attacker, out var marked ) &&
			now <= marked.Until && marked.Target == channel.Anchor )
			kind = marked.Kind;
		if ( pending.TryGetValue( channel, out var open ) )
		{
			open.Amount += amount;
			if ( kind == DamageKind.Crit ) open.Kind = DamageKind.Crit;
			// A batch whose window already ran out ships with the new hit merged in, so the count
			// is never dropped on the boundary between two flushes.
			if ( now - open.Last >= Window )
			{
				pending.Remove( channel );
				Ship( channel, open );
				return;
			}
			open.Last = now;
			return;
		}
		Ship( channel, new Pending { Amount = amount, Kind = kind, Last = now } );
	}

	private void FlushExpired()
	{
		if ( pending.Count == 0 && annotations.Count == 0 ) return;
		float now = Time.Now;
		stale.Clear();
		foreach ( var pair in annotations )
			if ( now > pair.Value.Until )
				stale.Add( pair.Key );
		for ( int i = 0; i < stale.Count; i++ )
			annotations.Remove( stale[i] );
		foreach ( var pair in pending )
			if ( now - pair.Value.Last >= Window )
				expired.Add( pair.Key );
		for ( int i = 0; i < expired.Count; i++ )
		{
			var channel = expired[i];
			if ( pending.Remove( channel, out var open ) ) Ship( channel, open );
		}
		expired.Clear();
		stale.Clear();
	}

	private void Ship( IChannel channel, Pending open )
	{
		if ( channel is not Component { IsValid: true } ) return;
		channel.PushNumber( open.Kind, open.Amount );
	}

	private void Register( IChannel channel )
	{
		for ( int i = 0; i < tracked.Count; i++ )
			if ( tracked[i].Channel == channel ) return;
		tracked.Add( new Tracked( channel ) );
	}

	private void Unregister( IChannel channel )
	{
		for ( int i = tracked.Count - 1; i >= 0; i-- )
			if ( tracked[i].Channel == channel ) tracked.RemoveAt( i );
	}

	private sealed class Pending
	{
		public float Amount, Last;
		public DamageKind Kind;
	}

	private sealed class Marked
	{
		public GameObject Target;
		public DamageKind Kind;
		public float Until;
	}

	private sealed class Tracked( IChannel channel )
	{
		public readonly IChannel Channel = channel;
		public int DamageSeq, HealSeq, LethalSeq;
		public Column Column;
	}
}

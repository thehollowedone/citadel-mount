using System;

namespace Deadlock;

/// <summary>
/// One structure that gives a team's base its health: a shrine or the patron behind them. The round reads the
/// fields off the structure and hands them here, so what a shrine is stays the round's business and what the
/// sum means stays this file's.
/// </summary>
public readonly struct DeadlockBaseStructure
{
	public DeadlockBaseStructure( int team, float damageTaken, float capacity, float secondPool )
	{
		Team = team;
		DamageTaken = damageTaken;
		Capacity = capacity;
		SecondPool = secondPool;
	}

	public int Team { get; }

	public float DamageTaken { get; }

	public float Capacity { get; }

	/// <summary>The patron's phase-two pool, empty on a shrine, whose health is one pool.</summary>
	public float SecondPool { get; }

	/// <summary>Damage the structure has taken, worked off both pools and never past them.</summary>
	public float Taken => Math.Clamp( DamageTaken, 0f, Capacity + SecondPool );

	/// <summary>
	/// What the structure has left. Both pools count from the first frame, so the patron's staged death is not a
	/// step in this number: its first pool empties into the second and the beat plays with the bar held still.
	/// </summary>
	public float Left => Capacity + SecondPool - Taken;
}

/// <summary>
/// What a team's base has left, and whether it just fell. The base is the shrines and the patron behind its base
/// guardians; this is the only place that adds them up and the only place that keeps a previous reading, so the
/// score's under-attack state, the plate and anything else reading a base all answer the same way.
///
/// Health only moves when a hit lands on the host and syncs, or when the round re-bases the structures at the
/// start of a round and as they grow. So a fall is a hit, a rise is a re-base, and nothing else moves it.
/// </summary>
public sealed class DeadlockBaseHealth
{
	/// <summary>A re-ordered sum can move by an ulp; the smallest hit moves it by health.</summary>
	private const float Slack = 1e-3f;

	/// <summary>One frame's answer for one team.</summary>
	public readonly struct Reading
	{
		/// <summary>What the team's shrines and patron hold between them.</summary>
		public float Remaining { get; init; }

		/// <summary>
		/// Whether damage landed on the base on the frame this reading belongs to. The growth step that raises a
		/// structure's pool can't hide a hit this way, which a comparison of two sums alone would.
		/// </summary>
		public bool Dropped { get; init; }

		/// <summary>When the base last took damage, or 0 while it has taken none since it was last re-based.</summary>
		public float LastHit { get; init; }
	}

	private struct Team
	{
		public float Remaining;
		public float Taken;
		public bool Dropped;
		public float LastHit;
	}

	private readonly Team[] teams = new Team[4];
	private bool sampled;
	private float sampleAt;

	/// <summary>The frame the current reading belongs to; zero before the first sample.</summary>
	public float SampledAt => sampleAt;

	/// <summary>Whether <see cref="Sample"/> has already answered for <paramref name="now"/>.</summary>
	public bool Sampled( float now ) => sampled && sampleAt == now;

	/// <summary>Forgets the base, as the frame a round starts does: the next sample re-bases it.</summary>
	public void Reset()
	{
		Array.Clear( teams );
		sampled = false;
		sampleAt = 0;
	}

	/// <summary>
	/// Answers for both teams at <paramref name="now"/> once. A second call for the same frame keeps the first
	/// answer, so every reader of that frame reads the same numbers whichever of them sampled it.
	/// </summary>
	public void Sample( float now, ReadOnlySpan<DeadlockBaseStructure> structures )
	{
		if ( Sampled( now ) ) return;
		float amberLeft = 0, amberTaken = 0, sapphireLeft = 0, sapphireTaken = 0;
		foreach ( var structure in structures )
		{
			if ( structure.Team == 2 )
			{
				amberLeft += structure.Left;
				amberTaken += structure.Taken;
			}
			else if ( structure.Team == 3 )
			{
				sapphireLeft += structure.Left;
				sapphireTaken += structure.Taken;
			}
		}
		Commit( 2, amberLeft, amberTaken, now );
		Commit( 3, sapphireLeft, sapphireTaken, now );
		sampled = true;
		sampleAt = now;
	}

	// A re-based base gives back the damage it took, so the drop test only ever looks at damage going on. A
	// structure standing back up, a round reset and a growth step all move the pool and leave Taken alone.
	private void Commit( int team, float remaining, float taken, float now )
	{
		ref var state = ref teams[team];
		bool dropped = sampled && taken > state.Taken + Slack;
		state.Dropped = dropped;
		if ( dropped ) state.LastHit = now;
		state.Remaining = remaining;
		state.Taken = taken;
	}

	/// <summary>The frame's answer for a team; nothing for a side that has no base.</summary>
	public Reading Latched( int team ) => team is 2 or 3 ? new Reading
	{
		Remaining = teams[team].Remaining,
		Dropped = teams[team].Dropped,
		LastHit = teams[team].LastHit,
	} : default;
}

namespace Deadlock;

/// <summary>
/// The teleporter's cue set: the pair of pad particles the maps ship and the three sound events a pad plays
/// while it charges and on the far side. A booth, a map brush and a possession all leave and arrive with these.
/// </summary>
internal static class DeadlockTeleport
{
	/// <summary>The pad's charge, which builds while a body waits to leave.</summary>
	internal const string ChargeParticle = "particles/environment/teleporter_pad_start.vpcf";

	/// <summary>The pad's arrival burst, which plays where a body lands.</summary>
	internal const string ArrivalParticle = "particles/environment/teleporter_pad_end.vpcf";

	/// <summary>One burst of a pad effect at a point, removed once the system has run out.</summary>
	internal static void Play( string particle, Vector3 at )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( particle ) ||
			DeadlockParticleSystem.Load( particle ) is not { Definition: not null } system ) return;
		Animation.DeadlockAnimationEffect.Play( system, new Transform( at ), null );
	}
}

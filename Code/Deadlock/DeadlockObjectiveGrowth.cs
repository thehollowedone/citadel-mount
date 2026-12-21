namespace Deadlock;

/// <summary>
/// The game's objective_healthgrowth modifier: whole hit points added per whole minute past a start
/// minute, recomputed from the round clock instead of accumulated. The game binds m_iGrowthPerMinute,
/// m_flTickRate and m_iGrowthStartTimeInMinutes onto CCitadel_Modifier_Objective_HealthGrowthVData, and
/// its tick sets the value to current + (minute - startMinute) * growthPerMinute when minute > startMinute.
/// </summary>
public static class DeadlockObjectiveGrowth
{
	/// <summary>Whole minutes the round has run, and zero before it goes live or after a winner.</summary>
	public static int Minute( DeadlockLaneRoutes routes ) =>
		routes is { RoundLive: true, Winner: <= 0 } ? routes.RoundSeconds / 60 : 0;

	public static float Health( float basis, int minute, float perMinute, int startMinute ) =>
		perMinute > 0 && minute > startMinute ? basis + ( minute - startMinute ) * perMinute : basis;
}

using System;

namespace Deadlock;

// Host runtime state belongs to the spawn slot, not the temporary actor or the shared model.
internal sealed class CampSlotState
{
	private float readyAt;
	private float? savedHealth;

	internal bool IsReady( float now ) => now >= readyAt;

	internal void Reset( float now, float delay )
	{
		savedHealth = null;
		readyAt = now + (float.IsFinite( delay ) ? Math.Clamp( delay, 0, 3600 ) : 0);
	}

	internal void Died( float now, float interval ) =>
		Reset( now, float.IsFinite( interval ) ? Math.Clamp( interval, 1, 3600 ) : 45 );

	internal void Suspend( float now, float health, float interval )
	{
		if ( !float.IsFinite( health ) || health < 1 )
			Died( now, interval );
		else
			savedHealth = health;
	}

	internal float HealthForSpawn( float maximum ) => Math.Min( savedHealth ?? maximum, maximum );

	internal void Retry( float now ) => readyAt = Math.Max( readyAt, now + 10 );
}

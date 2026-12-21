namespace Deadlock;

/// <summary>
/// The hero state item actives drive that has no gear field of its own: Split Shot's fan of extra volleys, Magic
/// Carpet's flight, and the ability charge bookkeeping the store calls when the gear's extra charges change.
/// A window here survives the store's gear recalculation, which owns every number the items sum.
/// </summary>
public sealed partial class DeadlockHero
{
	private float splitShotUntil, splitShotAngle;
	private int splitShotCount;
	private float flyUntil, flySpeed;

	// A timed movement grant an ally-targeted status leaves (Divine Barrier's 2.75 m/s, Health Stimpak's sprint).
	private readonly List<(string Name, float Left, float Move, float Sprint)> moveBuffs = [];

	/// <summary>The walk speed those buffs add, in metres a second.</summary>
	internal float BuffMoveSpeed
	{
		get
		{
			float sum = 0f;
			foreach ( var buff in moveBuffs ) sum += buff.Move;
			return sum;
		}
	}

	/// <summary>The sprint speed those buffs add, in metres a second.</summary>
	internal float BuffSprintSpeed
	{
		get
		{
			float sum = 0f;
			foreach ( var buff in moveBuffs ) sum += buff.Sprint;
			return sum;
		}
	}

	/// <summary>
	/// Leaves a movement grant on the hero for <paramref name="duration"/> seconds, refreshing one of the same name
	/// the way the game refreshes a modifier instead of stacking a second.
	/// </summary>
	internal void AddMoveBuff( string name, float duration, float moveSpeed, float sprint )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( name ) || !float.IsFinite( duration ) || duration <= 0f ) return;
		for ( var i = 0; i < moveBuffs.Count; i++ )
			if ( moveBuffs[i].Name == name )
			{
				moveBuffs[i] = (name, duration, moveSpeed, sprint);
				return;
			}
		moveBuffs.Add( (name, duration, moveSpeed, sprint) );
	}

	/// <summary>Takes one movement grant off by name, when the status that carried it falls away.</summary>
	internal void RemoveMoveBuff( string name ) => moveBuffs.RemoveAll( b => b.Name == name );

	internal void ClearMoveBuffs() => moveBuffs.Clear();

	private void TickMoveBuffs( float dt )
	{
		if ( moveBuffs.Count == 0 ) return;
		for ( var i = moveBuffs.Count - 1; i >= 0; i-- )
		{
			var buff = moveBuffs[i];
			buff.Left -= dt;
			if ( buff.Left > 0f ) { moveBuffs[i] = buff; continue; }
			moveBuffs.RemoveAt( i );
		}
	}

	/// <summary>Extra volleys the weapon fans out this shot (Split Shot's BulletSplitShot is 5).</summary>
	internal int SplitShots => Time.Now < splitShotUntil ? splitShotCount : 0;

	/// <summary>The angle between those volleys (Split Shot's SpreadAngleDegrees is 45).</summary>
	internal float SplitShotAngle => Time.Now < splitShotUntil ? splitShotAngle : 0f;

	/// <summary>Whether the hero is flying: gravity is a fraction of its own and the run speed is the item's.</summary>
	internal bool Flying => Time.Now < flyUntil;

	/// <summary>The speed flight holds the hero at (Magic Carpet's FlyMoveSpeed is 7m).</summary>
	internal float FlySpeed => Flying ? flySpeed : 0f;

	/// <summary>Split Shot's active: <paramref name="count"/> extra volleys, <paramref name="angleDegrees"/> apart, for the window.</summary>
	internal void AddSplitShots( int count, float angleDegrees, float duration )
	{
		if ( !Networking.IsHost || count <= 0 || angleDegrees <= 0f || duration <= 0f ) return;
		splitShotCount = count;
		splitShotAngle = angleDegrees;
		splitShotUntil = Time.Now + duration;
	}

	/// <summary>Magic Carpet's active: fly at <paramref name="speed"/> for the window.</summary>
	internal void Fly( float speed, float duration )
	{
		if ( !Networking.IsHost || speed <= 0f || duration <= 0f ) return;
		flySpeed = speed;
		flyUntil = Time.Now + duration;
	}
}

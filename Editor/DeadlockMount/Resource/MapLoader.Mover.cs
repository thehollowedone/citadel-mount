using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	/// <summary>
	/// The speed profile a <c>func_mover</c> names in <c>subclass_name</c>. scripts/mover.vdata_c holds one
	/// entry per subclass under <c>generic_data_type = CFuncMoverVData</c>, each with an <c>m_startCurve</c> and
	/// an <c>m_stopCurve</c>. A null curve means the mover eases linearly, and a missing entry is named once.
	/// </summary>
	private (DeadlockMoverCurve Start, DeadlockMoverCurve Stop) MoverCurves( MapEntity mover )
	{
		var subclass = mover.GetString( "subclass_name" );
		if ( string.IsNullOrEmpty( subclass ) )
			return (null, null);

		if ( Host.GetVData( subclass ) is not { } entry )
		{
			Log.Warning( $"{mapName}: mover '{mover.TargetName}' names subclass '{subclass}', which scripts/mover.vdata_c has no entry for; it eases linearly." );
			return (null, null);
		}

		return (MoverCurve( entry, "m_startCurve", subclass ), MoverCurve( entry, "m_stopCurve", subclass ));
	}

	/// <summary>
	/// The cues a <c>func_mover</c> names for its own travel, or null when it names none. A cue naming an event
	/// no mounted sound event carries is reported once with the key that named it, instead of that moment
	/// going quiet without a reason.
	/// </summary>
	private DeadlockMoverSounds MoverSounds( MapEntity mover )
	{
		var sounds = DeadlockMoverSounds.Read( key => mover.GetString( key ) );
		var named = sounds.Named().Where( x => !string.IsNullOrWhiteSpace( x.Event ) ).ToArray();
		if ( named.Length == 0 )
			return null;

		var missing = named.Where( x => FindParticleSound( Host, x.Event ) is null ).Select( x => $"{x.Key} '{x.Event}'" ).ToArray();
		if ( missing.Length > 0 )
			Log.Warning( $"{mapName}: mover '{mover.TargetName}' names {string.Join( ", ", missing )}, which no mounted sound event carries; those moments stay silent." );

		return sounds;
	}

	private static DeadlockMoverCurve MoverCurve( KVObject entry, string key, string name )
	{
		if ( entry.GetObject( key ) is not { } curve )
			return null;

		var tangents = curve.GetObjects( "m_tangents" ).ToArray();
		var keys = curve.GetObjects( "m_spline" ).Select( ( point, i ) => new DeadlockMoverCurve.Key
		{
			X = point.GetFloat( "x" ),
			Y = point.GetFloat( "y" ),
			SlopeIn = point.GetFloat( "m_flSlopeIncoming" ),
			SlopeOut = point.GetFloat( "m_flSlopeOutgoing" ),
			TangentIn = Tangent( tangents.ElementAtOrDefault( i )?.GetString( "m_nIncomingTangent" ) ),
			TangentOut = Tangent( tangents.ElementAtOrDefault( i )?.GetString( "m_nOutgoingTangent" ) ),
		} ).ToList();

		if ( keys.Count == 0 )
			return null;

		var minimums = curve.GetFloatArray( "m_vDomainMins" );
		var maximums = curve.GetFloatArray( "m_vDomainMaxs" );
		return new DeadlockMoverCurve
		{
			Entry = name,
			Keys = keys,
			DomainMin = minimums.Length > 0 ? minimums[0] : keys[0].X,
			DomainMax = maximums.Length > 0 ? maximums[0] : keys[^1].X,
		};
	}

	private static DeadlockMoverCurve.Tangent Tangent( string name ) => name switch
	{
		"CURVE_TANGENT_SPLINE" => DeadlockMoverCurve.Tangent.Spline,
		"CURVE_TANGENT_FREE" => DeadlockMoverCurve.Tangent.Free,
		"CURVE_TANGENT_MIRROR" => DeadlockMoverCurve.Tangent.Mirror,
		"CURVE_TANGENT_SINE" => DeadlockMoverCurve.Tangent.Sine,
		"CURVE_TANGENT_FLAT" => DeadlockMoverCurve.Tangent.Flat,
		_ => DeadlockMoverCurve.Tangent.Linear,
	};
}

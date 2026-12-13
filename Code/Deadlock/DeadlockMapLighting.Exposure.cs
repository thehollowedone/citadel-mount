namespace Deadlock;

public sealed partial class DeadlockMapLighting
{
	// Several volumes can take turns driving a single camera. Keep one baseline per
	// camera for the lifetime of the map, independent of the active volume.
	private readonly record struct Meter( bool Enabled, float Min, float Max, float Rate, float Compensation )
	{
		public static Meter Read( CameraComponent camera )
		{
			var meter = camera.AutoExposure;
			return new( meter.Enabled, meter.MinimumExposure, meter.MaximumExposure, meter.Rate, meter.Compensation );
		}

		// Preserve external edits, including changes made between two map renders.
		public Meter KeepEdits( Meter last, Meter current ) => new(
			last.Enabled == current.Enabled ? Enabled : current.Enabled,
			last.Min == current.Min ? Min : current.Min,
			last.Max == current.Max ? Max : current.Max,
			last.Rate == current.Rate ? Rate : current.Rate,
			last.Compensation == current.Compensation ? Compensation : current.Compensation );
	}

	private readonly Dictionary<CameraComponent, (Meter Before, Meter Last)> meters = [];

	internal void RememberExposure( CameraComponent camera )
	{
		var current = Meter.Read( camera );
		if ( meters.TryGetValue( camera, out var previous ) )
		{
			if ( previous.Last != current )
				meters[camera] = (previous.Before.KeepEdits( previous.Last, current ), current);
			return;
		}
		foreach ( var expired in meters.Keys.Where( c => !c.IsValid() ).ToArray() )
			meters.Remove( expired );
		meters.Add( camera, (current, current) );
	}

	internal void RecordExposure( CameraComponent camera )
	{
		meters[camera] = (meters[camera].Before, Meter.Read( camera ));
	}

	private void RestoreExposure()
	{
		foreach ( var (camera, state) in meters )
		{
			if ( !camera.IsValid() ) continue;
			var restore = state.Before.KeepEdits( state.Last, Meter.Read( camera ) );
			var meter = camera.AutoExposure;
			meter.MinimumExposure = restore.Min;
			meter.MaximumExposure = restore.Max;
			meter.Compensation = restore.Compensation;
			meter.Rate = restore.Rate;
			meter.Enabled = restore.Enabled;
		}
		meters.Clear();
	}
}

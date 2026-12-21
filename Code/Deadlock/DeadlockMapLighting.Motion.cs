namespace Deadlock;

/// <summary>A parented light and its original pose in the compiled map.</summary>
public sealed class DeadlockMovingBarnLight
{
	[Property] public int Face { get; set; }
	[Property] public SpotLight Source { get; set; }
	[Property] public Vector3 Origin { get; set; }
	[Property] public Rotation Orientation { get; set; }
}

public sealed partial class DeadlockMapLighting
{
	[Property, Group( "Lights" )] public List<DeadlockMovingBarnLight> MovingBarnLights { get; set; } = [];

	private void UpdateMovingBarnLights()
	{
		foreach ( var light in MovingBarnLights )
		{
			if ( light.Face < 0 || light.Face >= _lightRows.Count || light.Face >= Lights.Count )
				continue;

			var source = light.Source;
			// Always start from the imported data. Re-transforming the previous
			// frame would compound both rotation and translation over a lap.
			var row = Lights[light.Face];
			if ( !source.IsValid() || !source.Active )
			{
				row.Color = Vector4.Zero;
				_lightRows[light.Face] = row;
				continue;
			}

			var origin = WorldTransform.PointToLocal( source.WorldPosition );
			var rotation = WorldRotation.Inverse * source.WorldRotation;
			var delta = rotation * light.Orientation.Inverse;
			Vector4 MovePlane( Vector4 plane )
			{
				var normal = (Vector3)plane;
				var moved = delta * normal;
				return new Vector4( moved, plane.w + normal.Dot( light.Origin ) - moved.Dot( origin ) );
			}

			row.Frustum0 = MovePlane( row.Frustum0 );
			row.Frustum1 = MovePlane( row.Frustum1 );
			row.Frustum2 = MovePlane( row.Frustum2 );
			row.Frustum3 = MovePlane( row.Frustum3 );
			row.Illumination0 = MovePlane( row.Illumination0 );
			row.Illumination1 = MovePlane( row.Illumination1 );
			row.Illumination2 = MovePlane( row.Illumination2 );
			var position = (Vector3)row.Position;
			row.Position = new Vector4( row.Position.w == 0 ? delta * position : origin + delta * (position - light.Origin), row.Position.w );
			row.Orientation = new Vector4( rotation.x, rotation.y, rotation.z, rotation.w );
			_lightRows[light.Face] = WithCookie( row );
		}
	}
}

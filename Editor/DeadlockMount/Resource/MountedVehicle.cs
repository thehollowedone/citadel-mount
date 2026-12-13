using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Four-wheel chassis for the static street cars in the mounted archive.</summary>
internal static class MountedVehicle
{
	// Positions measured at the tyre contact patches, after orienting the bonnet towards +X.
	private sealed record Fit( int Number, bool Flip, float Front, float Rear, float TrackHalf, float Tail, float Nose, float Roof )
	{
		public string Slug => $"car_{Number:00}";
		public string ModelPath => $"models/props_vehicles/{Slug}.vmdl";
	}

	private static readonly Fit[] Cars =
	[
		new( 1, true,  43.1f, -56.5f, 36.4f,  -81.5f, 83.3f, 72f ),
		new( 2, true,  48.0f, -91.7f, 36.2f, -119.2f, 91.8f, 69f ),
		new( 3, true,  47.8f, -83.4f, 34.7f, -111.7f, 81.6f, 88f ),
		new( 4, false, 47.0f, -62.4f, 38.0f, -100.5f, 92.8f, 58f ),
		new( 5, false, 51.4f, -82.3f, 36.1f, -111.6f, 90.7f, 86f ),
	];

	internal static IEnumerable<(string Slug, string Title, string ModelPath)> Catalog =>
		Cars.Select( car => (car.Slug, $"Street Car {car.Number:00}", car.ModelPath) );

	internal static void Build( string title, string modelPath )
	{
		var fit = Cars.FirstOrDefault( car => car.ModelPath == modelPath )
			?? throw new ArgumentException( "Unknown street car.", nameof( modelPath ) );
		var root = new GameObject( false, title );
		GameObject Child( string name, Vector3 position )
		{
			var child = new GameObject( root, true, name );
			child.LocalPosition = position;
			return child;
		}

		// A centred wheelbase distributes the load evenly between the two axles.
		var offset = -(fit.Front + fit.Rear) * 0.5f;
		var halfBase = (fit.Front - fit.Rear) * 0.5f;
		var visual = Child( "Body", new Vector3( offset, 0, 0 ) );
		visual.LocalRotation = Rotation.FromYaw( fit.Flip ? 180 : 0 );
		var renderer = visual.Components.Create<ModelRenderer>();

		var chassis = root.Components.Create<BoxCollider>();
		chassis.Center = new Vector3( (fit.Nose + fit.Tail) * 0.5f + offset, 0, 26 );
		chassis.Scale = new Vector3( fit.Nose - fit.Tail - 8, fit.TrackHalf * 2 + 6, 36 );
		var cabin = root.Components.Create<BoxCollider>();
		cabin.Center = new Vector3( -12, 0, (fit.Roof + 42) * 0.5f );
		cabin.Scale = new Vector3( halfBase * 1.5f, 64, fit.Roof - 46 );
		var body = root.Components.Create<Rigidbody>();
		body.MassOverride = 1000;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0, 0, 21 );
		body.EnhancedCcd = true;

		var seat = root.Components.Create<BaseChair>();
		seat.SeatPosition = Child( "Driver", new Vector3( -8, 15, 12 ) );
		seat.EyePosition = Child( "Eyes", new Vector3( -10, 15, Math.Min( 56, fit.Roof - 6 ) ) );
		seat.ExitPoints =
		[
			Child( "Left exit", new Vector3( 0, 78, 8 ) ),
			Child( "Right exit", new Vector3( 0, -78, 8 ) ),
			Child( "Rear exit", new Vector3( fit.Tail + offset - 36, 0, 8 ) ),
		];
		seat.SitHeight = 0.115f;
		seat.TooltipTitle = "Drive";
		seat.TooltipIcon = "directions_car";
		var rig = root.Components.Create<MountedVehicleRig>();
		rig.Body = renderer;
		rig.CarNumber = fit.Number;
		rig.HalfWheelbase = halfBase;
		rig.HalfTrack = fit.TrackHalf;
		rig.AttachControls( seat );
		root.Enabled = true;
	}
}

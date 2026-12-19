using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Four-wheel chassis for the street vehicles Deadlock's maps park along the midtown streets.</summary>
internal static class MountedVehicle
{
	// Positions measured from each model's own geometry: the axle centres and tyre contact patches, the body
	// extremes, and the roofed span above the chassis. Every model here already faces its bonnet towards +X.
	// The sedan, its derelict twin and the cab share one chassis, so they share axle and track numbers.
	private sealed record Fit(
		string Slug, string ModelPath, string Title, float Front, float Rear, float TrackHalf,
		float Tail, float Nose, float Roof, float SeatX, float CabinX, float CabinHalf, float ExitHalf );

	private static readonly Fit[] Cars =
	[
		new( "vehicle_sedan_01a", "models/props_vehicles/vehicle_sedan_01a.vmdl", "Sedan", 104.3f, -77.3f, 51.7f, -145.7f, 159.9f, 104.8f, 25, 5, 40, 95 ),
		new( "vehicle_sedan_derelict_01a", "models/props_vehicles/vehicle_sedan_derelict_01a.vmdl", "Wrecked Sedan", 104.3f, -77.3f, 51.7f, -146f, 165.2f, 94.4f, 25, 5, 40, 105 ),
		new( "vehicle_cab_01a", "models/props_vehicles/vehicle_cab_01a.vmdl", "Taxi Cab", 104.3f, -77.3f, 51.7f, -145.7f, 159.9f, 104f, 25, 5, 40, 95 ),
		new( "classic_car_02_model", "models/props_vehicles/classic_car_02_model.vmdl", "Classic Car", 91.9f, -59.8f, 48.1f, -125.9f, 153.1f, 84f, 20, -20, 55, 92 ),
		new( "classic_truck_01", "models/props_vehicles/classic_truck_01.vmdl", "Classic Truck", 80.2f, -87.5f, 41.9f, -151.6f, 119.7f, 162.4f, 90, -55, 75, 88 ),
		new( "vehicle_bus", "models/props_vehicles/vehicle_bus.vmdl", "City Bus", 126.5f, -151.9f, 55.5f, -263.5f, 251.7f, 183.3f, 190, 0, 250, 113 ),
		new( "endgame_amber_newtruck02", "models/props_endgame/endgame_amber_newtruck02.vmdl", "Box Truck", 228.7f, -69.6f, 49.8f, -189.5f, 285.7f, 213f, 210, 20, 210, 110 ),
	];

	internal static IEnumerable<(string Slug, string Title, string ModelPath)> Catalog =>
		Cars.Select( car => (car.Slug, car.Title, car.ModelPath) );

	internal static void Build( string title, string modelPath )
	{
		var fit = Cars.FirstOrDefault( car => car.ModelPath == modelPath )
			?? throw new ArgumentException( "Unknown street vehicle.", nameof( modelPath ) );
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
		var renderer = visual.Components.Create<ModelRenderer>();

		var chassis = root.Components.Create<BoxCollider>();
		chassis.Center = new Vector3( (fit.Nose + fit.Tail) * 0.5f + offset, 0, 26 );
		chassis.Scale = new Vector3( fit.Nose - fit.Tail - 8, fit.TrackHalf * 2 + 6, 36 );
		var cabin = root.Components.Create<BoxCollider>();
		cabin.Center = new Vector3( fit.CabinX + offset, 0, (fit.Roof + 42) * 0.5f );
		cabin.Scale = new Vector3( fit.CabinHalf * 2, 64, fit.Roof - 46 );
		var body = root.Components.Create<Rigidbody>();
		body.MassOverride = 1000;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0, 0, 21 );
		body.EnhancedCcd = true;

		var seat = root.Components.Create<BaseChair>();
		seat.SeatPosition = Child( "Driver", new Vector3( fit.SeatX + offset, 15, 12 ) );
		seat.EyePosition = Child( "Eyes", new Vector3( fit.SeatX + offset - 2, 15, Math.Min( 56, fit.Roof - 6 ) ) );
		seat.ExitPoints =
		[
			Child( "Left exit", new Vector3( 0, fit.ExitHalf, 8 ) ),
			Child( "Right exit", new Vector3( 0, -fit.ExitHalf, 8 ) ),
			Child( "Rear exit", new Vector3( fit.Tail + offset - 36, 0, 8 ) ),
		];
		seat.SitHeight = 0.115f;
		seat.TooltipTitle = "Drive";
		seat.TooltipIcon = "directions_car";
		var rig = root.Components.Create<MountedVehicleRig>();
		rig.Body = renderer;
		rig.ModelPath = fit.ModelPath;
		rig.HalfWheelbase = halfBase;
		rig.HalfTrack = fit.TrackHalf;
		rig.AttachControls( seat );
		root.Enabled = true;
	}
}

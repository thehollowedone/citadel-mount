using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Drivable vehicles from the models the mounted archive ships: the cars Deadlock's maps
/// park along the midtown streets, plus the rest of the archive's street and work vehicles for the
/// spawn menu.</summary>
internal static class MountedVehicle
{
	/// <summary>
	/// One drivable vehicle. Axle centres and tyre contact patches are measured from each model's own
	/// geometry, oriented bonnet towards +X (flip mirrors a model authored facing -X). The audited
	/// map-placed cars carry their measured seat, cabin and exit spans; the menu-only rest take the
	/// generic placement. Mass follows the body's size - a street car, a delivery van, a loaded truck.
	/// </summary>
	internal sealed record Fit(
		string Slug, string Title, string ModelPath, float Front, float Rear, float TrackHalf,
		float Tail, float Nose, float Roof, float Mass,
		bool Flip = false, float FrontWheel = 18f, float RearWheel = 22f,
		float? SeatX = null, float? CabinX = null, float? CabinHalf = null, float? ExitHalf = null )
	{
		/// <summary>The wheel's suspension mount sits a couple of inches above its centre, like the stock wheels.</summary>
		public float FrontMount => FrontWheel + 2;
		public float RearMount => RearWheel + 2;
	}

	// Audited fits for the vehicles the maps actually place: the sedan, its derelict twin and the cab
	// share one chassis and numbers; every one of these models already faces bonnet-+X.
	private static readonly Fit[] Audited =
	[
		new( "vehicle_sedan_01a", "Sedan", "models/props_vehicles/vehicle_sedan_01a.vmdl",
			104.3f, -77.3f, 51.7f, -145.7f, 159.9f, 104.8f, 1900, false, 18, 22, 25, 5, 40, 95 ),
		new( "vehicle_sedan_derelict_01a", "Wrecked Sedan", "models/props_vehicles/vehicle_sedan_derelict_01a.vmdl",
			104.3f, -77.3f, 51.7f, -146f, 165.2f, 94.4f, 1800, false, 18, 22, 25, 5, 40, 105 ),
		new( "vehicle_cab_01a", "Taxi Cab", "models/props_vehicles/vehicle_cab_01a.vmdl",
			104.3f, -77.3f, 51.7f, -145.7f, 159.9f, 104f, 1900, false, 18, 22, 25, 5, 40, 95 ),
		new( "classic_car_02_model", "Classic Car", "models/props_vehicles/classic_car_02_model.vmdl",
			91.9f, -59.8f, 48.1f, -125.9f, 153.1f, 84f, 1600, false, 18, 22, 20, -20, 55, 92 ),
		new( "classic_truck_01", "Classic Truck", "models/props_vehicles/classic_truck_01.vmdl",
			80.2f, -87.5f, 41.9f, -151.6f, 119.7f, 162.4f, 4500, false, 20, 22, 90, -55, 75, 88 ),
		new( "vehicle_bus", "City Bus", "models/props_vehicles/vehicle_bus.vmdl",
			126.5f, -151.9f, 55.5f, -263.5f, 251.7f, 183.3f, 12000, false, 22, 26, 190, 0, 250, 113 ),
		new( "endgame_amber_newtruck02", "Box Truck", "models/props_endgame/endgame_amber_newtruck02.vmdl",
			228.7f, -69.6f, 49.8f, -189.5f, 285.7f, 213f, 11000, false, 22, 22, 210, 20, 210, 110 ),
	];

	// Menu-only entries from the same archive: every model here is a real Deadlock asset with a
	// measured fit, though no shipped map places it.
	private static readonly Fit[] MenuOnly =
	[
		new( "car_01", "Street Car 01", "models/props_vehicles/car_01.vmdl", 43.1f, -56.5f, 36.4f, -81.5f, 83.3f, 72f, 1300, true ),
		new( "car_02", "Street Car 02", "models/props_vehicles/car_02.vmdl", 48.0f, -91.7f, 36.2f, -119.2f, 91.8f, 69f, 1300, true ),
		new( "car_03", "Street Car 03", "models/props_vehicles/car_03.vmdl", 47.8f, -83.4f, 34.7f, -111.7f, 81.6f, 88f, 1300, true ),
		new( "car_04", "Street Car 04", "models/props_vehicles/car_04.vmdl", 47.0f, -62.4f, 38.0f, -100.5f, 92.8f, 58f, 1300 ),
		new( "car_05", "Street Car 05", "models/props_vehicles/car_05.vmdl", 51.4f, -82.3f, 36.1f, -111.6f, 90.7f, 86f, 1300 ),
		new( "classic_car_01", "Vintage Coupe", "models/props_vehicles/classic_car_01_model.vmdl",
			69.5f, -87.6f, 43.1f, -123.4f, 99.6f, 88.1f, 1500 ),
		new( "vehicle_taxi01a", "Taxi", "models/props_vehicles/vehicle_taxi01a.vmdl",
			101.3f, -72.1f, 45.6f, -136.1f, 162.1f, 103.8f, 1900 ),
		new( "vehicle_hearse01a", "Hearse", "models/props_vehicles/vehicle_hearse01a.vmdl",
			113.1f, -74.1f, 43.3f, -153.9f, 177.4f, 95.8f, 2200 ),
		new( "kei_truck_01", "Kei Truck 01", "models/props_vehicles/mini_truck_01.vmdl",
			15.8f, -22.1f, 14.9f, -45f, 36.3f, 80.6f, 750, false, 9, 10 ),
		new( "kei_truck_02", "Kei Truck 02", "models/props_vehicles/mini_truck_02.vmdl",
			30.4f, -21f, 15.5f, -48.3f, 40.1f, 83.3f, 750, false, 9, 10 ),
		new( "kei_truck_03", "Kei Truck 03", "models/props_vehicles/mini_truck_03.vmdl",
			38.4f, -65.9f, 38.6f, -89.2f, 99.2f, 118.5f, 1100, true, 13, 14 ),
		new( "flatbed_truck", "Flatbed Truck", "models/props_vehicles/large_truck_01.vmdl",
			40.7f, -84.8f, 40.1f, -114.7f, 86.1f, 118.6f, 9000, false, 15, 12 ),
		new( "vehicle_cargo_truck", "Cargo Truck", "models/props_vehicles/vehicle_cargo_truck.vmdl",
			228.7f, -69.7f, 49.8f, -192.8f, 285.7f, 260.1f, 11000, false, 22, 22 ),
		new( "vehicle_tanker_truck01", "Fuel Truck", "models/props_vehicles/vehicle_tanker_truck01.vmdl",
			126f, -126f, 49.4f, -212.3f, 184.4f, 159.9f, 13000, false, 22, 22 ),
		new( "oil_truck_01", "Oil Truck", "models/props_vehicles/oil_truck_01.vmdl",
			90.5f, -152f, 48f, -227.2f, 137.5f, 173.8f, 12000, false, 22, 22 ),
	];

	private static readonly Fit[] Fits = [.. Audited, .. MenuOnly];

	internal static IEnumerable<Fit> Catalog => Fits;

	internal static void Build( Fit fit )
	{
		var root = new GameObject( false, fit.Title );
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
		var seatX = fit.SeatX ?? -8;
		var cabinX = fit.CabinX ?? -12;
		var cabinHalf = fit.CabinHalf ?? halfBase * 1.5f;
		var cabin = root.Components.Create<BoxCollider>();
		cabin.Center = new Vector3( cabinX + offset, 0, (fit.Roof + 42) * 0.5f );
		cabin.Scale = new Vector3( cabinHalf * 2, 64, fit.Roof - 46 );
		var body = root.Components.Create<Rigidbody>();
		body.MassOverride = fit.Mass;
		body.OverrideMassCenter = true;
		// Low and centred keeps the tall bodies from tipping; the mass-proportional suspension does the rest.
		body.MassCenterOverride = new Vector3( 0, 0, MathF.Min( 21, fit.Roof * 0.35f ) );
		body.EnhancedCcd = true;

		var seat = root.Components.Create<BaseChair>();
		seat.SeatPosition = Child( "Driver", new Vector3( seatX + offset, 15, 12 ) );
		seat.EyePosition = Child( "Eyes", new Vector3( seatX + offset - 2, 15, Math.Min( 56, fit.Roof - 6 ) ) );
		var exitHalf = fit.ExitHalf ?? fit.TrackHalf + 42;
		seat.ExitPoints =
		[
			Child( "Left exit", new Vector3( 0, exitHalf, 8 ) ),
			Child( "Right exit", new Vector3( 0, -exitHalf, 8 ) ),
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
		rig.FrontMountHeight = fit.FrontMount;
		rig.RearMountHeight = fit.RearMount;
		rig.FrontWheelRadius = fit.FrontWheel;
		rig.RearWheelRadius = fit.RearWheel;
		rig.Mass = fit.Mass;
		rig.AttachControls( seat );
		root.Enabled = true;
	}
}

using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Drivable vehicles built from the static street and work vehicles in the mounted archive.</summary>
internal static class MountedVehicle
{
	/// <summary>
	/// One drivable vehicle. Positions are measured at the tyre contact patches after orienting the bonnet
	/// towards +X (flip mirrors a model authored facing -X), from the wheel attachments the game's breakable
	/// car variants carry, else from the model's own vertex geometry: the wheels are the only meshes that
	/// reach the ground. Mass follows the body's size - a street car, a delivery van, a loaded truck.
	/// </summary>
	internal sealed record Vehicle(
		string Slug, string Title, string ModelPath, bool Flip, float Front, float Rear, float TrackHalf,
		float Tail, float Nose, float Roof, float Mass, float FrontWheel = 18f, float RearWheel = 22f )
	{
		/// <summary>The wheel's suspension mount sits a couple of inches above its centre, like the stock wheels.</summary>
		public float FrontMount => FrontWheel + 2;
		public float RearMount => RearWheel + 2;
	}

	private static readonly Vehicle[] Vehicles =
	[
		// The five street cars, at the wheel positions measured for the first spawn menu batch.
		new( "car_01", "Street Car 01", "models/props_vehicles/car_01.vmdl", true, 43.1f, -56.5f, 36.4f, -81.5f, 83.3f, 72f, 1300 ),
		new( "car_02", "Street Car 02", "models/props_vehicles/car_02.vmdl", true, 48.0f, -91.7f, 36.2f, -119.2f, 91.8f, 69f, 1300 ),
		new( "car_03", "Street Car 03", "models/props_vehicles/car_03.vmdl", true, 47.8f, -83.4f, 34.7f, -111.7f, 81.6f, 88f, 1300 ),
		new( "car_04", "Street Car 04", "models/props_vehicles/car_04.vmdl", false, 47.0f, -62.4f, 38.0f, -100.5f, 92.8f, 58f, 1300 ),
		new( "car_05", "Street Car 05", "models/props_vehicles/car_05.vmdl", false, 51.4f, -82.3f, 36.1f, -111.6f, 90.7f, 86f, 1300 ),

		// The old-timers and the city cars share the town's streets with them.
		new( "classic_car_01", "Vintage Coupe", "models/props_vehicles/classic_car_01_model.vmdl", false,
			69.5f, -87.6f, 43.1f, -123.4f, 99.6f, 88.1f, 1500 ),
		new( "classic_car_02", "Vintage Sedan", "models/props_vehicles/classic_car_02_model.vmdl", true,
			59.8f, -91.9f, 47.8f, -153.1f, 125.9f, 84f, 1600 ),
		new( "classic_truck_01", "Delivery Truck", "models/props_vehicles/classic_truck_01.vmdl", false,
			80.2f, -87.5f, 41.8f, -151.6f, 119.7f, 162.4f, 4500, 20, 22 ),
		new( "cab", "Cab", "models/props_vehicles/vehicle_cab_01a.vmdl", false,
			103.4f, -77.3f, 52f, -145.7f, 159.9f, 105f, 1900 ),
		new( "sedan", "Sedan", "models/props_vehicles/vehicle_sedan_01a.vmdl", false,
			103.6f, -76.8f, 52f, -145.7f, 159.9f, 104.8f, 1900 ),
		new( "sedan_derelict", "Wrecked Sedan", "models/props_vehicles/vehicle_sedan_derelict_01a.vmdl", false,
			83.4f, -73.7f, 54.5f, -146f, 165.2f, 94.4f, 1800 ),
		new( "taxi", "Taxi", "models/props_vehicles/vehicle_taxi01a.vmdl", false,
			101.3f, -72.1f, 45.6f, -136.1f, 162.1f, 103.8f, 1900 ),
		new( "hearse", "Hearse", "models/props_vehicles/vehicle_hearse01a.vmdl", false,
			113.1f, -74.1f, 43.3f, -153.9f, 177.4f, 95.8f, 2200 ),

		// Work vehicles. The mini trucks are the little kei vans; the 03's measurements come from its
		// breakable variant's wheel attachments.
		new( "kei_truck_01", "Kei Truck 01", "models/props_vehicles/mini_truck_01.vmdl", false,
			15.8f, -22.1f, 14.9f, -45f, 36.3f, 80.6f, 750, 9, 10 ),
		new( "kei_truck_02", "Kei Truck 02", "models/props_vehicles/mini_truck_02.vmdl", false,
			30.4f, -21f, 15.5f, -48.3f, 40.1f, 83.3f, 750, 9, 10 ),
		new( "kei_truck_03", "Kei Truck 03", "models/props_vehicles/mini_truck_03.vmdl", true,
			38.4f, -65.9f, 38.6f, -89.2f, 99.2f, 118.5f, 1100, 13, 14 ),
		new( "flatbed_truck", "Flatbed Truck", "models/props_vehicles/large_truck_01.vmdl", false,
			40.7f, -84.8f, 40.1f, -114.7f, 86.1f, 118.6f, 9000, 15, 12 ),
		new( "cargo_truck", "Cargo Truck", "models/props_vehicles/vehicle_cargo_truck.vmdl", false,
			228.7f, -69.7f, 49.8f, -192.8f, 285.7f, 260.1f, 11000, 22, 22 ),
		new( "fuel_truck", "Fuel Truck", "models/props_vehicles/vehicle_tanker_truck01.vmdl", false,
			126f, -126f, 49.4f, -212.3f, 184.4f, 159.9f, 13000, 22, 22 ),
		new( "oil_truck", "Oil Truck", "models/props_vehicles/oil_truck_01.vmdl", false,
			90.5f, -152f, 48f, -227.2f, 137.5f, 173.8f, 12000, 22, 22 ),
		new( "bus", "Bus", "models/props_vehicles/vehicle_bus.vmdl", false,
			126.5f, -151.9f, 55.5f, -263.5f, 251.7f, 183.3f, 12000, 22, 26 ),
	];

	internal static IEnumerable<Vehicle> Catalog => Vehicles;

	internal static void Build( Vehicle vehicle )
	{
		var root = new GameObject( false, vehicle.Title );
		GameObject Child( string name, Vector3 position )
		{
			var child = new GameObject( root, true, name );
			child.LocalPosition = position;
			return child;
		}

		// A centred wheelbase distributes the load evenly between the two axles.
		var offset = -(vehicle.Front + vehicle.Rear) * 0.5f;
		var halfBase = (vehicle.Front - vehicle.Rear) * 0.5f;
		var visual = Child( "Body", new Vector3( offset, 0, 0 ) );
		visual.LocalRotation = Rotation.FromYaw( vehicle.Flip ? 180 : 0 );
		var renderer = visual.Components.Create<ModelRenderer>();

		var chassis = root.Components.Create<BoxCollider>();
		chassis.Center = new Vector3( (vehicle.Nose + vehicle.Tail) * 0.5f + offset, 0, 26 );
		chassis.Scale = new Vector3( vehicle.Nose - vehicle.Tail - 8, vehicle.TrackHalf * 2 + 6, 36 );
		var cabin = root.Components.Create<BoxCollider>();
		cabin.Center = new Vector3( -12, 0, (vehicle.Roof + 42) * 0.5f );
		cabin.Scale = new Vector3( halfBase * 1.5f, 64, vehicle.Roof - 46 );
		var body = root.Components.Create<Rigidbody>();
		body.MassOverride = vehicle.Mass;
		body.OverrideMassCenter = true;
		// Low and centred keeps the tall bodies from tipping; the mass-proportional suspension does the rest.
		body.MassCenterOverride = new Vector3( 0, 0, MathF.Min( 21, vehicle.Roof * 0.35f ) );
		body.EnhancedCcd = true;

		var seat = root.Components.Create<BaseChair>();
		seat.SeatPosition = Child( "Driver", new Vector3( -8, 15, 12 ) );
		seat.EyePosition = Child( "Eyes", new Vector3( -10, 15, Math.Min( 56, vehicle.Roof - 6 ) ) );
		seat.ExitPoints =
		[
			Child( "Left exit", new Vector3( 0, vehicle.TrackHalf + 42, 8 ) ),
			Child( "Right exit", new Vector3( 0, -(vehicle.TrackHalf + 42), 8 ) ),
			Child( "Rear exit", new Vector3( vehicle.Tail + offset - 36, 0, 8 ) ),
		];
		seat.SitHeight = 0.115f;
		seat.TooltipTitle = "Drive";
		seat.TooltipIcon = "directions_car";
		var rig = root.Components.Create<MountedVehicleRig>();
		rig.Body = renderer;
		rig.BodyPath = global::Deadlock.DeadlockMounts.Path( vehicle.ModelPath );
		rig.HalfWheelbase = halfBase;
		rig.HalfTrack = vehicle.TrackHalf;
		rig.FrontMountHeight = vehicle.FrontMount;
		rig.RearMountHeight = vehicle.RearMount;
		rig.FrontWheelRadius = vehicle.FrontWheel;
		rig.RearWheelRadius = vehicle.RearWheel;
		rig.AttachControls( seat );
		root.Enabled = true;
	}
}

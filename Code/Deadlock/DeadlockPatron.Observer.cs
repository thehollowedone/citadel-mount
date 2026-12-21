using System;

namespace Deadlock;

/// <summary>
/// The view the unit data places over a patron's first-pool death: an origin above and behind the patron, the
/// phase's pitch, and the unit's rotate speed for an orbit. Nothing in the data says who watches, so this view
/// is off unless a machine turns it on, and off leaves every player's camera as it was.
///
/// The view is a camera modifier, the mechanism <see cref="HeroPossession"/> uses: it shapes the composed view
/// and writes nothing back to the camera, so the frame the beat ends, the setting goes off, the patron leaves or
/// the local hero dies or is played, the view is again whatever was shaping it.
/// </summary>
public sealed partial class DeadlockPatron : ICameraModifier
{
	/// <summary>Whether this machine watches the patron's dying beat from the unit's observer camera.</summary>
	[Property] public bool PatronObserverCamera { get; set; } = false;

	// Above the possession camera at 100, so a played hero keeps the shot: the guard below yields to the
	// possession rather than the order deciding it.
	int ICameraModifier.CameraOrder => 150;

	private sealed record Witness( Vector3 Origin, float Pitch, float Rotate );

	private static Witness witness;

	// The dying beat is the phase-one sequence TickTransition times (m_flPhase1DyingBegin, Drop, Wait,
	// TransformUp), and the observer fields carry its prefix. The phase-two pair (m_vPhase2ObserverOrigin,
	// m_flPhase2ObserverPitch) has no window in this mount: the hit that empties a phase-two pool is the round's
	// end, which DeadlockLaneRoutes.ObjectiveDown settles at Stage.Patron by writing Winner and RoundLive = false.
	private static Witness WitnessFor
	{
		get
		{
			if ( witness is not null ) return witness;
			var unit = DeadlockVData.Find( "scripts/npc_units.vdata" )?.Get( "npc_boss_tier3" );
			// A vector field's three values are read by index; the reader keeps no float array for it.
			if ( unit?.GetSubCollection( "m_vPhase1ObserverOrigin" ) is not { Count: 3 } origin )
				return null;
			float pitch = unit.GetFloatProperty( "m_flPhase1ObserverPitch", 0 );
			float rotate = unit.GetFloatProperty( "m_flRotateSpeed", 0 );
			if ( !float.IsFinite( pitch ) || pitch is <= 0 or >= 90 )
				return null;
			var at = new Vector3( (float)origin[0], (float)origin[1], (float)origin[2] );
			if ( !float.IsFinite( at.LengthSquared ) || at.IsNearZeroLength )
				return null;
			witness = new Witness( at, pitch, float.IsFinite( rotate ) ? rotate : 0 );
			return witness;
		}
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !PatronObserverCamera || Application.IsDedicatedServer || Scene.IsEditor )
			return;
		if ( Target is not { IsValid: true, Active: true } target || !target.Transforming )
			return;
		if ( LocalViewer() is not { } hero || hero.KnockedOut )
			return;
		// A played hero's shot belongs to the possession, whose own camera reads the pawn's eye angles.
		if ( hero.GetComponent<HeroPossession>() is { IsPossessed: true } )
			return;
		// The camera the local hero's own view is written to; every other camera is somebody else's render.
		if ( (camera != Scene.Camera && camera != hero.Camera) || WitnessFor is not { } watch )
			return;

		// The origin is the unit's own vector, read in the patron's frame, and the round clock turns it. The pitch
		// is the unit's, not the one the origin's height alone implies.
		var offset = target.WorldRotation * (Rotation.FromYaw( Time.Now * watch.Rotate ) * watch.Origin);
		var eye = target.WorldPosition + offset;
		var flat = (target.WorldPosition - eye).WithZ( 0f );
		if ( flat.IsNearZeroLength )
			return;
		float pitch = watch.Pitch * MathF.PI / 180f;
		view.Position = eye;
		view.Rotation = Rotation.LookAt( flat.Normal * MathF.Cos( pitch ) - Vector3.Up * MathF.Sin( pitch ) );
	}

	private DeadlockSceneList<DeadlockHero> viewers;

	// The hero this machine looks through, by the death camera's rule, so the two views never disagree about
	// whose camera they are shaping. The list rescans on its own cadence; an empty answer here only means the
	// view starts late, since nothing is written back to be undone.
	DeadlockHero LocalViewer()
	{
		viewers ??= new( Scene, .25f );
		var found = viewers.Items;
		for ( var i = 0; i < found.Count; i++ )
			if ( found[i].IsValid() && found[i].Active && found[i].IsLocalPlayerPawn ) return found[i];
		return null;
	}
}

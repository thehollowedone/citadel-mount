namespace Deadlock;

public sealed partial class DeadlockEncounters
{
	private PlayerController flashlightOwner;
	private SpotLight flashlight;
	private bool suppressedBodyShadow;
	private float nextFlashlightLookup;

	private void UpdateFlashlightShadows()
	{
		if ( !flashlightOwner.IsValid() || !fitted.Contains( flashlightOwner ) || !flashlightOwner.Active
			|| flashlightOwner.IsProxy || flashlightOwner.WorldScale != FittedScale || !flashlight.IsValid() )
		{
			RestoreFlashlightShadows();
			if ( fitted.Count == 0 || Time.Now < nextFlashlightLookup ) return;
			nextFlashlightLookup = Time.Now + 0.2f;
			var type = Game.TypeLibrary.GetType<Component>( "PlayerFlashlight" );
			if ( type is null ) return;
			foreach ( var pc in fitted )
			{
				if ( !pc.IsValid() || !pc.Active || pc.IsProxy || pc.WorldScale != FittedScale ) continue;
				var control = pc.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InDescendants );
				if ( !control.IsValid() ) continue;
				var spot = control.GetComponent<SpotLight>( true );
				if ( !spot.IsValid() ) continue;
				flashlightOwner = pc;
				flashlight = spot;
				break;
			}
			if ( !flashlight.IsValid() ) return;
		}

		// The stock light follows the eyes. The invisible, scaled body can block it when looking down.
		// Keep world shadows and visible bodies intact, including in third person.
		if ( flashlight.Active && flashlight.Shadows && !flashlightOwner.ThirdPerson && flashlightOwner.HideBodyInFirstPerson )
		{
			if ( !flashlightOwner.CastShadowsInFirstPerson ) return;
			flashlightOwner.CastShadowsInFirstPerson = false;
			suppressedBodyShadow = true;
		}
		else if ( suppressedBodyShadow )
		{
			flashlightOwner.CastShadowsInFirstPerson = true;
			suppressedBodyShadow = false;
		}
	}

	private void RestoreFlashlightShadows()
	{
		if ( suppressedBodyShadow && flashlightOwner.IsValid() )
			flashlightOwner.CastShadowsInFirstPerson = true;
		suppressedBodyShadow = false;
		flashlightOwner = null;
		flashlight = null;
	}
}

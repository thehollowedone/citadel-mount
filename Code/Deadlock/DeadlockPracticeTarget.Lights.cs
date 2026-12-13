using System;
using System.Globalization;

namespace Deadlock;

public sealed partial class DeadlockPracticeTarget
{
	private ShrineLight mainLight, fillLight;

	/// <summary>Bind a mode's local light to the matching shrine output. Compiled map lights have separate GPU rows.</summary>
	public bool BindShrineLight( DeadlockEntity receiver )
	{
		if ( !receiver.IsValid() || receiver.Scene != Scene || string.IsNullOrEmpty( receiver.TargetName ) ||
			receiver.GameObject.Tags.Has( DeadlockParticleLights.MapLightTag ) ||
			receiver.GetComponent<Light>( true ) is not { } light || light is not (SpotLight or PointLight) ||
			GetComponent<DeadlockEntity>() is not { Classname: "destroyable_building" } source ) return false;

		bool Has( string input, string parameter ) => source.Outputs.Any( o =>
			o.Output == "OnDestroyed" && o.Input == input && o.Parameter == parameter &&
			o.Delay == 0 && o.TimesToFire == -1 && string.Equals( o.Target, receiver.TargetName, StringComparison.OrdinalIgnoreCase ) );
		bool fill = Has( "Disable", "0" ) && Has( "SetFogStrength", "-5" );
		if ( fill == Has( "SetBrightness", "0" ) ) return false;

		// The light2 format uses stops. Preserve the light's tint and scale when setting exposure to zero.
		bool exposure = receiver.Classname is "light_barn" or "light_rect" or "light_omni2";
		float factor = 0;
		if ( exposure )
		{
			if ( !float.TryParse( receiver.Get( fill ? "fogscale" : "brightness", fill ? "1" : "0" ),
				NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) || !float.IsFinite( value ) ||
				(fill ? value < 0 : MathF.Abs( value ) > 32) ) return false;
			factor = fill ? value / 32f : MathF.Pow( 2, -value );
		}
		ref var slot = ref (fill ? ref fillLight : ref mainLight);
		if ( slot?.Source == light ) return true;
		slot?.Apply( false );
		slot = new ShrineLight( light, fill, factor );
		slot.Apply( Active && Capacity > 0 && DamageTaken >= TotalHealth );
		return true;
	}

	private void SetShrineLights( bool down )
	{
		mainLight?.Apply( down );
		fillLight?.Apply( down );
	}

	private sealed class ShrineLight( Light light, bool fill, float factor )
	{
		public Light Source => light;
		private bool applied, enabled;
		private Color color;
		private float fog;

		public void Apply( bool down )
		{
			if ( applied == down || !light.IsValid() ) return;
			applied = down;
			if ( down )
			{
				enabled = light.Enabled;
				fog = light.FogStrength;
				color = light.LightColor;
			}
			if ( fill )
			{
				light.FogStrength = down ? factor : fog;
				light.Enabled = !down && enabled;
			}
			else light.LightColor = down ? color * factor : color;
		}
	}
}

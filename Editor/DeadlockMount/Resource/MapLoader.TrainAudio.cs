using Deadlock;
using System;

namespace Sandbox.Mounting.Deadlock;

internal sealed partial class MapLoader
{
	// Return only the event points now driven by the train. The start-on-spawn bed must not play twice.
	private HashSet<GameObject> BuildTrainAudio( List<(MapEntity Entity, GameObject GameObject)> entities )
	{
		const string prefix = "Hideout.Model.Train.";
		var handled = new HashSet<GameObject>();
		DeadlockTrainAudio audio = null;
		foreach ( var (entity, point) in entities )
		{
			if ( entity.Classname != "snd_event_point" || entity.GetBool( "StartDisabled" )
				|| entity.GetString( "soundName" ) is not { Length: > 0 } name
				|| !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				continue;

			var train = point.GetComponentInParent<DeadlockTrain>( true );
			if ( !train.IsValid() || !train.Engine.IsValid()
				|| train.Engine.GetComponent<DeadlockEntity>()?.TargetName != entity.GetString( "sourceEntityName" )
				|| FindParticleSound( Host, name ) is not { } source )
				continue;

			audio ??= train.GameObject.Components.Create<DeadlockTrainAudio>();
			audio.Train = train;
			source.Anchor = train.Engine;
			var settings = Host.MapSoundEvents.GetValueOrDefault( name );
			source.FadeIn = settings?.GetFloat( "volume_fade_in" ) ?? 0;
			switch ( name[prefix.Length..] )
			{
				case "Movement.Lp": audio.Movement = source; break;
				case "Start": audio.Start = source; break;
				case "Start.ChooChoo":
					audio.Whistle = source;
					audio.WhistleInterval = settings?.GetFloat( "block_duration", 3 ) ?? 3;
					break;
				case "Stop": audio.Brake = source; break;
				case "Stop.Crossing.Lp": audio.Crossing = source; break;
				default: continue;
			}
			handled.Add( point );
		}
		return handled;
	}
}

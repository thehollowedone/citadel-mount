namespace Deadlock.Animation;

/// <summary>
/// A clip event (<c>CNmTaggedSoundEvent</c>) that names an animation tag rather than a sound event: the tag says
/// what the clip is doing ("footstep", "jumpland", "reload_mid") and the unit's tagged-sound table says which of
/// its events that plays, so the same clip sounds like Abrams on Abrams and like Haze on Haze.
/// </summary>
public sealed class TaggedSoundEvent : SoundEvent
{
	public TaggedSoundEvent( KVObject data ) : base( data )
	{
		Tag = data.GetStringProperty( "m_name", string.Empty ) ?? string.Empty;
	}

	/// <summary>The tag the clip names, resolved through <see cref="DeadlockTaggedSounds"/>.</summary>
	public string Tag { get; }
}

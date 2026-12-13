using System;

namespace Deadlock;

/// <summary>Restores missing health while a living Sandbox player touches a spawn-room brush.</summary>
[Hide]
public sealed partial class DeadlockRegenerationZone : Component
{
	[Property] public ModelCollider Volume { get; set; }

	// Neither map specifies a rate. Give practice players a ten-second refill from empty.
	private const float RefillSeconds = 10f;
	private readonly List<Collider> contacts = [];
	private readonly HashSet<PlayerController> visited = [];

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || IsProxy || !Volume.IsValid() || !Volume.Active ||
			!Volume.IsTrigger ) return;
		var step = Math.Clamp( Time.Delta, 0f, .25f ) / RefillSeconds;
		if ( !(step > 0) ) return;

		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Health < hero.MaxHealth && hero.TouchesVolume( Volume ) ) hero.Heal( hero.MaxHealth * step );
		if ( Game.TypeLibrary.GetType<Component>( "Player" ) is not { } type ) return;
		Volume.GetTouching( contacts );
		foreach ( var collider in contacts )
		{
			if ( !collider.IsValid() || collider.IsTrigger ||
				collider.GetComponentInParent<PlayerController>() is not { Active: true } player ||
				!visited.Add( player ) || !player.GameObject.Tags.Has( "player" ) ||
				!player.Body.IsValid() || player.Body.Tags.Has( "noclip" ) ) continue;

			var pawn = player.GameObject.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf );
			if ( !DeadlockFloatingHealth.ReadHealth( pawn, out var hp, out var maximum ) ) continue;
			type.GetProperty( "Health" ).SetValue( pawn, Math.Min( maximum, hp + maximum * step ) );
		}
		contacts.Clear();
		visited.Clear();
	}
}

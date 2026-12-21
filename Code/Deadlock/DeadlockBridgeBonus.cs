using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockBridgeBonus : Component
{
	[Property] public GameObject Pawn { get; set; }
	[Property] public DeadlockBridge.Item Spec { get; set; }
	[Property] public float Minute { get; set; }
	private Component player;
	private DeadlockHero hero;
	private PlayerController controller;
	private DeadlockStore store;
	private float sprintBonus;
	private bool sprintApplied;
	private GameObject gained, buff;
	private float elapsed, speed, boostedSpeed, maximum, boostedMax;
	private SoundHandle punch, claim;

	// An item can be equipped or removed while the temporary boost is live.
	internal void ShiftBase( float hp, float sprint )
	{
		if ( player.IsValid() ) { maximum += hp; boostedMax += hp; }
		if ( controller.IsValid() ) { speed += sprint; boostedSpeed += sprint; }
	}

	public float Value( string name ) => Spec.Value( name, Minute );
	public static float For( GameObject pawn, string stat )
	{
		foreach ( var effect in pawn.Scene.GetAllComponents<DeadlockBridgeBonus>() )
			if ( effect.Active && effect.Pawn == pawn && effect.Value( stat ) is > 0 and var amount ) return amount;
		return 0;
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor || !Pawn.IsValid() || Spec == null ) return;
		if ( !Application.IsDedicatedServer )
		{
			punch = DeadlockMapAudio.PlayAt( Spec.Punch, WorldPosition );
			claim = DeadlockMapAudio.PlayAt( Spec.Claim, Pawn, Pawn.WorldPosition );
			gained = Attach( Spec.Gained, true );
			buff = Attach( Spec.Buff, false );
		}
		if ( Pawn.GetComponent<PlayerController>() is { IsProxy: false } pc && Value( "MODIFIER_VALUE_SPRINT_SPEED_BONUS" ) is > 0 and var boost )
		{
			controller = pc;
			store = Scene.GetAllComponents<DeadlockStore>().FirstOrDefault( s => s.Active );
			sprintBonus = boost;
			UpdateSprint();
		}
		if ( Networking.IsHost && Pawn.GetComponent<DeadlockHero>() is { Active: true } mounted )
		{
			hero = mounted;
			if ( Value( "MODIFIER_VALUE_HEALTH_MAX" ) is > 0 and var bonus ) hero.SetHealthBonus( bonus );
			return;
		}
		if ( Networking.IsHost && Value( "MODIFIER_VALUE_HEALTH_MAX" ) is > 0 and var extra &&
			Game.TypeLibrary.GetType<Component>( "Player" ) is { } type &&
			Pawn.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf ) is { } target &&
			type.GetProperty( "MaxHealth" )?.GetValue( target ) is float max &&
			type.GetProperty( "Health" )?.GetValue( target ) is float hp && hp > 0 && max > 0 )
		{
			player = target;
			maximum = max;
			type.GetProperty( "MaxHealth" ).SetValue( player, boostedMax = maximum + extra );
			type.GetProperty( "Health" ).SetValue( player, Math.Min( boostedMax, hp + extra ) );
		}
	}

	private GameObject Attach( string path, bool burst )
	{
		// CP1 selects a sheet on the station only. On the claim beam it is
		// a moving world-space endpoint, never the sheet number near (0,0,0).
		var go = DeadlockBridge.Effect( path, burst ? WorldPosition : Pawn.WorldPosition, Spec );
		if ( go.GetComponent<DeadlockParticleEffect>( true ) is { } effect )
		{
			effect.ControlPointValues.RemoveAll( cp => cp.ControlPoint == 1 );
			if ( burst )
			{
				var end = new GameObject( Pawn, true, "Bridge reward anchor" );
				end.NetworkMode = NetworkMode.Never;
				end.LocalPosition = Vector3.Up * 36;
				recipient = end;
				effect.ControlPoints = [go, end];
			}
			else effect.ControlPoints = [Pawn];
		}
		go.Enabled = true;
		return go;
	}

	private GameObject recipient;

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		elapsed += Time.Delta;
		if ( !Pawn.IsValid() || !Pawn.Enabled || Spec == null || elapsed >= Spec.Duration || (hero.IsValid() && hero.KnockedOut) ||
			(player.IsValid() && Game.TypeLibrary.GetType<Component>( "Player" )?.GetProperty( "Health" )?.GetValue( player ) is float hpNow && hpNow <= 0) )
		{
			if ( Networking.IsHost ) Retire();
			return;
		}
		UpdateSprint();
		if ( elapsed >= 2 )
		{
			if ( gained.IsValid() ) gained.Destroy();
			if ( recipient.IsValid() ) recipient.Destroy();
		}
		if ( buff.IsValid() ) buff.WorldPosition = Pawn.WorldPosition;
		if ( hero.IsValid() ) hero.Heal( Time.Delta * Value( "MODIFIER_VALUE_HEALTH_REGEN_PER_SECOND" ) );
		if ( !player.IsValid() ) return;
		if ( DeadlockFloatingHealth.ReadHealth( player, out var hp, out var max ) )
			Game.TypeLibrary.GetType<Component>( "Player" ).GetProperty( "Health" ).SetValue( player,
				Math.Min( max, hp + Time.Delta * Value( "MODIFIER_VALUE_HEALTH_REGEN_PER_SECOND" ) ) );
	}

	internal void Retire()
	{
		GameObject.Enabled = false;
		GameObject.Destroy();
	}

	private void UpdateSprint()
	{
		if ( !controller.IsValid() ) return;
		bool enabled = !store.IsValid() || !store.Active || !store.InCombat( Pawn );
		if ( enabled == sprintApplied ) return;
		if ( enabled )
		{
			speed = controller.RunSpeed;
			controller.RunSpeed = boostedSpeed = speed + sprintBonus;
		}
		else if ( controller.RunSpeed == boostedSpeed ) controller.RunSpeed = speed;
		sprintApplied = enabled;
	}

	protected override void OnDisabled()
	{
		if ( hero.IsValid() && Spec != null && Value( "MODIFIER_VALUE_HEALTH_MAX" ) > 0 ) hero.SetHealthBonus( 0 );
		hero = null;
		if ( sprintApplied && controller.IsValid() && controller.RunSpeed == boostedSpeed ) controller.RunSpeed = speed;
		sprintApplied = false;
		controller = null;
		store = null;
		if ( player.IsValid() && Game.TypeLibrary.GetType<Component>( "Player" ) is { } type &&
			type.GetProperty( "MaxHealth" )?.GetValue( player ) is float max && max == boostedMax )
		{
			type.GetProperty( "MaxHealth" ).SetValue( player, maximum );
			if ( type.GetProperty( "Health" )?.GetValue( player ) is float hp && hp > maximum )
				type.GetProperty( "Health" ).SetValue( player, maximum );
		}
		if ( gained.IsValid() ) gained.Destroy();
		if ( recipient.IsValid() ) recipient.Destroy();
		if ( buff.IsValid() ) buff.Destroy();
		punch?.Stop( 0 );
		claim?.Stop( 0 );
	}
}

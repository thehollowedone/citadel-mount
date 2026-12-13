using System;

namespace Deadlock;

[Hide]
public sealed partial class DeadlockTeamStation : Component
{
	[Property] public DeadlockEncounters Practice { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Reach { get; set; }
	[Property] public float Expiration { get; set; }
	[Property] public float Respawn { get; set; }
	[Property] public float LabelHeight { get; set; }
	[Property] public float Sheet { get; set; }
	[Property] public Vector3 Tint { get; set; }
	[Property] public string Ambient { get; set; }
	[Property] public string Gained { get; set; }
	[Property] public DeadlockMapAudioSource Spawn { get; set; }
	[Property] public DeadlockMapAudioSource Hum { get; set; }
	[Property] public DeadlockMapAudioSource Punch { get; set; }
	[Property] public DeadlockMapAudioSource Claim { get; set; }

	private readonly Dictionary<Guid, GameObject> members = [];
	private readonly HashSet<Guid> reversed = [];
	private readonly List<Guid> departed = [];
	private DeadlockTeamPickup pickup;
	private GameObject burst;
	private SoundHandle punch, claim;
	private float poll, due, expires, retire;
	private bool eligible;

	private static Guid Member( GameObject go ) => go.Network.Owner?.Id ?? go.Id;
	public bool Switched( GameObject player ) => player.IsValid() && reversed.Contains( Member( player ) );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Practice.IsValid() || !Practice.Training ) return;
		if ( burst.IsValid() && (retire -= Time.Delta) <= 0 ) burst.Destroy();
		if ( !Practice.Active ) { ResetStation(); return; }
		if ( Time.Now >= poll )
		{
			poll = Time.Now + .2f;
			RefreshMembers();
		}
		if ( !eligible ) return;
		if ( pickup.IsValid() )
		{
			if ( Time.Now >= expires ) Despawn();
		}
		else if ( (due -= Time.Delta) <= 0 ) Drop();
	}

	// The Hideout lobby event waits five seconds before testing member count > 1.
	private void RefreshMembers()
	{
		members.Clear();
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			if ( pc.Active && pc.GameObject.Tags.Has( "player" ) ) members.TryAdd( Member( pc.GameObject ), pc.GameObject );
		foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
			if ( hero.Active ) members.TryAdd( Member( hero.GameObject ), hero.GameObject );

		foreach ( var id in reversed )
		{
			if ( members.TryGetValue( id, out var player ) )
			{
				Practice.RefreshSide( id, player );
				continue;
			}
			if ( Networking.IsActive && Connection.All.Any( c => c.Id == id ) ) continue;
			departed.Add( id );
			Practice.ChangeSide( id, null, false );
		}
		foreach ( var id in departed ) reversed.Remove( id );
		departed.Clear();
		var enough = (Networking.IsActive ? Connection.All.Count : members.Count) > 1;
		if ( enough == eligible ) return;
		eligible = enough;
		if ( eligible ) due = 5;
		else Despawn();
	}

	private void Drop()
	{
		due = Respawn;
		var go = new GameObject( false, "Change practice team" ) { WorldPosition = WorldPosition };
		go.NetworkMode = NetworkMode.Object;
		go.Network.SetOwnerTransfer( OwnerTransfer.Fixed );
		go.Components.Create<SphereCollider>().Radius = Radius;
		go.Components.Create<Rigidbody>().MotionEnabled = false;
		var token = go.Components.Create<DeadlockTeamPickup>();
		token.Station = this;
		token.Spawn = Spawn;
		token.Hum = Hum;
		if ( Effect( go, Ambient ) is { } ambient )
		{
			ambient.ControlPointValues = [
				new DeadlockControlPointValue { ControlPoint = 1, Value = new Vector3( Sheet, 0, 0 ) },
				new DeadlockControlPointValue { ControlPoint = 60, Value = Tint }
			];
		}
		var label = new GameObject( go, true, "Change team" );
		label.LocalPosition = Vector3.Up * LabelHeight;
		label.LocalScale = Vector3.One * .18f;
		var text = label.Components.Create<TextRenderer>();
		text.Billboard = TextRenderer.BillboardMode.Always;
		text.TextScope = new TextRendering.Scope( "Melee to change team", new Color( 1, .65f, .32f ), 32 );
		if ( Networking.IsActive && !go.NetworkSpawn( true, null ) ) { go.Destroy(); return; }
		pickup = token;
		expires = Time.Now + Expiration;
		go.Enabled = true;
	}

	private static DeadlockParticleEffect Effect( GameObject go, string path )
	{
		if ( string.IsNullOrEmpty( path ) || DeadlockParticleSystem.Load( path ) is not { } fx ) return null;
		var effect = go.Components.Create<DeadlockParticleEffect>();
		effect.Particle = fx;
		return effect;
	}

	internal bool Collect( DeadlockTeamPickup token, GameObject player, Vector3 origin )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Active || !eligible || !Practice.IsValid() || !Practice.Active ||
			!Practice.Training || !token.IsValid() || pickup != token || !token.Active || Time.Now >= expires ||
			!player.IsValid() || player.Scene != Scene || !(origin.DistanceSquared( WorldPosition ) <= Reach * Reach) ) return false;
		var id = Member( player );
		if ( !members.TryGetValue( id, out var pawn ) || pawn != player ) return false;
		var trace = Scene.Trace.Ray( origin, WorldPosition ).IgnoreGameObjectHierarchy( player )
			.IgnoreGameObjectHierarchy( token.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.StartedSolid || trace.Hit ) return false;
		Despawn();
		var reverse = reversed.Add( id );
		if ( !reverse ) reversed.Remove( id );
		Practice.ChangeSide( id, player, reverse );
		punch?.Stop( .05f );
		claim?.Stop( .05f );
		punch = DeadlockMapAudio.PlayAt( Punch, WorldPosition );
		claim = DeadlockMapAudio.PlayAt( Claim, origin );
		if ( burst.IsValid() ) burst.Destroy();
		burst = new GameObject( false, "Team changed" ) { WorldPosition = origin };
		if ( Effect( burst, Gained ) is { } gained ) gained.ControlPoints = [player];
		burst.Enabled = true;
		retire = 2;
		return true;
	}

	private void Despawn()
	{
		if ( pickup.IsValid() )
		{
			pickup.GameObject.Enabled = false;
			pickup.GameObject.Destroy();
		}
		pickup = null;
		due = Respawn;
	}

	private void ResetStation()
	{
		Despawn();
		eligible = false;
		poll = 0;
		if ( Practice.IsValid() )
			foreach ( var id in reversed ) Practice.ChangeSide( id, null, false );
		reversed.Clear();
		members.Clear();
		if ( burst.IsValid() ) burst.Destroy();
		punch?.Stop( 0 );
		claim?.Stop( 0 );
	}

	protected override void OnDisabled() => ResetStation();
}

[Hide]
public sealed partial class DeadlockTeamPickup : Component, Component.IDamageable
{
	internal DeadlockTeamStation Station { get; set; }
	internal DeadlockBridge Bridge { get; set; }
	[Property] public DeadlockMapAudioSource Spawn { get; set; }
	[Property] public DeadlockMapAudioSource Hum { get; set; }
	private SoundHandle spawn, hum;
	private float retry;

	protected override void OnEnabled()
	{
		spawn = DeadlockMapAudio.PlayAt( Spawn, WorldPosition );
		if ( spawn is not null ) spawn.DistanceAttenuation = true;
		retry = 0;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || hum is { IsPlaying: true } || Time.Now < retry ) return;
		retry = Time.Now + 2;
		hum = DeadlockMapAudio.PlayAt( Hum, WorldPosition );
		if ( hum is not null ) hum.DistanceAttenuation = true;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !hit.Attacker.IsValid() || !hit.Tags.Has( "melee" ) || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ||
			hit.Attacker.GetComponentInParent<PlayerController>() is not { Active: true } pc ||
			!pc.Body.IsValid() || pc.Body.Tags.Has( "noclip" ) ) return;
		Collect( pc.GameObject, pc.EyePosition );
	}

	private bool Collect( GameObject pawn, Vector3 origin ) => Bridge.IsValid()
		? Bridge.Collect( this, pawn, origin )
		: Station.IsValid() && Station.Collect( this, pawn, origin );

	internal bool TryPunch( DeadlockHero hero, Vector3 direction )
	{
		if ( !hero.Active ) return false;
		var chest = hero.WorldPosition + Vector3.Up * (hero.StandingHeight * .6f);
		return direction.Dot( (WorldPosition - chest).Normal ) >= .65f && Collect( hero.GameObject, chest );
	}

	protected override void OnDisabled()
	{
		spawn?.Stop( 0 );
		hum?.Stop( 0 );
	}
}

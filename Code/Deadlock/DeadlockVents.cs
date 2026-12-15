using System;

namespace Deadlock;

/// <summary>Map-owned membership for overlapping steam vents. Sight decisions never alter faction relationships.</summary>
[Hide]
public sealed partial class DeadlockVents : Component, Component.IDamageable.IEvents
{
	[Property] public List<Collider> Cover { get; set; } = [];
	[Property] public List<Collider> Steam { get; set; } = [];
	[Property] public float HideTime { get; set; }
	[Property] public float Linger { get; set; }
	[Property] public float RevealTime { get; set; }
	[Property] public float Regen { get; set; }
	[Property] public float RegenPercent { get; set; }
	[Property] public float StaminaPercent { get; set; }
	[Property] public DeadlockMapAudioSource Enter { get; set; }
	[Property] public DeadlockMapAudioSource Exit { get; set; }
	[Property] public bool PauseRecovery { get; set; }
	[Property] public float GravityFactor { get; set; } = 1;
	[Property] public float SteamHide { get; set; }
	[Property] public float SteamReveal { get; set; }

	/// <summary>A team mode supplies the hostile relationship for the separate enemy-only steam brush.</summary>
	public Func<GameObject, Collider, bool> IsEnemy { get; set; }

	private sealed class Contact
	{
		public readonly List<Collider> Brushes = [];
		public float Entered, Until, RevealedUntil;
		public SoundHandle Voice;
		public Rigidbody Body;
		public float InitialGravity, AppliedGravity;

		public void Restore()
		{
			if ( Body.IsValid() && Body.GravityScale == AppliedGravity ) Body.GravityScale = InitialGravity;
			Body = null;
		}
	}

	private readonly Dictionary<GameObject, Contact> sheltered = [], affected = [];
	private readonly List<Collider> touching = [];
	private readonly List<GameObject> departed = [];
	private readonly List<SoundHandle> fading = [];
	private float nextCheck, clock;
	private readonly List<DeadlockHero> heroes = [];

	private static bool Eligible( GameObject go ) => go.IsValid() && go.Active &&
		(go.GetComponent<DeadlockHero>() is { Active: true, KnockedOut: false } ||
		 (go.GetComponent<PlayerController>() is { Active: true } pc && pc.Body.IsValid() && !pc.Body.Tags.Has( "noclip" )));

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		clock = Time.Now;
		if ( clock >= nextCheck )
		{
			nextCheck = Time.Now + .05f;
			fading.RemoveAll( x => !x.IsPlaying );
			heroes.Clear();
			foreach ( var hero in Scene.GetAllComponents<DeadlockHero>() )
				if ( hero.Active ) heroes.Add( hero );
			Scan( Cover, sheltered, false );
			Scan( Steam, affected, true );
			if ( !Application.IsDedicatedServer ) UpdateVisibility();
			heroes.Clear();
		}
		if ( localStatus != null && Scene.Camera.IsValid() && GetComponent<DeadlockStore>()?.CoversHud != true )
			Scene.Camera.Hud.DrawText( localStatus, 16, new Color( .66f, .98f, .86f ),
				new Vector2( Screen.Width * .5f, Screen.Height * .62f ), TextFlag.Center );
		if ( !Networking.IsHost || sheltered.Count == 0 ) return;
		var type = Game.TypeLibrary.GetType<Component>( "Player" );
		foreach ( var (go, contact) in sheltered )
		{
			if ( contact.Brushes.Count == 0 || !Eligible( go ) ) continue;
			if ( go.GetComponent<DeadlockHero>() is { Active: true } hero )
			{
				hero.Heal( (Regen + hero.MaxHealth * RegenPercent * .01f) * Time.Delta );
				continue;
			}
			if ( type is null ) continue;
			var player = go.Components.Get( type.TargetType, FindMode.Enabled | FindMode.InSelf );
			if ( !DeadlockFloatingHealth.ReadHealth( player, out var hp, out var max ) ) continue;
			var amount = (Regen + max * RegenPercent * .01f) * Time.Delta;
			type.GetProperty( "Health" ).SetValue( player, Math.Min( max, hp + amount ) );
		}
	}

	private void Scan( List<Collider> volumes, Dictionary<GameObject, Contact> occupants, bool hostile )
	{
		foreach ( var contact in occupants.Values ) contact.Brushes.Clear();
		foreach ( var brush in volumes )
		{
			if ( !brush.IsValid() || !brush.Active || !brush.IsTrigger || (hostile && IsEnemy == null) ) continue;
			touching.Clear();
			brush.GetTouching( touching );
			foreach ( var shape in touching )
			{
				if ( !shape.IsValid() || shape.IsTrigger ) continue;
				var pc = shape.GetComponentInParent<PlayerController>();
				if ( pc.IsValid() ) Track( pc.GameObject, pc );
			}
			foreach ( var hero in heroes )
				if ( hero.TouchesVolume( brush ) ) Track( hero.GameObject, null );

			void Track( GameObject go, PlayerController pc )
			{
				if ( !Eligible( go ) || (hostile && !IsEnemy( go, brush )) ) return;
				if ( !occupants.TryGetValue( go, out var contact ) )
				{
					occupants[go] = contact = new Contact { Entered = Time.Now };
					if ( !hostile && !go.IsProxy && !Application.IsDedicatedServer )
						contact.Voice = DeadlockMapAudio.PlayAt( Enter, go.WorldPosition );
				}
				if ( contact.Brushes.Contains( brush ) ) return;
				contact.Brushes.Add( brush );
				contact.Until = Time.Now + (hostile ? 0 : Linger);
				if ( hostile && !contact.Body.IsValid() && pc.IsValid() && !pc.IsProxy && GravityFactor is > 0 and <= 4 )
				{
					contact.Body = pc.Body;
					contact.InitialGravity = pc.Body.GravityScale;
					pc.Body.GravityScale = contact.AppliedGravity = contact.InitialGravity * GravityFactor;
				}
			}
		}
		touching.Clear();
		departed.Clear();
		foreach ( var (go, contact) in occupants )
		{
			if ( contact.Brushes.Count != 0 ) continue;
			if ( !hostile && Eligible( go ) && clock < contact.Until && contact.Until - Linger >= contact.Entered + HideTime ) continue;
			contact.Restore();
			contact.Voice?.Stop( .08f );
			if ( !hostile && go.IsValid() && !go.IsProxy && !Application.IsDedicatedServer &&
				DeadlockMapAudio.PlayAt( Exit, go.WorldPosition ) is { } sound ) fading.Add( sound );
			departed.Add( go );
		}
		foreach ( var go in departed ) occupants.Remove( go );
		departed.Clear();
	}

	public bool Concealed( GameObject pawn, GameObject observer )
	{
		if ( !Active || !Eligible( pawn ) || pawn == observer ) return false;
		return Hidden( sheltered, HideTime ) || Hidden( affected, SteamHide );

		bool Hidden( Dictionary<GameObject, Contact> occupants, float delay )
		{
			if ( !occupants.TryGetValue( pawn, out var contact ) || clock < contact.Entered + delay ||
				clock < contact.RevealedUntil ) return false;
			if ( !observer.IsValid() ) return true;
			var center = observer.WorldPosition + Vector3.Up * 36;
			foreach ( var brush in contact.Brushes )
				if ( brush.IsValid() && brush.Active && brush.FindClosestPoint( center ).DistanceSquared( center ) < 1 ) return false;
			return true;
		}
	}

	internal static bool HiddenFrom( GameObject pawn, GameObject observer )
	{
		if ( !pawn.IsValid() ) return false;
		foreach ( var vents in pawn.Scene.GetAllComponents<DeadlockVents>() )
			if ( vents.Concealed( pawn, observer ) ) return true;
		return false;
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		// Use the settled Sandbox attribution. A visual flash has no reliable owner.
		if ( !Networking.IsHost || !Active || hit.Cancelled || !float.IsFinite( hit.AcceptedDamage ) ||
			hit.AcceptedDamage <= 0 || !hit.Instigator.IsValid() || !hit.Victim.IsValid() ||
			hit.Instigator == hit.Victim ) return;
		RevealContact( hit.Instigator );
	}

	private void RevealContact( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return;
		pawn = pawn.GetComponentInParent<PlayerController>()?.GameObject ??
			pawn.GetComponentInParent<DeadlockHero>()?.GameObject ?? pawn;
		if ( !sheltered.ContainsKey( pawn ) && !affected.ContainsKey( pawn ) ) return;
		if ( Networking.IsHost && Networking.IsActive ) ShareReveal( pawn );
		else ApplyReveal( pawn );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShareReveal( GameObject pawn )
	{
		if ( Active && pawn.IsValid() && pawn.Scene == Scene ) ApplyReveal( pawn );
	}

	private void ApplyReveal( GameObject pawn )
	{
		if ( sheltered.TryGetValue( pawn, out var cover ) ) cover.RevealedUntil = clock + RevealTime;
		if ( affected.TryGetValue( pawn, out var steam ) ) steam.RevealedUntil = clock + SteamReveal;
	}

	public static void Reveal( GameObject pawn )
	{
		if ( !pawn.IsValid() ) return;
		foreach ( var vents in pawn.Scene.GetAllComponents<DeadlockVents>() )
			vents.RevealContact( pawn );
	}

	internal static (float Gravity, float Recovery) Movement( GameObject pawn )
	{
		float recovery = 1;
		foreach ( var vents in pawn.Scene.GetAllComponents<DeadlockVents>() )
		{
			if ( !vents.Active ) continue;
			if ( vents.affected.ContainsKey( pawn ) ) return (vents.GravityFactor, vents.PauseRecovery ? 0 : 1);
			if ( vents.sheltered.TryGetValue( pawn, out var cover ) && cover.Brushes.Count != 0 )
				recovery = 1 + vents.StaminaPercent * .01f;
		}
		return (1, recovery);
	}

	protected override void OnDisabled()
	{
		localStatus = null;
		RestoreVisible();
		foreach ( var contact in affected.Values ) contact.Restore();
		foreach ( var contact in sheltered.Values ) contact.Voice?.Stop( 0 );
		foreach ( var sound in fading ) sound.Stop( 0 );
		fading.Clear();
		affected.Clear();
		sheltered.Clear();
		touching.Clear();
		departed.Clear();
	}
}

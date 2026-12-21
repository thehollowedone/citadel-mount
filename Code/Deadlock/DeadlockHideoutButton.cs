namespace Deadlock;

/// <summary>Local practice controls. These never claim an account reward or invoke a game service.</summary>
[Hide]
public sealed partial class DeadlockHideoutButton : Component, Component.IPressable
{
	[Property] public DeadlockEncounters Practice { get; set; }
	[Property] public bool ToggleFastCooldowns { get; set; }
	[Property] public DeadlockPracticeTarget Present { get; set; }
	[Property] public float Distance { get; set; }
	[Property] public string ClaimParticle { get; set; }
	/// <summary>The map's <c>hideout_action</c>, which decides what the button opens.</summary>
	[Property] public int Action { get; set; }
	/// <summary>The map this button travels to, for the action the mount answers with a level change.</summary>
	[Property] public string TravelTo { get; set; }
	/// <summary>What the button offers, from its <c>interact_loc_string</c>. Empty keeps the practice hints.</summary>
	[Property] public string Prompt { get; set; }
	/// <summary>A prop the hideout shows without offering an interaction, like an earned snow globe.</summary>
	[Property] public bool NonInteractive { get; set; }
	[Property] public DeadlockHideoutScore Score { get; set; }
	private GameObject claim;
	private float expire;
	private bool opened;
	private TextRenderer cooldownLabel;

	internal bool CanTrain => Active && ToggleFastCooldowns && Practice.IsValid() && Practice.Active && Practice.Training;

	internal bool FacingControl( DeadlockHero hero )
	{
		if ( !CanTrain || Scene.IsEditor || !hero.IsValid() || !hero.Active || hero.Scene != Scene || hero.IsProxy ||
			hero.WorldPosition.Distance( WorldPosition ) > Distance ) return false;

		// The authored punch button has its origin at floor level. Test the panel at chest height.
		var start = hero.WorldPosition + Vector3.Up * 40;
		var end = WorldPosition + Vector3.Up * 40;
		if ( (end - start).Normal.Dot( hero.EyeAngles.ToRotation().Forward ) < .7f ) return false;
		var trace = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( hero.GameObject )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		return !trace.Hit && !trace.StartedSolid;
	}

	internal bool TryDrill( DeadlockHero hero ) => FacingControl( hero ) && SwitchDrill();

	private bool SwitchDrill() => Practice.EnabledLaneTrigger is { Length: > 0 } target
		? Practice.TryLaneTrigger( target ) : Practice.ToggleLaneTest();

	internal bool TryToggle( DeadlockHero hero, bool fast )
	{
		if ( !FacingControl( hero ) ) return false;

		if ( !cooldownLabel.IsValid() )
		{
			var caption = new GameObject( GameObject, true, "Practice cooldowns" );
			caption.NetworkMode = NetworkMode.Never;
			caption.WorldPosition = WorldPosition + Vector3.Up * 80;
			caption.WorldScale = Vector3.One * .18f;
			cooldownLabel = caption.Components.Create<TextRenderer>();
			cooldownLabel.Billboard = TextRenderer.BillboardMode.Always;
		}
		cooldownLabel.TextScope = new TextRendering.Scope( fast ? "Fast cooldowns" : "Normal cooldowns",
			fast ? new Color( .4f, 1f, .85f ) : Color.White, 32 );
		return true;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( refusedRow is not null )
		{
			if ( Time.Now < refusedUntil ) DeadlockInteractPrompt.Draw( this, refusedRow );
			else { refusedRow = null; refusedUntil = 0; }
		}
		if ( !Present.IsValid() || Present.Capacity <= 0 ) return;
		var claimed = Present.DamageTaken >= Present.Capacity;
		if ( claim.IsValid() && (!claimed || Time.Now >= expire) ) claim.Destroy();
		if ( opened == claimed ) return;
		opened = claimed;
		if ( !claimed || DeadlockParticleSystem.Load( ClaimParticle ) is not { } particle ) return;
		claim = new GameObject( GameObject, true, "Practice gift opening" );
		var effect = claim.Components.Create<DeadlockParticleEffect>( false );
		effect.Particle = particle;
		effect.Enabled = true;
		expire = Time.Now + 4;
	}

	protected override void OnDisabled()
	{
		if ( cooldownLabel.IsValid() ) cooldownLabel.GameObject.Destroy();
		if ( claim.IsValid() ) claim.Destroy();
		opened = false;
	}
	private float next;
	private float refusedUntil;
	private DeadlockInteractPrompt.Row[] refusedRow;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		NonInteractive ? null : DeadlockHud.Tooltip( this, e, Hint( e ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, Hint( e ).Title );

	private IPressable.Tooltip Hint( IPressable.Event e ) =>
		Prompt is { Length: > 0 } ? new IPressable.Tooltip( Prompt, "redeem", null )
		: Present.IsValid() ? new IPressable.Tooltip( "Open present", "redeem", null )
			: WantsDrill( e ) ? new IPressable.Tooltip( Practice.LaneTestRunning ? "Stop lane drill" : "Start lane drill", "sports", null )
			: new IPressable.Tooltip( Practice.IsValid() && Practice.SupportsLaneTest
				? "Reset practice NPCs (crouch for lane drill)" : "Reset practice NPCs", "restart_alt", null );

	private bool WantsDrill( IPressable.Event e ) => Practice.IsValid() && Practice.SupportsLaneTest &&
		e.Source.IsValid() && e.Source.GameObject.GetComponentInParent<PlayerController>()?.IsDucking == true;

	bool IPressable.CanPress( IPressable.Event e ) => CanUse( e );

	private bool CanUse( IPressable.Event e ) => !NonInteractive && Active && Networking.IsHost && Time.Now >= next &&
		e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) <= Distance &&
		(Present.IsValid() ? Present.DamageTaken < Present.Capacity : Practice.IsValid() && Practice.Training);

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !CanUse( e ) ) return false;
		// The button's action opens a client page: the learn, news and ranked boards, the voice line reel or
		// the fireplace view. Those pages are not part of the mount, so the press keeps its world effects,
		// leaves the button whole and names the page it could not open. Play opens the mount's own mode.
		if ( Prompt is { Length: > 0 } ) return Use();
		if ( Present.IsValid() ) return TryOpen( e.Source.GameObject );
		next = Time.Now + 1;
		if ( WantsDrill( e ) )
			return SwitchDrill();
		else
			Practice.ResetPractice();
		return true;
	}

	private bool Use()
	{
		next = Time.Now + 1;
		// Play builds the hideout's score to the play menu's beat; the fireplace holds its own score open.
		if ( Action == 1 )
		{
			if ( Score.IsValid() ) Score.PlayBuild();
			return Travel();
		}
		if ( Score.IsValid() && Action == 20 ) { Score.SetViewing( !Score.Viewing ); return true; }
		return Refused( $"The {Prompt} page is not part of the mount" );
	}

	/// <summary>
	/// The game's own door to a game mode, on the button whose prompt is "select a game mode": this mount has
	/// one, the map <see cref="TravelTo"/> names, and it opens the way the hideout's booth does.
	/// </summary>
	private bool Travel()
	{
		if ( TravelTo is not { Length: > 0 } target || GetComponentInParent<DeadlockMap>() is not { IsValid: true } map )
			return Refused( "Travel to a game mode is not wired here" );
		if ( !DeadlockTrainingPortal.TravelAllowed )
			return Refused( "Travel is single player only" );

		// What travels is what the player is: the hero they drive, else the pawn they walk.
		var traveller = Traveller();
		if ( !traveller.IsValid() ) return Refused( "Only the player who pressed it can travel" );

		int team = DeadlockLaneRoutes.TeamFor( traveller.GameObject );
		_ = map.Travel( target, traveller, () => this.IsValid() && Active, staged => DeadlockMap.Spawn( staged, team ) );
		return true;
	}

	private Component Traveller()
	{
		var found = Scene.GetAllComponents<PlayerController>();
		foreach ( var pawn in found )
		{
			if ( !pawn.IsValid() || pawn.IsProxy || !DeadlockLaneRoutes.LocalPawn( pawn.GameObject ) ) continue;
			foreach ( var possession in Scene.GetAllComponents<HeroPossession>() )
				if ( possession.IsPossessed && possession.Holds( pawn.GameObject ) &&
					possession.GetComponent<DeadlockHero>() is { IsValid: true, Active: true } hero )
					return hero;
			return pawn;
		}
		return null;
	}

	// A press with no page behind it answers anyway. Neither the map's button nor its model names a sound for
	// the press, so the answer is the reason on screen rather than a cue the data does not hold.
	private bool Refused( string line )
	{
		refusedUntil = Time.Now + 2.5f;
		if ( refusedRow is null || refusedRow[0].Caption != line )
			refusedRow = [new DeadlockInteractPrompt.Row( null, line )];
		return true;
	}

	internal bool CanOpen( GameObject actor ) => Active && Networking.IsHost && !Scene.IsEditor && Time.Now >= next &&
		actor.IsValid() && actor.Scene == Scene && actor.Active && actor.WorldPosition.Distance( WorldPosition ) <= Distance &&
		Present.IsValid() && Present.Active && Present.DamageTaken < Present.Capacity;

	internal bool TryOpen( GameObject actor )
	{
		if ( !CanOpen( actor ) ) return false;
		next = Time.Now + 1;
		((IDamageable)Present).OnDamage( new DamageInfo { Attacker = actor, Damage = Present.Capacity } );
		return Present.DamageTaken >= Present.Capacity;
	}
}

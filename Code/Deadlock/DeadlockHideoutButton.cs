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
		if ( Scene.IsEditor || !Present.IsValid() || Present.Capacity <= 0 ) return;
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

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => DeadlockHud.Tooltip( this, e, Hint( e ) );
	void IPressable.Look( IPressable.Event e ) => DeadlockHud.Look( this, e, Hint( e ).Title );

	private IPressable.Tooltip Hint( IPressable.Event e ) =>
		Present.IsValid() ? new IPressable.Tooltip( "Open present", "redeem", null )
			: WantsDrill( e ) ? new IPressable.Tooltip( Practice.LaneTestRunning ? "Stop lane drill" : "Start lane drill", "sports", null )
			: new IPressable.Tooltip( Practice.IsValid() && Practice.SupportsLaneTest
				? "Reset practice NPCs (crouch for lane drill)" : "Reset practice NPCs", "restart_alt", null );

	private bool WantsDrill( IPressable.Event e ) => Practice.IsValid() && Practice.SupportsLaneTest &&
		e.Source.IsValid() && e.Source.GameObject.GetComponentInParent<PlayerController>()?.IsDucking == true;

	bool IPressable.CanPress( IPressable.Event e ) => CanUse( e );

	private bool CanUse( IPressable.Event e ) => Active && Networking.IsHost && Time.Now >= next &&
		e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) <= Distance &&
		(Present.IsValid() ? Present.DamageTaken < Present.Capacity : Practice.IsValid() && Practice.Training);

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !CanUse( e ) ) return false;
		if ( Present.IsValid() ) return TryOpen( e.Source.GameObject );
		next = Time.Now + 1;
		if ( WantsDrill( e ) )
			return SwitchDrill();
		else
			Practice.ResetPractice();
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

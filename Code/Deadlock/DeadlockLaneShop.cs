namespace Deadlock;

/// <summary>One Midtown shop controlled by its lane defender or a contested center zone.</summary>
[Hide]
public sealed partial class DeadlockLaneShop : Component
{
	[Property] public DeadlockPracticeTarget Defender { get; set; }
	[Property] public GameObject ItemTrigger { get; set; }
	[Property] public SkinnedModelRenderer Skin { get; set; }
	[Property] public bool SafeZone { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Contested { get; private set; }
	public bool Open => SafeZone ? !Contested : Defender.IsValid() && Defender.DamageTaken < Defender.TotalHealth;

	private bool shownOpen = true;
	private float transition;
	private readonly DeadlockOccupants occupants = new();
	private bool manualContest;
	private float nextScan;

	/// <summary>Optional host resolver. Return a positive team ID or zero for spectators and unassigned pawns.</summary>
	public System.Func<GameObject, int> TeamOf { get; set; }
	private System.Func<GameObject, int> Teams => TeamOf ?? (Scene.GetSystem<DeadlockSoulLedger>() is { InRound: true } ledger ? ledger.TeamOf : null);

	/// <summary>The host game mode determines who belongs to opposing teams.</summary>
	public void SetContested( bool occupiedByBothTeams )
	{
		if ( Networking.IsHost && SafeZone && Active && !Scene.IsEditor )
		{
			manualContest = occupiedByBothTeams;
			if ( Teams is null || manualContest ) Contested = manualContest;
			nextScan = 0;
		}
	}

	private bool OpposingVisitors( System.Func<GameObject, int> teamOf )
	{
		if ( GetComponent<ModelCollider>() is not { Active: true, IsTrigger: true } zone ) return false;
		return occupants.Scan( zone, teamOf ).Contested;
	}

	// Recheck occupants at purchase time, including the gap before the next visuals update.
	internal bool AllowsPurchase() => Active && Open && (!SafeZone || (!manualContest &&
		(Teams is not { } resolve || !OpposingVisitors( resolve ))));

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !ItemTrigger.IsValid() ) return;
		if ( SafeZone && Networking.IsHost )
		{
			if ( Teams is not { } resolve || manualContest )
			{
				if ( Contested != manualContest ) Contested = manualContest;
			}
			else if ( Time.Now >= nextScan )
			{
				nextScan = Time.Now + .1f;
				Contested = OpposingVisitors( resolve );
			}
		}
		var open = Open;
		if ( open != shownOpen )
		{
			// Disabling the brush also ends visits, sound and effects. Practice resets
			// reuse the same trigger instead of permanently deleting its entity.
			shownOpen = open;
			ItemTrigger.Enabled = open;
			Play( open ? "open" : "close", false );
			transition = Skin.IsValid() ? System.Math.Max( 0.1f, Skin.Sequence.Duration ) : 0;
		}
		else if ( transition > 0 && (transition -= Time.Delta) <= 0 )
			Play( open ? "idle" : "closed", open );
	}

	private void Play( string clip, bool loop )
	{
		if ( !Skin.IsValid() || Application.IsDedicatedServer ) return;
		Skin.UseAnimGraph = false;
		Skin.Sequence.Name = clip;
		Skin.Sequence.Looping = loop;
		Skin.Sequence.TimeNormalized = 0;
	}
}

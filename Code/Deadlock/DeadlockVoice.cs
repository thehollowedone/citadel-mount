using System;
using System.Collections.Generic;

namespace Deadlock;

/// <summary>
/// Plays the barks Deadlock's heroes talk with: a line when one of them kills another or reaches a kill streak, when
/// it dies, when its health first drops into the low band, when it casts an ability or an item, and the effort and
/// acknowledgement lines for a dash, a swing, a parry and a pickup. Every moment is a family of events the game
/// itself ships (<see cref="DeadlockVoiceTables"/>), and the line plays through the same path as every other mounted
/// cue, <see cref="DeadlockMapAudio.PlayEvent"/>.
/// </summary>
/// <remarks>
/// A hero speaks one line at a time. The game's hero lines sit in its own <c>dialog</c> blocking group
/// (<c>soundevents/base/dialog_base_events.vsndevts</c>: <c>Base.Hero.VO</c> sets <c>blocking_group_enable</c> with
/// <c>blocking_subgroup_name = "dialog"</c>), so a line asked for while another is sounding is dropped rather than
/// stacked on top of it; the death bark and the ultimate are the two the game plays outside that group, so they cut
/// in. Asking on a tick cannot become a line per frame: only a moment's own call asks, and a repeat of the same
/// moment inside one bark is dropped here.
/// </remarks>
public static class DeadlockVoice
{
	/// <summary>
	/// The fraction of its maximum health below which the game's hero voice treats a hero as wounded: the pain
	/// events start taking their authored volume boost at
	/// <c>Base.Hero.VO.Pain.3d:low_health_fraction_vol_offset_threshold</c> = 0.4.
	/// </summary>
	public const float LowHealthFraction = 0.4f;

	/// <summary>
	/// The health fraction a cast has to be under to speak its desperate line. The game bands it three ways —
	/// <c>IsHealthLowerThan20Percent</c> (<c>playerhealthfrac &lt;.20</c>), <c>...10Percent</c> and <c>...25Percent</c> —
	/// and 823 of the 865 desperation responses the game ships sit at 20%, so a hero whose own rule is the 10% band
	/// says its line early and the one at 25% late.
	/// </summary>
	public const float DesperationHealthFraction = 0.2f;

	/// <summary>
	/// The kill counts a kill streak speaks at, from the game's own criteria: <c>IsKillStreakLow</c> is
	/// <c>kill_streak &gt;=4,&lt;=6</c>, <c>IsKillStreakMid</c> <c>&gt;=8,&lt;=10</c>, <c>IsKillStreakHigh</c> <c>&gt;=12</c>.
	/// The bark plays on the kill that enters its band.
	/// </summary>
	private static readonly (int Kills, string Moment)[] KillStreaks = [(4, "killstreak_start"), (8, "killstreak_mid"), (12, "killstreak_high")];

	// The parry concept carries m_respeakDelay.start = 15, so a hero's parry line repeats no sooner than that.
	private const float ParryRespeak = 15f;

	private sealed class State
	{
		public SoundHandle? Voice;

		/// <summary>The line it last played, so a repeat picks a different variant while one is available.</summary>
		public string Last;

		/// <summary>Whether the hero has already said its low-health line since its health was last above the band.</summary>
		public bool LowHealth;

		/// <summary>Kills since the hero last died: the count the kill-streak bands read.</summary>
		public int Streak;

		/// <summary>When the hero's parry line may repeat, from the concept's re-speak delay.</summary>
		public float ParryUntil;
	}

	private static readonly Dictionary<GameObject, State> states = [];

	/// <summary>
	/// The hero killed another hero. A melee kill has its own family in every hero's table, which the game plays in
	/// place of the victim's own; the victim's line is the fallback, then the generic one. The kill that enters a
	/// kill-streak band speaks the streak line instead: <c>TLK_CITADEL_KILL_STREAK</c> (485) outranks
	/// <c>TLK_CITADEL_KILL</c> (460).
	/// </summary>
	public static void Kill( DeadlockHero killer, DeadlockHero victim, bool melee )
	{
		if ( killer is null || victim is null || killer == victim || !Networking.IsHost )
			return;

		var state = StateOf( killer );
		state.Streak++;
		foreach ( var (kills, moment) in KillStreaks )
		{
			if ( state.Streak != kills )
				continue;

			Speak( killer, false, true, moment );
			return;
		}

		var victimName = ForKill( Codename( victim.Data?.Name ) );
		var moments = melee ? new[] { "melee_kill", victimName, "kill_anyhero" } : new[] { victimName, "kill_anyhero" };
		Speak( killer, false, true, moments );
	}

	/// <summary>
	/// The hero was knocked out. Its own VData names the bark (<c>m_strDeathVOSound</c>), so this is the hero's own
	/// reference rather than a name this build guesses at; a hero whose VData names none falls back to its
	/// <c>pain_death</c> lines. The bark cuts in over whatever the hero was saying, and the hero starts its next life
	/// with a clean voice: a hero that respawns wounded can say its low-health line again.
	/// </summary>
	public static void Died( DeadlockHero hero )
	{
		if ( hero is null || !hero.IsValid() || !Networking.IsHost || hero.Data is null )
			return;

		DeadlockVoiceTables.EnsureLoaded();
		var state = StateOf( hero );
		state.LowHealth = false;
		state.Streak = 0;

		if ( DeadlockVoiceTables.DeathLine( hero.Data.Name ) is { } line )
		{
			state.Last = line;
			state.Voice = DeadlockMapAudio.PlayEvent( line, hero.GameObject, Chest( hero ) );
			return;
		}

		Speak( hero, true, true, "pain_death" );
	}

	/// <summary>
	/// The hero's health was read after a hit: it says its low-health line the first time it is below
	/// <see cref="LowHealthFraction"/> of its maximum, and again only after it has climbed back out of the band. A
	/// killing blow leaves the low-health line to the death bark.
	/// </summary>
	public static void LowHealth( DeadlockHero hero )
	{
		if ( hero is null || !hero.IsValid() || hero.MaxHealth <= 0 || hero.Health <= 0 )
			return;

		var state = StateOf( hero );
		if ( hero.Health / hero.MaxHealth > LowHealthFraction )
		{
			state.LowHealth = false;
			return;
		}

		if ( state.LowHealth )
			return;

		state.LowHealth = true;
		Speak( hero, false, true, "low_health_warning", "pain_low_health_warning" );
	}

	/// <summary>
	/// The hero cast the signature ability in <paramref name="slot"/> (0 to 3, the game's power1 to power4). The
	/// ultimate is the one the VData marks <c>EAbilityType_Ultimate</c>, and it is the line that cuts in. A cast
	/// under <see cref="DesperationHealthFraction"/> of the hero's health says the desperate line for that slot,
	/// and falls back to the plain cast line on the heroes the game ships no desperate take for.
	/// </summary>
	public static void Cast( DeadlockHero hero, int slot )
	{
		if ( slot is < 0 or > 3 || hero is null || hero.Data is not { Signatures: { Count: 4 } signatures } )
			return;

		var cast = $"use_power{slot + 1}";
		var desperate = hero.MaxHealth > 0 && hero.Health / hero.MaxHealth < DesperationHealthFraction;
		string[] moments = desperate ? new[] { $"desperation_power{slot + 1}", cast } : new[] { cast };
		Speak( hero, signatures[slot] is { Ultimate: true }, true, moments );
	}

	/// <summary>
	/// The hero dashed through the air. The game's movement-effort concept names the dash line
	/// (<c>ConceptAirDash</c>), and <c>TLK_CITADEL_MOVEMENT_EFFORT</c> is the lowest priority in its table, so the
	/// line gives way to every other bark.
	/// </summary>
	public static void AirDashed( DeadlockHero hero ) => Speak( hero, false, true, "effort_dash" );

	/// <summary>
	/// The hero swung. The game's melee-effort concept names the heavy and the light line apart (<c>IsHeavyMelee</c>
	/// and <c>IsLightMelee</c>), and the light one carries <c>Chance50</c> — <c>randomnum &lt; 50</c> — so it sounds on
	/// half the light swings.
	/// </summary>
	public static void Meleed( DeadlockHero hero, bool heavy )
	{
		if ( !heavy && Random.Shared.Next( 2 ) == 0 )
			return;

		Speak( hero, false, true, heavy ? "effort_melee_big" : "effort_melee_small" );
	}

	/// <summary>
	/// The hero parried a strike or an ability. The parry concept is <c>TLK_CITADEL_PARRY</c> (450) and repeats no
	/// sooner than its 15-second re-speak delay; the delay starts when the hero actually says the line.
	/// </summary>
	public static void Parried( DeadlockHero hero )
	{
		if ( hero is null || !hero.IsValid() )
			return;

		var state = StateOf( hero );
		if ( Time.Now < state.ParryUntil )
			return;

		if ( Speak( hero, false, true, "parry" ) )
			state.ParryUntil = Time.Now + ParryRespeak;
	}

	/// <summary>
	/// The hero collected gold off the ground. The pickup item the game's rules name is <c>neutral_gold</c>
	/// (<c>IsItemNeutralGold</c>), the neutral-world souls a camp, a breakable or the urn leaves.
	/// </summary>
	public static void CollectedGold( DeadlockHero hero ) => Speak( hero, false, true, "pick_up_gold" );

	/// <summary>The hero took the rejuvenator the midboss's corpse drops (<c>IsItemRejuv</c>).</summary>
	public static void CollectedRejuv( DeadlockHero hero ) => Speak( hero, false, true, "pick_up_rejuv" );

	/// <summary>
	/// The hero activated an item. The game's own rules key the line off the item's ability entry
	/// (<see cref="DeadlockVoiceTables.ItemMoments"/>); an item the data ships no line for is silent rather than
	/// reported, because most items have no line for most heroes and that is not a gap.
	/// </summary>
	public static void Item( DeadlockHero hero, string abilityKey )
		=> Speak( hero, false, false, DeadlockVoiceTables.ItemMoments( abilityKey ) );

	/// <summary>
	/// Plays the first moment the hero has lines for, and says whether it spoke. The table is the game's: a hero with
	/// no line for a moment says nothing for it, and the moments the caller lists are tried in order. A quiet ask is
	/// one the data legitimately has no line for, so it is not reported.
	/// </summary>
	private static bool Speak( DeadlockHero hero, bool unblocked, bool report, params string[] moments )
	{
		if ( hero is null || !hero.IsValid() || !Networking.IsHost || hero.Data is null )
			return false;

		DeadlockVoiceTables.EnsureLoaded();
		var codename = Codename( hero.Data.Name );
		var state = StateOf( hero );

		if ( Line( codename, moments, state, report ) is not { } line )
			return false;
		// A hero speaks over itself only for the two lines the game plays outside its dialog blocking group.
		if ( !unblocked && state.Voice is { IsPlaying: true } )
			return false;

		state.Last = line;
		state.Voice = DeadlockMapAudio.PlayEvent( line, hero.GameObject, Chest( hero ) );
		return true;
	}

	/// <summary>
	/// The variant to play for the first moment the hero has any line for, or null when it has none. A moment the
	/// game ships no line for is named once, so a hero whose table is missing one is visible in the log instead of
	/// being silently quiet.
	/// </summary>
	private static string Line( string codename, string[] moments, State state, bool report )
	{
		foreach ( var moment in moments )
		{
			var family = DeadlockVoiceTables.Lines( codename, moment );
			if ( family.Length == 0 )
				continue;

			if ( family.Length == 1 )
				return family[0];

			// The game ships several takes per moment; a second take answers a repeat of the same moment.
			var pick = Random.Shared.Next( family.Length );
			if ( family[pick] == state.Last )
				pick = (pick + 1) % family.Length;
			return family[pick];
		}

		if ( report )
			DeadlockVoiceTables.ReportMissing( codename, moments );
		return null;
	}

	private static string ForKill( string victimName )
		=> victimName is { Length: > 0 } ? $"kill_{victimName}" : "kill_anyhero";

	/// <summary>The hero's name as its voice table spells it: <c>hero_inferno</c> is <c>inferno</c>.</summary>
	private static string Codename( string heroKey )
		=> heroKey is { Length: > 5 } && heroKey.StartsWith( "hero_", StringComparison.Ordinal ) ? heroKey["hero_".Length..] : heroKey ?? "";

	// A hero's lines come from its chest, the height the rest of the hero's own sounds play at.
	private static Vector3 Chest( DeadlockHero hero )
		=> hero.WorldPosition + Vector3.Up * (hero.StandingHeight * 0.6f);

	private static State StateOf( DeadlockHero hero )
	{
		// Heroes come and go between rounds; the states of the ones that are gone go with them.
		foreach ( var gone in states.Keys.Where( key => key is null || !key.IsValid() ).ToArray() )
			states.Remove( gone );

		if ( !states.TryGetValue( hero.GameObject, out var state ) )
			states[hero.GameObject] = state = new();

		return state;
	}
}

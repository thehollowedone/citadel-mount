using Deadlock;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using System;
using System.Globalization;

namespace Sandbox.Mounting.Deadlock;

internal enum MountedNpcRole
{
	/// <summary>A lane trooper: the lane controller's body, and its own combat brain everywhere else.</summary>
	Lane,
	/// <summary>A fighting NPC the menu spawns directly.</summary>
	Plain,
	/// <summary>A practice champion that supports or strikes other NPCs.</summary>
	Champion,
	/// <summary>An ambient creature that wanders and can be fought but starts none.</summary>
	Critter,
	/// <summary>A flying creature.</summary>
	Bird,
}

/// <summary>One NPC the spawn menu lists, from a model the mount has verified.</summary>
internal sealed record MountedNpcEntry(
	string Slug, string Title, string ModelPath, bool Friendly, MountedNpcRole Role, string Description,
	string Group = null, string IdleClip = null, string RunClip = null, bool Healing = false, float Health = 0 );

/// <summary>Builds NPCs in the temporary scene owned by the mount's prefab builder.</summary>
internal static class MountedNpc
{
	// The game spawns each lane team its own model: trooper_normal names these two as its Amber and
	// Sapphire bodies, and the medic and melee entries name their own pairs the same way.
	private const string TrooperAmber = "models/npc_units/troopers/amber_trooper_01/amber_trooper_01.vmdl";
	private const string TrooperSapphire = "models/npc_units/troopers/sapphire_trooper_01/sapphire_trooper_01.vmdl";
	private const string HeavyAmber = "models/npc_units/troopers/amber_trooper_01_melee/amber_trooper_01_melee.vmdl";
	private const string HeavySapphire = "models/npc_units/troopers/sapphire_trooper_01_melee/sapphire_trooper_01_melee.vmdl";
	private const string MedicAmber = "models/npc_units/troopers/amber_medic_01/amber_medic_01.vmdl";
	private const string MedicSapphire = "models/npc_units/troopers/sapphire_medic_01/sapphire_medic_01.vmdl";
	private const string Pigeon = "models/npc_units/neutral_pigeon/neutral_pigeon.vmdl";

	internal static IEnumerable<MountedNpcEntry> Catalog { get; } =
	[
		new( "trooper", "Trooper", TrooperSapphire, false, MountedNpcRole.Lane,
			"Lane trooper: 300 HP, shoots at 700 units and closes to 50 a swing." ),
		new( "trooper_ally", "Trooper (Ally)", TrooperAmber, true, MountedNpcRole.Lane,
			"A lane trooper that fights on your side: 300 HP, 700 units of range." ),
		new( "trooper_amber", "Trooper (Amber)", TrooperAmber, false, MountedNpcRole.Lane,
			"Amber's lane trooper: 300 HP, 700 units of range, 50 a swing." ),
		new( "trooper_sapphire", "Trooper (Sapphire)", TrooperSapphire, false, MountedNpcRole.Lane,
			"Sapphire's lane trooper: 300 HP, 700 units of range, 50 a swing." ),
		new( "heavy_trooper", "Heavy Trooper", HeavySapphire, false, MountedNpcRole.Lane,
			"Heavy trooper: 400 HP, charges from 1,000 units for an 80-damage swing." ),
		new( "heavy_trooper_ally", "Heavy Trooper (Ally)", HeavyAmber, true, MountedNpcRole.Lane,
			"A heavy trooper on your side: 400 HP, charges in from 1,000 units." ),
		new( "heavy_trooper_amber", "Heavy Trooper (Amber)", HeavyAmber, false, MountedNpcRole.Lane,
			"Amber's heavy trooper: 400 HP, charges from 1,000 units for 80 a swing." ),
		new( "heavy_trooper_sapphire", "Heavy Trooper (Sapphire)", HeavySapphire, false, MountedNpcRole.Lane,
			"Sapphire's heavy trooper: 400 HP, charges from 1,000 units for 80 a swing." ),
		new( "medic_trooper", "Medic Trooper", MedicSapphire, false, MountedNpcRole.Lane,
			"Medic trooper: 350 HP, heals the troopers around it 80 every 6 s, 25 a swing." ),
		new( "medic_trooper_ally", "Medic Trooper (Ally)", MedicAmber, true, MountedNpcRole.Lane,
			"A medic trooper on your side: heals your NPCs 80 every 6 s." ),
		new( "bellkeeper", "Bellkeeper (Ally)", HeavyAmber, true, MountedNpcRole.Champion,
			"Bellkeeper champion: heals the NPCs around it and fights beside you.", Healing: true ),
		new( "bellkeeper_rival", "Bellkeeper (Rival)", HeavySapphire, false, MountedNpcRole.Champion,
			"Rival Bellkeeper: heals its own side and fights yours.", Healing: true ),
		new( "stormweaver", "Stormweaver (Ally)", TrooperAmber, true, MountedNpcRole.Champion,
			"Stormweaver champion: strikes at the NPCs around it, on your side." ),
		new( "stormweaver_rival", "Stormweaver (Rival)", TrooperSapphire, false, MountedNpcRole.Champion,
			"Rival Stormweaver: strikes at your NPCs." ),
		new( "shield_escort", "Shield Escort", "models/npc/boss_tier_01_brazier_guardian/boss_tier_01_brazier_guardian.vmdl",
			true, MountedNpcRole.Champion, "Escort unit: 5,000 HP, beams for 75 every 0.1 s out to 3,000 units on your side.",
			Health: 5000 ),
		new( "neutral_pigeon", "Neutral Pigeon", Pigeon, false, MountedNpcRole.Bird,
			"A pigeon: flies about and can be shot." ),
		new( "hideout_cat", "Hideout Cat", "models/abilities/nano_catform_model.vmdl", true, MountedNpcRole.Critter,
			"The hideout cat: wanders, grooms, has no fight in it.",
			IdleClip: "cat_groom_01", RunClip: "nano_cat_run_n" ),
		new( "hideout_rabbit", "Hideout Rabbit", "models/abilities/rabbit/rabbit.vmdl", true, MountedNpcRole.Critter,
			"The hideout rabbit: wanders and bolts when something comes near.",
			IdleClip: "rabbit_idle", RunClip: "rabbit_run" ),
		new( "gloom_spiderling", "Gloom Spiderling",
			"models/abilities/strangling_gloom_spiderling/strangling_gloom_spiderling_fixed.vmdl",
			true, MountedNpcRole.Critter, "A gloom spiderling: scuttles about until something hits it.",
			IdleClip: "strangling_gloom_spiderling_anim_idle", RunClip: "strangling_gloom_spiderling_run" ),
		new( "sewer_rat", "Rat", "models/heroes_wip/ratking/ratking_minion.vmdl", true, MountedNpcRole.Critter,
			"One of the Rat King's rats: scuttles about until something hits it.",
			IdleClip: "rat_pack_run_01", RunClip: "rat_pack_run_02" ),
		new( "cockroach", "Cockroach", "models/props_gameplay/cockroach/cockroach.vmdl", true, MountedNpcRole.Critter,
			"The camp critter: a cockroach that scatters until something hits it." ),
		new( "nurse_leech", "Nurse Leech", "models/heroes_wip/nurse/nurse_leech.vmdl", true, MountedNpcRole.Critter,
			"Nurse's leech at its own tiny scale: crawls about until something hits it.",
			IdleClip: "leech_suck", RunClip: "leech_run" ),
		new( "grey_talon_owl", "Grey Talon's Owl", "models/heroes_staging/grey_talon/grey_talon_owl.vmdl", true, MountedNpcRole.Bird,
			"Grey Talon's owl: flies about on its own.", IdleClip: "ability_ult_level_flight" ),
		new( "familiar", "Helper", "models/abilities/familiar/familiar_helper_npc.vmdl", true, MountedNpcRole.Bird,
			"One of Rem's Lil Helpers: sent to follow an ally and bite what comes near it.", IdleClip: "hideout_helper_idle" ),
	];

	internal static bool HasAnimation( string compiledPath )
	{
		if ( compiledPath is not { Length: > 5 } path || !path.EndsWith( "_c", StringComparison.Ordinal ) )
			return false;

		// Every catalog NPC plays the model's embedded clips; everything else (heroes, props) animates by graph.
		var path_ = path[..^2];
		foreach ( var entry in Catalog )
			if ( entry.ModelPath == path_ )
				return true;

		return false;
	}

	internal static void Build( DeadlockMount host, MountedNpcEntry entry )
	{
		var (slug, title, modelPath, friendly) = (entry.Slug, entry.Title, entry.ModelPath, entry.Friendly);
		var model = Model.Load( global::Deadlock.DeadlockMounts.Path( modelPath ) );
		if ( model is not { IsValid: true, IsError: false } )
			throw new InvalidOperationException( $"Cannot create {title} from {modelPath}." );

		var flying = entry.Role == MountedNpcRole.Bird;
		var heavy = modelPath is HeavyAmber or HeavySapphire;
		var root = new GameObject( false, title );
		root.Tags.Add( "npc" );

		var body = new GameObject( true, "Body" );
		body.SetParent( root, false );
		var renderer = body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		if ( !string.IsNullOrEmpty( entry.Group ) )
			renderer.MaterialGroup = entry.Group;
		// The lane trooper models are drawn with the same NPR outline and bloom passes the map's own
		// renderers carry; their materials enable them.
		if ( DeadlockNprOutline.HasOutline( model ) )
			body.Components.Create<DeadlockNprOutline>();
		if ( DeadlockBloomLayer.HasBloom( model ) )
			body.Components.Create<DeadlockBloomLayer>();
		// The current trooper models animate by AnimGraph 2 only: the clips live in the graph, not in
		// the model, so the body is posed by DeadlockAnimator rather than by embedded sequences.
		DeadlockAnimator graph = null;
		if ( modelPath.StartsWith( "models/npc_units/troopers/", StringComparison.Ordinal ) &&
			model.TryGetData<DeadlockAnimGraphs>( out var graphs ) && graphs.Graphs is { Count: > 0 } )
		{
			graph = body.Components.Create<DeadlockAnimator>();
			graph.Renderer = renderer;
			graph.PlayInEditor = false;
		}

		var height = Math.Clamp( model.Bounds.Size.z, 12f, 110f );
		var radius = Math.Clamp( height * 0.22f, 5f, 20f );
		var hull = root.Components.Create<CapsuleCollider>();
		hull.Radius = radius;
		hull.Start = Vector3.Up * radius;
		hull.End = Vector3.Up * (height - radius);
		var rigidbody = root.Components.Create<Rigidbody>();
		rigidbody.MotionEnabled = false;
		rigidbody.Gravity = !flying;
		rigidbody.MassOverride = MountedMass.ForBounds( model.Bounds, "flesh" );

		var animation = root.Components.Create<AnimationLayer>();
		BaseNpc npc;
		if ( flying )
		{
			var flight = root.Components.Create<FlyingLayer>();
			flight.HoverHeight = 48;
			flight.Bounds = FlyingLayer.FlyingBounds.AirOnly;
			npc = root.Components.Create<MountedBird>();
			npc.Health = 25;
		}
		else
		{
			var agent = root.Components.Create<NavMeshAgent>();
			agent.Height = height;
			agent.Radius = radius;
			agent.UpdateRotation = false;
			var movement = root.Components.Create<NavigationLayer>();
			movement.MovementMode = NavigationLayer.MovementModes.Kinematic;
			var senses = root.Components.Create<SensesLayer>();

			var lane = entry.Role == MountedNpcRole.Lane;
			var medic = slug.StartsWith( "medic", StringComparison.Ordinal );
			// One combat brain per body. A second BaseCombatNpc here picks the same weapon prefab as the
			// first, and the engine refuses it as a duplicate pickup, so that weapon stays held and never
			// deploys; two brains also both answer BaseCombatWeapon.IHolder, and Weapon.Holder only ever
			// resolves to the first of them.
			BaseCombatNpc trooper = lane ? root.Components.Create<MountedLaneTrooper>() : root.Components.Create<BaseCombatNpc>();
			trooper.Faction = friendly ? Factions.Ally : Factions.Enemy;
			trooper.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
			trooper.Health = entry.Health > 0 ? entry.Health : heavy ? 150 : 100;
			if ( trooper is MountedLaneTrooper unit )
			{
				// The entry this body is built from, carried so the runtime reads its kind and growth rates
				// off the same entry rather than off its own components.
				unit.UnitEntryName = medic ? "trooper_medic" : heavy ? "trooper_melee" : "trooper_normal";
				var data = host.GetVData( unit.UnitEntryName );
				float Read( string key, float fallback, float min, float max )
				{
					var value = data?.GetFloat( key, fallback ) ?? fallback;
					return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
				}

				var maxHealth = Read( "m_nMaxHealth", medic ? 350 : heavy ? 400 : 300, 1, 10000 );
				unit.Health = unit.MaxHealth = maxHealth;
				unit.SpeedVariation = 0;
				movement.WalkSpeed = Read( "m_flWalkSpeed", heavy ? 320 : 248, 1, 1000 );
				movement.RunSpeed = Read( "m_flRunSpeed", 512, 1, 1500 );
				movement.TurnSpeed = Read( "m_flTurnRate", 540, 1, 1440 );
				agent.MaxSpeed = movement.RunSpeed;
				agent.Acceleration = Read( "m_flAcceleration", 200, 1, 4000 );
				senses.SightRange = Read( "m_flSightRangeNPCs", 1600, 1, 5000 );
				unit.CloseDistance = Read( "m_flMeleeAttemptRange", heavy ? 120 : 100, 1, 300 );
				unit.ChargeRange = Read( "m_flMeleeChargeRange", heavy ? 1000 : 0, 0, 3000 );
				unit.RecoveryTime = Read( "m_flMeleeDuration", medic ? 1 : heavy ? 1.333f : 1.5f, .1f, 10 );
				var reaction = Read( "m_flMeleeHitTime", medic ? .3f : heavy ? .4f : .5f, .05f, 3 );
				unit.ContactTime = reaction;
				unit.ContactDamage = Read( "m_flMeleeDamage", medic ? 25 : heavy ? 80 : 50, 0, 1000 );
				if ( data?.GetObject( "m_VSTrooper" ) is { } matchup &&
					data.GetObject( "m_mapWeaponInfos" )?.GetObject( "primary" ) is { } primary &&
					matchup.GetFloat( "m_flMaxRange" ) is > 0 and <= 3000 &&
					matchup.GetFloat( "m_flBaseDPS" ) is > 0 and <= 1000 &&
					primary.GetFloat( "m_flCycleTime" ) is >= .1f and <= 5 )
				{
					unit.LaneRange = matchup.GetFloat( "m_flMaxRange" );
					unit.LaneDps = matchup.GetFloat( "m_flBaseDPS" );
					unit.LaneInterval = primary.GetFloat( "m_flCycleTime" );
				}
				if ( data?.GetObject( "m_VSShrine" ) is { } shrine &&
					shrine.GetFloat( "m_flBaseDPS" ) is > 0 and <= 1000 &&
					shrine.GetFloat( "m_flMaxRange" ) is > 0 and <= 2000 )
				{
					unit.ShrineDps = shrine.GetFloat( "m_flBaseDPS" );
					unit.ShrineRange = shrine.GetFloat( "m_flMaxRange" );
				}
				foreach ( var kind in new[]{ "Guardian", "Walker", "Watcher", "Patron", "PatronPhase2" } )
				{
					var spec = data?.GetObject( "m_VS" + kind );
					if ( spec == null || spec.GetFloat( "m_flBaseDPS" ) is not (> 0 and <= 1000) ||
						spec.GetFloat( "m_flMaxRange" ) is not (> 0 and <= 3000) ) continue;
					// m_flDamageResist is the structure's own resist to trooper fire, not the trooper's.
					unit.SiegeProfiles.Add( new()
					{
						Name = kind, Range = spec.GetFloat( "m_flMaxRange" ), Damage = spec.GetFloat( "m_flBaseDPS" ),
						EndDamage = spec.GetFloat( "m_flEndDPS" ), EndTime = spec.GetFloat( "m_flEndDPSTimeInSeconds" ),
						Resistance = spec.GetFloat( "m_flDamageResist" )
					} );
				}
				unit.ReactionTimeAlert = new Vector2( reaction, reaction );
				unit.ReactionTimeRelaxed = new Vector2( reaction, reaction + .2f );
				if ( medic )
					ConfigureMedic( host, unit );
			}
			if ( entry.Role == MountedNpcRole.Champion )
			{
				var ability = root.Components.Create<PracticeChampion>();
				ability.Caster = trooper;
				ability.Healing = entry.Healing;
				renderer.Tint = entry.Healing
					? (friendly ? new Color( 1, 0.84f, 0.44f ) : new Color( 1, 0.48f, 0.23f ))
					: (friendly ? new Color( 0.45f, 0.93f, 1 ) : new Color( 0.9f, 0.55f, 1 ));
			}
			if ( entry.Role == MountedNpcRole.Critter )
			{
				// Ambient creatures keep to themselves until struck.
				trooper.Faction = "wildlife";
				trooper.Health = trooper.MaxHealth = 40;
			}
			// A nonempty list also allows Sandbox to substitute the player's NPC picker choice at spawn.
			// Every fighting role carries one: an NPC that is spawned to fight but has no weapon in hand
			// stands there until something kills it.
			var equipment = heavy ? "ember_lantern" : "oracle_pulse";
			var path = global::Deadlock.DeadlockMounts.Path( $"entities/weapons/{equipment}.prefab" );
			if ( entry.Role != MountedNpcRole.Critter &&
				Directory.Get( global::Deadlock.DeadlockMounts.Ident )?.GetByPath( path )?.Tags.Contains( "weapon" ) == true
				&& GameObject.GetPrefab( path ) is { } prefab
				&& prefab.GetComponent<BaseCombatWeapon>( true ) is { UsableByNpcs: true } )
			{
				trooper.WeaponChoices = [prefab];
			}

			var animator = root.Components.Create<MountedTrooperAnimator>();
			animator.Renderer = renderer;
			animator.Animation = animation;
			animator.Graph = graph;
			animator.IdleClip = PickClip( model, entry.IdleClip, "idle" );
			animator.RunClip = PickClip( model, entry.RunClip, "run" );
			if ( lane ) animator.MarchSpeed = movement.WalkSpeed;
			npc = trooper;
		}

		npc.Renderer = renderer;
		npc.DisplayName = title;
		// A graph model's clips live in the graph; naming a sequence on it would play a clip the model lacks.
		if ( graph is null )
		{
			renderer.Sequence.Name = flying
				? PickClip( model, entry.IdleClip, "flight" ) ?? "primary_flight"
				: PickClip( model, entry.IdleClip, "idle" ) ?? "primary_idle_no_target";
			renderer.Sequence.Looping = true;
		}
		root.Enabled = true;
	}

	/// <summary>
	/// The clip an entry names, verified against the model; else one whose name carries the hint; else the
	/// model's first. A patched model that loses a clip plays something rather than nothing.
	/// </summary>
	private static string PickClip( Model model, string name, string hint )
	{
		if ( !model.TryGetData<DeadlockLegacySequences>( out var sequences ) || sequences?.Clips is not { Count: > 0 } clips )
			return null;

		if ( !string.IsNullOrEmpty( name ) && clips.Any( x => string.Equals( x.Name, name, StringComparison.OrdinalIgnoreCase ) ) )
			return name;

		return clips.FirstOrDefault( x => x.Name.Contains( hint, StringComparison.OrdinalIgnoreCase ) )?.Name ?? clips[0].Name;
	}

	private static void ConfigureMedic( DeadlockMount host, MountedLaneTrooper unit )
	{
		var properties = host.GetVData( "ability_medic_trooper_heal" )?.GetObject( "m_mapAbilityProperties" );
		float Read( string name, float fallback, float max, bool distance = false )
		{
			var text = properties?.GetObject( name )?.GetString( "m_strValue" )?.Trim();
			if ( string.IsNullOrEmpty( text ) ) return fallback;
			var meters = distance && text.EndsWith( 'm' );
			if ( !float.TryParse( meters ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) )
				return fallback;
			if ( meters ) value *= DeadlockHeroData.UnitsPerMeter;
			return float.IsFinite( value ) && value > 0 && value <= max ? value : fallback;
		}

		var support = unit.GameObject.Components.Create<MountedTrooperMedic>();
		support.Caster = unit;
		support.Cooldown = Read( "AbilityCooldown", 6, 120 );
		support.Range = Read( "AbilityCastRange", 15 * DeadlockHeroData.UnitsPerMeter, 5000, distance: true );
		support.Amount = Read( "Heal_Troopers", 80, 1000 );
	}
}

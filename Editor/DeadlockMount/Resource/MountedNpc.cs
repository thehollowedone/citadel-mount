using Deadlock;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using System;
using System.Globalization;

namespace Sandbox.Mounting.Deadlock;

/// <summary>Builds NPCs in the temporary scene owned by the mount's prefab builder.</summary>
internal static class MountedNpc
{
	private const string Trooper = "models/npc/trooper/trooper_humanoid.vmdl";
	private const string Heavy = "models/npc/trooper/trooper_melee.vmdl";
	private const string Pigeon = "models/npc_units/neutral_pigeon/neutral_pigeon.vmdl";

	internal static IEnumerable<(string Slug, string Title, string ModelPath, bool Friendly)> Catalog { get; } =
	[
		("trooper", "Trooper", Trooper, false),
		("trooper_ally", "Trooper (Ally)", Trooper, true),
		("heavy_trooper", "Heavy Trooper", Heavy, false),
		("heavy_trooper_ally", "Heavy Trooper (Ally)", Heavy, true),
		("medic_trooper", "Medic Trooper", Trooper, false),
		("medic_trooper_ally", "Medic Trooper (Ally)", Trooper, true),
		("bellkeeper", "Bellkeeper (Ally)", Heavy, true),
		("bellkeeper_rival", "Bellkeeper (Rival)", Heavy, false),
		("stormweaver", "Stormweaver (Ally)", Trooper, true),
		("stormweaver_rival", "Stormweaver (Rival)", Trooper, false),
		("neutral_pigeon", "Neutral Pigeon", Pigeon, false),
	];

	internal static bool HasAnimation( string compiledPath ) =>
		compiledPath is Trooper + "_c" or Heavy + "_c" or Pigeon + "_c";

	internal static void Build( DeadlockMount host, string slug, string title, string modelPath, bool friendly )
	{
		var model = Model.Load( global::Deadlock.DeadlockMounts.Path( modelPath ) );
		if ( model is not { IsValid: true, IsError: false } )
			throw new InvalidOperationException( $"Cannot create {title} from {modelPath}." );

		var flying = modelPath == Pigeon;
		var root = new GameObject( false, title );
		root.Tags.Add( "npc" );

		var body = new GameObject( true, "Body" );
		body.SetParent( root, false );
		var renderer = body.Components.Create<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = flying ? "primary_flight" : "primary_idle_no_target";

		var height = Math.Clamp( model.Bounds.Size.z, 12f, 110f );
		var radius = Math.Clamp( height * 0.22f, 5f, 20f );
		var hull = root.Components.Create<CapsuleCollider>();
		hull.Radius = radius;
		hull.Start = Vector3.Up * radius;
		hull.End = Vector3.Up * (height - radius);
		var rigidbody = root.Components.Create<Rigidbody>();
		rigidbody.MotionEnabled = false;
		rigidbody.Gravity = !flying;

		var animation = root.Components.Create<AnimationLayer>();
		BaseNpc npc;
		BaseCombatNpc sandbox = null;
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

			var medic = slug is "medic_trooper" or "medic_trooper_ally";
			var lane = medic || slug is "trooper" or "trooper_ally" or "heavy_trooper" or "heavy_trooper_ally";
			BaseCombatNpc trooper = lane ? root.Components.Create<MountedLaneTrooper>() : root.Components.Create<BaseCombatNpc>();
			trooper.Faction = friendly ? Factions.Ally : Factions.Enemy;
			trooper.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
			trooper.Health = modelPath == Heavy ? 150 : 100;
			// Spawned from the menu, a lane unit runs this idle brain instead of the lane controller.
			if ( lane )
			{
				sandbox = root.Components.Create<BaseCombatNpc>();
				sandbox.Enabled = false;
				sandbox.Faction = trooper.Faction;
				sandbox.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
			}
			if ( trooper is MountedLaneTrooper unit )
			{
				var heavy = modelPath == Heavy;
				var data = host.GetVData( medic ? "trooper_medic" : heavy ? "trooper_melee" : "trooper_normal" );
				float Read( string key, float fallback, float min, float max )
				{
					var value = data?.GetFloat( key, fallback ) ?? fallback;
					return float.IsFinite( value ) && value >= min && value <= max ? value : fallback;
				}

				var maxHealth = Read( "m_nMaxHealth", medic ? 350 : heavy ? 400 : 300, 1, 10000 );
				unit.Health = unit.MaxHealth = maxHealth;
				if ( sandbox is not null ) sandbox.Health = sandbox.MaxHealth = maxHealth;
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
				{
					// The current medic meshes have only preview/rest and idle sequences.
					// Keep the locomotion-capable rig and distinguish support roles by tint.
					renderer.Tint = friendly ? new Color( .45f, 1, .65f ) : new Color( 1, .55f, .65f );
					ConfigureMedic( host, unit );
				}
			}
			if ( slug is "bellkeeper" or "bellkeeper_rival" or "stormweaver" or "stormweaver_rival" )
			{
				var ability = root.Components.Create<PracticeChampion>();
				ability.Caster = trooper;
				ability.Healing = modelPath == Heavy;
				renderer.Tint = ability.Healing
					? (friendly ? new Color( 1, 0.84f, 0.44f ) : new Color( 1, 0.48f, 0.23f ))
					: (friendly ? new Color( 0.45f, 0.93f, 1 ) : new Color( 0.9f, 0.55f, 1 ));
			}
			// A nonempty list also allows Sandbox to substitute the player's NPC picker choice at spawn.
			var equipment = modelPath == Heavy ? "ember_lantern" : "oracle_pulse";
			var path = global::Deadlock.DeadlockMounts.Path( $"entities/weapons/{equipment}.prefab" );
			if ( Directory.Get( global::Deadlock.DeadlockMounts.Ident )?.GetByPath( path )?.Tags.Contains( "weapon" ) == true
				&& GameObject.GetPrefab( path ) is { } prefab
				&& prefab.GetComponent<BaseCombatWeapon>( true ) is { UsableByNpcs: true } )
			{
				trooper.WeaponChoices = [prefab];
				if ( sandbox is not null ) sandbox.WeaponChoices = trooper.WeaponChoices;
			}

			if ( sandbox is not null )
			{
				var mode = root.Components.Create<MountedNpcMode>();
				mode.SandboxBrain = sandbox;
			}

			var animator = root.Components.Create<MountedTrooperAnimator>();
			animator.Renderer = renderer;
			animator.Animation = animation;
			if ( lane ) animator.MarchSpeed = movement.WalkSpeed;
			npc = trooper;
		}

		npc.Renderer = renderer;
		npc.DisplayName = title;
		if ( sandbox is not null ) { sandbox.Renderer = renderer; sandbox.DisplayName = title; }
		root.Enabled = true;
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

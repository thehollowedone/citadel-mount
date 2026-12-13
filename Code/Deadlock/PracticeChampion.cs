using Sandbox.Npcs;
using System;

namespace Deadlock;

/// <summary>Sandbox practice roles. The host chooses and validates NPC targets at cast time.</summary>
[Hide]
public sealed partial class PracticeChampion : Component
{
	[Property] public BaseCombatNpc Caster { get; set; }
	[Property] public bool Healing { get; set; }

	private BaseCombatNpc pending;
	private float next;
	private readonly List<GameObject> flashes = [];
	private float fadeAt;

	private void ClearArcs()
	{
		foreach ( var flash in flashes )
			if ( flash.IsValid() ) flash.Destroy();
		flashes.Clear();
	}

	protected override void OnDisabled()
	{
		pending = null;
		ClearArcs();
	}

	protected override void OnUpdate()
	{
		if ( flashes.Count > 0 && Time.Now >= fadeAt )
			ClearArcs();
		if ( Scene.IsEditor || !Networking.IsHost || Time.Now < next )
			return;

		next = Time.Now + 0.2f;
		if ( !Caster.IsValid() || !Caster.Active || Caster.Health <= 0 ||
			(Caster.Faction != Factions.Ally && Caster.Faction != Factions.Enemy) )
		{
			pending = null;
			return;
		}

		var from = Caster.EyePosition;
		if ( pending is null )
		{
			pending = SelectTarget( from, 600, Caster );
			if ( pending.IsValid() )
				next = Time.Now + 0.3f;
			return;
		}

		var target = pending;
		pending = null;
		if ( !Eligible( target ) || from.DistanceSquared( target.EyePosition ) > 600 * 600 || !Visible( Caster, target ) )
			return;

		next = Time.Now + 3.5f;
		var to = target.EyePosition;
		Arc( from, to );
		if ( Healing )
		{
			target.Health = Math.Min( target.Health + 28, target.MaxHealth );
			return;
		}

		// Resolve the second segment while the first target still exists. Damage
		// callbacks may remove either participant from the scene.
		var other = SelectTarget( to, 150, target );
		Strike( target, 24 );
		if ( Caster.IsValid() && Eligible( other ) )
		{
			Arc( to, other.EyePosition );
			Strike( other, 12 );
		}
	}

	private bool Eligible( BaseCombatNpc npc )
	{
		if ( !npc.IsValid() || npc == Caster || !npc.Active || npc.Health <= 0 )
			return false;
		if ( Healing )
			return npc.Faction == Caster.Faction && npc.Health < npc.MaxHealth;
		return npc.Faction == (Caster.Faction == Factions.Ally ? Factions.Enemy : Factions.Ally);
	}

	private BaseCombatNpc SelectTarget( Vector3 point, float range, BaseCombatNpc source )
	{
		BaseCombatNpc best = null;
		float score = float.MaxValue;
		foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
		{
			if ( source == npc || !Eligible( npc ) )
				continue;
			float distance = point.DistanceSquared( npc.EyePosition );
			if ( distance > range * range )
				continue;
			var value = Healing ? (float)npc.Health / npc.MaxHealth : distance;
			if ( value >= score || !Visible( source, npc ) )
				continue;
			best = npc;
			score = value;
		}
		return best;
	}

	private bool Visible( BaseCombatNpc source, BaseCombatNpc target ) =>
		!Scene.Trace.Ray( source.EyePosition, target.EyePosition )
			.IgnoreGameObjectHierarchy( source.GameObject ).IgnoreGameObjectHierarchy( target.GameObject )
			.WithoutTags( "trigger" ).Run().Hit;

	private void Strike( BaseCombatNpc npc, float amount ) =>
		((IDamageable)npc).OnDamage( new DamageInfo { Attacker = GameObject, Position = npc.EyePosition, Damage = amount } );

	private void Arc( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer )
			return;
		var flash = new GameObject( true, "Practice arc" );
		var line = flash.Components.Create<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [from, (from + to) * 0.5f + Vector3.Up * (Healing ? 20 : 6), to];
		line.Width = 2;
		var tint = Healing ? new Color( 1, 0.8f, 0.3f ) : new Color( 0.25f, 0.85f, 1 );
		line.Color = new Gradient( new Gradient.ColorFrame( 0, tint ), new Gradient.ColorFrame( 1, tint ) );
		line.Lighting = false;
		line.CastShadows = false;
		flashes.Add( flash );
		fadeAt = Time.Now + 0.25f;
	}
}

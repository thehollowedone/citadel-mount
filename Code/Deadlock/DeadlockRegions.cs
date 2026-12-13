namespace Deadlock;

/// <summary>Queries the active map brushes on demand. Overlapping regions retain their own team and index.</summary>
[Hide]
public sealed class DeadlockRegions : Component
{
	public enum Kind { None, District, Interior, ShopTunnel, Shop, Base, NoPortals, IgnoreOutOfPlay,
		Hideout, SuspendHideout, IdolReturn, PingLocation, TrooperDetector }

	public sealed class Region
	{
		[Property] public ModelCollider Volume { get; set; }
		[Property] public Kind Type { get; set; }
		[Property] public int Team { get; set; }
		[Property] public int Index { get; set; }

		internal bool Enabled => Volume.IsValid() && Volume.Active && Volume.IsTrigger;
	}

	[Property] public List<Region> Volumes { get; set; } = [];
	private readonly List<Collider> contacts = [];

	public bool InHideout( Vector3 position ) =>
		Contains( Kind.Hideout, position ) && !Contains( Kind.SuspendHideout, position );

	internal static bool Detects( ModelCollider brush, MountedLaneTrooper unit )
	{
		if ( !brush.IsValid() || !brush.Active || !brush.IsTrigger || !unit.IsValid() || !unit.Active ||
			unit.Health <= 0 || unit.Scene != brush.Scene ) return false;
		var center = (unit.WorldPosition + unit.EyePosition) * .5f;
		return float.IsFinite( center.LengthSquared ) && brush.FindClosestPoint( center ).DistanceSquared( center ) < .0001f;
	}

	/// <summary>Test a world-space point, for example the proposed destination of a portal.</summary>
	public bool Contains( Kind type, Vector3 position, int? team = null, int? index = null )
	{
		if ( !Active || !float.IsFinite( position.LengthSquared ) ) return false;
		foreach ( var region in Volumes )
		{
			if ( region.Type != type || (team.HasValue && region.Team != team) ||
				(index.HasValue && region.Index != index) || !region.Enabled ) continue;
			if ( region.Volume.FindClosestPoint( position ).DistanceSquared( position ) < .0001f ) return true;
		}
		return false;
	}

	/// <summary>Write every active contact once into a reusable list. Call on the scene thread.</summary>
	public void GetContacts( GameObject pawn, List<Region> result )
	{
		result.Clear();
		if ( !Active || !pawn.IsValid() || !pawn.Active || pawn.Scene != Scene ) return;
		if ( pawn.GetComponent<MountedLaneTrooper>() is { } unit )
		{
			foreach ( var region in Volumes )
				if ( region.Type == Kind.TrooperDetector && Detects( region.Volume, unit ) ) result.Add( region );
			return;
		}
		var hero = pawn.GetComponent<DeadlockHero>();
		var player = pawn.GetComponent<PlayerController>();
		bool physical = player is { Active: true } && player.Body.IsValid() && !player.Body.Tags.Has( "noclip" );
		if ( !physical && !hero.IsValid() ) return;
		foreach ( var region in Volumes )
		{
			if ( !region.Enabled || region.Type == Kind.TrooperDetector ) continue;
			if ( hero.IsValid() && hero.TouchesVolume( region.Volume ) )
			{
				result.Add( region );
				continue;
			}
			if ( !physical ) continue;
			contacts.Clear();
			region.Volume.GetTouching( contacts );
			foreach ( var shape in contacts )
			{
				if ( !shape.IsValid() || shape.IsTrigger || shape.GetComponentInParent<PlayerController>() != player ) continue;
				result.Add( region );
				break;
			}
		}
		contacts.Clear();
	}
}

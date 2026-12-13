using System;

namespace Deadlock;

public sealed partial class DeadlockPracticeTarget
{
	[Property] public string AuraPath { get; set; }
	[Property] public string AuraConfig { get; set; }
	[Property] public string ImpactPath { get; set; }
	[Sync( SyncFlags.FromHost )] public bool ProtectionVisible { get; private set; }
	private DeadlockParticleEffect aura, impact, crown;
	private string crownPath;
	private float checkIn, impactCooldown, impactLife;
	private bool auraUnavailable;

	private bool NearView( Vector3 point )
	{
		var camera = Scene.Camera;
		return !Application.IsDedicatedServer && camera.IsValid() && camera.WorldPosition.DistanceSquared( point ) < 3600 * 3600;
	}

	private void ClearProtectionEffects()
	{
		if ( aura.IsValid() ) aura.GameObject.Destroy();
		if ( impact.IsValid() ) impact.GameObject.Destroy();
		if ( crown.IsValid() ) crown.GameObject.Destroy();
		aura = impact = crown = null;
		crownPath = null;
		checkIn = impactCooldown = impactLife = 0;
		auraUnavailable = false;
		if ( Networking.IsHost ) ProtectionVisible = false;
	}

	private DeadlockParticleEffect CreateEffect( string name, DeadlockParticleSystem resource )
	{
		var child = new GameObject( GameObject, true, name );
		child.NetworkMode = NetworkMode.Never;
		var effect = child.Components.Create<DeadlockParticleEffect>( false );
		effect.Particle = resource;
		return effect;
	}

	private void UpdateWalkerCrown( bool visible )
	{
		// The model's team-relative settings map the friendly variant to the
		// teal "_enemy" resource. Both preview drivers follow head_fx at CP0.
		string path = null;
		if ( visible )
		{
			var viewer = DeadlockSouls.ViewerTeam( Scene, Scene.GetSystem<DeadlockSoulLedger>() );
			path = viewer == DefendingTeam ? "particles/npc/tier2boss/tier2_boss_head_enemy_ambient.vpcf" :
				"particles/npc/tier2boss/tier2_boss_head_ambient.vpcf";
		}
		if ( path == crownPath ) return;
		if ( crown.IsValid() ) crown.GameObject.Destroy();
		crown = null;
		crownPath = null;
		if ( path == null || Body is not SkinnedModelRenderer skin || skin.GetAttachment( "head_fx" ) is not { } point ) return;
		crownPath = path;
		if ( DeadlockParticleSystem.Load( path ) is not { Definition: not null } resource ) return;
		crown = CreateEffect( "Walker crown", resource );
		crown.WorldTransform = point;
		var follow = crown.GameObject.Components.Create<DeadlockMapAttachment>();
		follow.ParentRenderer = skin;
		follow.AttachmentName = "head_fx";
		crown.Enabled = true;
	}

	private void UpdateProtectionEffects()
	{
		if ( impactCooldown > 0 ) impactCooldown -= Time.Delta;
		if ( impact.IsValid() && (impactLife -= Time.Delta) <= 0 )
		{
			impact.GameObject.Destroy();
			impact = null;
		}
		if ( string.IsNullOrEmpty( AuraPath ) || string.IsNullOrEmpty( AuraConfig ) ) return;
		if ( DamageTaken < TotalHealth && (checkIn -= Time.Delta) > 0 ) return;
		checkIn = .2f;
		if ( Networking.IsHost ) ProtectionVisible = Protected();
		bool visible = DamageTaken < TotalHealth && NearView( WorldPosition );
		if ( AuraConfig == "tier2" ) UpdateWalkerCrown( visible );
		if ( !ProtectionVisible || !visible )
		{
			if ( aura.IsValid() ) aura.GameObject.Destroy();
			aura = null;
			return;
		}
		if ( aura.IsValid() || auraUnavailable ) return;
		auraUnavailable = true;
		var resource = DeadlockParticleSystem.Load( AuraPath );
		var config = resource?.Definition?.Data.GetArray( "m_controlPointConfigurations" )?
			.FirstOrDefault( x => x.GetStringProperty( "m_name" ) == AuraConfig );
		if ( config?.GetArray( "m_drivers" ) is not { } drivers ) return;
		// These two control points hold scalar dimensions, not transformed world positions.
		var values = new List<DeadlockControlPointValue>();
		foreach ( var driver in drivers )
		{
			int cp = driver.GetInt32Property( "m_iControlPoint" );
			if ( cp is not (1 or 2) || driver.GetStringProperty( "m_iAttachType" ) != "PATTACH_WORLDORIGIN" ) continue;
			var v = driver.GetFloatArray( "m_vecOffset" );
			if ( v.Length != 3 || !(v[0] is > 0 and <= 4096) || v[1] != 0 || v[2] != 0 ) continue;
			values.Add( new() { ControlPoint = cp, Value = Vector3.Forward * v[0] } );
		}
		if ( values.Count != 2 || values[0].ControlPoint == values[1].ControlPoint ) return;
		aura = CreateEffect( "Objective protection", resource );
		aura.ControlPointValues = values;
		aura.Enabled = true;
		auraUnavailable = false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowProtectionImpact( Vector3 at, Vector3 direction )
	{
		if ( !Active || !NearView( at ) ) return;
		if ( !impact.IsValid() )
		{
			var resource = DeadlockParticleSystem.Load( ImpactPath );
			if ( resource?.Definition is null ) return;
			impact = CreateEffect( "Protection impact", resource );
		}
		impact.WorldPosition = at;
		impact.ControlPointValues.Clear();
		impact.ControlPointValues.Add( new() { ControlPoint = 1, Value = at } );
		// The impact children also read CP2 directly into the particle normal.
		impact.DirectionControlPoint = 2;
		impact.ControlPointValues.Add( new() { ControlPoint = 2, Value = direction } );
		if ( impact.Enabled ) impact.Play();
		else impact.Enabled = true;
		impactLife = 1;
	}
}

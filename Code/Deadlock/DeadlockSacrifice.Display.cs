using System;
using Deadlock.Particles;
using Point = System.Numerics.Vector3;

namespace Deadlock;

public sealed partial class DeadlockSacrifice
{
	[Property] public string[] SoulJoints { get; set; } = [];
	private DeadlockParticleEffect ambient, bonus;
	private SkinnedModelRenderer cabinet;
	private ParticleSystemSimulation orbs;
	private Point[] positions;
	private bool attemptedDisplay;

	private void UpdateDisplay( int stage )
	{
		// Each row draws a core and shell. Keep these local to nearby, visible cabinets.
		float range = attemptedDisplay ? 1400 : 1200;
		if ( Hidden || Scene.Camera is not { } camera || camera.WorldPosition.DistanceSquared( WorldPosition ) > range * range )
		{
			if ( attemptedDisplay ) ClearDisplay();
			return;
		}
		if ( !attemptedDisplay )
		{
			attemptedDisplay = true;
			cabinet = GetComponent<SkinnedModelRenderer>();
			if ( cabinet.IsValid() && SoulJoints is { Length: > 0 and <= 64 } )
				ambient = DisplayEffect( "particles/environment/spirit_orb_vault_ambient.vpcf", true );
		}
		if ( stage is 7 or 8 )
		{
			if ( !bonus.IsValid() ) bonus = DisplayEffect( "particles/environment/sinners_sacrifice_bonus_round.vpcf", false );
		}
		else if ( bonus.IsValid() )
		{
			bonus.GameObject.Destroy();
			bonus = null;
		}
	}

	private DeadlockParticleEffect DisplayEffect( string path, bool skinned )
	{
		if ( DeadlockParticleSystem.Load( path ) is not { Definition: not null } asset ) return null;
		var child = new GameObject( GameObject, true, skinned ? "Vault souls" : "Vault bonus" )
		{
			NetworkMode = NetworkMode.Never, LocalPosition = Vector3.Zero, LocalRotation = Rotation.Identity
		};
		var fx = child.Components.Create<DeadlockParticleEffect>( false );
		fx.Particle = asset;
		if ( skinned )
		{
			fx.PrepareSnapshot = PrepareVault;
			fx.ApplySnapshotPose = PoseVault;
		}
		fx.Loop = true;
		fx.Enabled = true;
		return fx;
	}

	private void PrepareVault( ParticleSystemSimulation root )
	{
		orbs = root.Children.FirstOrDefault( child => child.Definition.GetStringProperty( "m_hSnapshot" )?
			.EndsWith( "/soul_position_fx_curve_model.vsnap", StringComparison.Ordinal ) == true );
		if ( orbs is null ) return;
		// This snapshot has one rigid point per named joint. Its row count replaces
		// the instantaneous emitter's preview count before the first simulation tick.
		positions = new Point[SoulJoints.Length];
		var columns = new Dictionary<(string, string), System.Collections.IEnumerable> { [("position", "float3")] = positions };
		orbs.SetControlPointSnapshot( 6, Deadlock.Particles.ParticleSnapshot.Create( (uint)positions.Length, columns ) );
	}

	private void PoseVault( ParticleSystemSimulation root )
	{
		if ( orbs is null || !cabinet.IsValid() ) return;
		var particles = orbs.Particles.Current;
		for ( int i = 0; i < particles.Length; ++i )
		{
			ref var particle = ref particles[i];
			if ( i >= positions.Length || !cabinet.TryGetBoneTransform( SoulJoints[i], out var pose ) )
			{
				particle.Alpha = 0;
				continue;
			}
			positions[i] = pose.Position;
			particle.Position = particle.PositionPrevious = positions[i];
			particle.Alpha = orbs.Particles.Initial[i].Alpha;
			particle.Radius = orbs.Particles.Initial[i].Radius * MathF.Abs( pose.Scale.z );
		}
	}

	private void ClearDisplay()
	{
		if ( ambient.IsValid() )
		{
			ambient.PrepareSnapshot = null;
			ambient.ApplySnapshotPose = null;
			ambient.GameObject.Destroy();
		}
		if ( bonus.IsValid() ) bonus.GameObject.Destroy();
		ambient = bonus = null;
		cabinet = null;
		orbs = null;
		positions = null;
		attemptedDisplay = false;
	}
}

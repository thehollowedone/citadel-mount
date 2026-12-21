using System;
using System.Collections.Generic;
using System.IO;
using Deadlock;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Reads the game's surface response into a <see cref="DeadlockSurfaceTable"/>: what a footstep on a surface sounds
/// like and what a bullet on it leaves. The tables are the surface property scripts (the material a surface stands
/// on, the effect and decal group a bullet leaves, and the surface each property inherits from), the sound event
/// the footstep type names its surface samples in, and that type's sound stack for each material's level.
/// </summary>
internal sealed class SurfaceTableLoader : ResourceLoader<DeadlockMount>
{
	protected override object Load()
	{
		var bases = ReadBases();
		var materials = ReadTable( SurfaceProperties.GamePath, SurfaceProperties.ReadMaterials );
		var impacts = ReadTable( SurfaceProperties.ImpactPath, SurfaceProperties.ReadImpacts );

		var (eventName, rawSamples) = SurfaceProperties.ReadFootstepSamples( Host.MapSoundEvents );
		if ( eventName is null )
			Log.Warning( $"Deadlock surfaces: no mounted sound event declares type '{SurfaceProperties.FootstepType}', " +
				"so no surface has a footstep sample and every step keeps only its body layer." );

		var samples = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (material, paths) in rawSamples )
			samples[material] = Mounted( paths, $"{SurfaceProperties.FootstepPrefix}{material}" );

		var levels = ReadFootstepLevels( eventName );
		var responses = SurfaceProperties.Resolve( bases, materials, impacts, samples, levels );

		var surfaces = new Dictionary<string, DeadlockSurface>( StringComparer.OrdinalIgnoreCase );
		var silent = new List<string>();
		foreach ( var (name, response) in responses )
		{
			surfaces[name] = new DeadlockSurface
			{
				Name = name,
				Material = response.Material,
				Footsteps = response.Footsteps,
				FootstepDb = response.FootstepDb,
				ImpactEffect = response.Effect,
				ImpactDecal = response.Decal,
			};

			if ( response.Footsteps.Length == 0 )
				silent.Add( $"{name} (material '{response.Material}')" );
		}

		var layered = surfaces.Values.Count( x => x.Footsteps.Length > 0 );
		Log.Info( $"Deadlock surfaces: read {surfaces.Count} surface properties; {layered} play a footstep surface " +
			$"sample from the {samples.Count} materials '{eventName ?? "no event"}' names, {silent.Count} stay silent" +
			(silent.Count > 0 ? $" ({string.Join( ", ", silent )})." : ".") );

		return new DeadlockSurfaceTable { Surfaces = surfaces };
	}

	private Dictionary<string, string> ReadBases()
	{
		if ( !Host.FileExists( SurfaceProperties.DefinitionsPath ) )
		{
			Log.Warning( $"Deadlock surfaces: the game ships no {SurfaceProperties.DefinitionsPath}, so no surface " +
				"inherits another and every one the scripts leave out takes the default response." );
			return [];
		}

		try
		{
			return SurfaceProperties.ReadBases( Host.ReadFile( SurfaceProperties.DefinitionsPath, 1024 * 1024 ) );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or KV3FormatException
			or FormatException or InvalidCastException )
		{
			Log.Warning( $"Deadlock surfaces: couldn't read {SurfaceProperties.DefinitionsPath}: {e.Message}" );
			return [];
		}
	}

	private Dictionary<string, T> ReadTable<T>( string path, Func<string, Dictionary<string, T>> read )
	{
		if ( !Host.FileExists( path ) )
		{
			Log.Warning( $"Deadlock surfaces: the game ships no {path}; what it says is left out." );
			return [];
		}

		try
		{
			return read( System.Text.Encoding.UTF8.GetString( Host.ReadFile( path, 1024 * 1024 ) ) );
		}
		catch ( Exception e ) when ( e is IOException or NotSupportedException or KV3FormatException or FormatException
			or InvalidCastException )
		{
			Log.Warning( $"Deadlock surfaces: couldn't read {path}: {e.Message}" );
			return [];
		}
	}

	/// <summary>Each material's level from the sound stack the footstep type names.</summary>
	private Dictionary<string, float> ReadFootstepLevels( string eventName )
	{
		if ( eventName is null )
			return [];

		var path = $"soundstacks/soundstack_{SurfaceProperties.FootstepType}.vsndstck_c";
		if ( !Host.FileExists( path ) )
		{
			Log.Warning( $"Deadlock surfaces: the game ships no {path}; surface samples play at the event's own level." );
			return [];
		}

		try
		{
			var stack = new ResourceFile( Host.ReadFile( path, 1024 * 1024 ) ).ReadKeyValues( "DATA" )
				?? throw new InvalidDataException( "no DATA block" );

			return SurfaceProperties.ReadFootstepLevels( stack );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or KV3FormatException
			or FormatException or InvalidCastException )
		{
			Log.Warning( $"Deadlock surfaces: couldn't read {path}: {e.Message}" );
			return [];
		}
	}

	/// <summary>
	/// A material's samples as the mount plays them, and the ones the archive has no file for named once: a sample
	/// the mount cannot load is a step on that material missing a layer.
	/// </summary>
	private string[] Mounted( string[] paths, string source )
	{
		var mounted = new List<string>( paths.Length );
		var missing = new List<string>();

		foreach ( var path in paths.Select( CompiledWorld.NormalizePath ) )
		{
			if ( DeadlockMount.IsMapSound( path + "_c" ) && Host.FileExists( path + "_c" ) )
				mounted.Add( $"mount://{Host.Ident}/{path}" );
			else
				missing.Add( path );
		}

		if ( missing.Count > 0 )
			Log.Warning( $"Deadlock surfaces: {source} names {missing.Count} samples the archives do not hold " +
				$"({string.Join( ", ", missing )}); the surface plays without them." );

		return [.. mounted];
	}
}

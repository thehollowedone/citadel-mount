using System;
using System.IO;

namespace Sandbox.Mounting.Deadlock;

public sealed partial class DeadlockMount
{
	private readonly Dictionary<string, Model> _legacyAnimatedModels = new( StringComparer.OrdinalIgnoreCase );

	internal Model LoadLegacyAnimatedModel( string path ) => LoadLegacyAnimatedModel( path, 0 );

	internal Model LoadLegacyAnimatedModel( string path, int textureLevel )
	{
		path = CompiledWorld.NormalizePath( path );
		if ( !path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) || !FileExists( path + "_c" ) )
			return null;

		var key = textureLevel > 0 ? ReducedName( path, textureLevel ) : path;
		if ( _legacyAnimatedModels.TryGetValue( key, out var model ) )
			return model;

		try
		{
			var data = new CompiledModel( ReadFile( path + "_c" ) );
			model = new ModelImporter( this, data, $"deadlock:legacy/{key}", textureLevel ).Import( includeLegacyAnimation: true );
		}
		catch ( Exception error ) when ( error is IOException or InvalidDataException or NotSupportedException or InvalidOperationException )
		{
			Log.Warning( $"Couldn't load embedded animations for '{path}': {error.Message}" );
		}

		_legacyAnimatedModels[key] = model;
		return model;
	}
}

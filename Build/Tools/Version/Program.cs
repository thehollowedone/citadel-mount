using System.Globalization;
using System.Security.Cryptography;
using System.Text;

// The mount's version is a digest of the tree it was built from, never a number written by hand: an install can then
// be matched against the sources that produced it, and two builds of one tree carry the same version while any edit
// moves it. Build\build-mount.cmd runs this before the package build and deadlock.csproj imports what it writes.
namespace Sandbox;

static class Program
{
	// Everything the package compiles or ships: game and mount sources, the package project and its thumbnails, the
	// shader sources staged beside them.
	static readonly string[] Roots = ["Code", "Editor/DeadlockMount", "Build/MountPackage", "Assets/shaders"];

	static int Main( string[] args )
	{
		string root = null;
		string output = null;

		for ( int i = 0; i + 1 < args.Length; i += 2 )
		{
			if ( args[i] == "--root" ) root = args[i + 1];
			else if ( args[i] == "--out" ) output = args[i + 1];
			else return Fail( $"unknown argument {args[i]}" );
		}

		if ( root is null || output is null ) return Fail( "usage: version --root <project folder> --out <props file>" );

		root = Path.GetFullPath( root );

		// Sorted by the normalised relative path, so the digest does not depend on the order a file system lists files.
		var files = new SortedDictionary<string, string>( StringComparer.Ordinal );
		foreach ( var name in Roots )
		{
			var folder = Path.Combine( root, name );
			if ( !Directory.Exists( folder ) ) return Fail( $"missing source folder {name}" );

			foreach ( var path in Directory.EnumerateFiles( folder, "*", SearchOption.AllDirectories ) )
			{
				var key = Key( root, path );
				if ( key is not null ) files[key] = path;
			}
		}

		byte[] digest;
		using ( var hash = IncrementalHash.CreateHash( HashAlgorithmName.SHA256 ) )
		{
			foreach ( var (key, path) in files )
			{
				var bytes = File.ReadAllBytes( path );
				hash.AppendData( Encoding.UTF8.GetBytes( $"{key}\0{bytes.Length}\0" ) );
				hash.AppendData( bytes );
			}

			digest = hash.GetHashAndReset();
		}

		// An assembly version is four 16-bit fields, so the first eight bytes of the digest become the whole of it.
		var version = string.Join( '.', Enumerable.Range( 0, 4 ).Select( i => (digest[i * 2] << 8 | digest[i * 2 + 1]).ToString( CultureInfo.InvariantCulture ) ) );
		var content = Convert.ToHexString( digest ).ToLowerInvariant();
		var props = $"""
			<?xml version="1.0" encoding="utf-8"?>
			<Project>
			  <!-- Written by Build\Tools\Version from the source tree; Build\build-mount.cmd regenerates it. -->
			  <PropertyGroup>
			    <AssemblyVersion>{version}</AssemblyVersion>
			    <InformationalVersion>sha256-{content[..16]}</InformationalVersion>
			    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
			  </PropertyGroup>
			</Project>
			""".ReplaceLineEndings( "\n" ) + "\n";

		var full = Path.GetFullPath( output );
		Directory.CreateDirectory( Path.GetDirectoryName( full ) );
		// Left untouched when nothing changed: the package project imports this file, and a fresh timestamp would
		// dirty the build inputs for no reason.
		if ( !File.Exists( full ) || File.ReadAllText( full ) != props ) File.WriteAllText( full, props, new UTF8Encoding( false ) );

		Console.WriteLine( $"version: {version} from {files.Count} files, sha256 {content[..16]}" );
		return 0;
	}

	static string Key( string root, string path )
	{
		var relative = Path.GetRelativePath( root, path ).Replace( '\\', '/' );
		foreach ( var segment in relative.Split( '/' ) )
			if ( segment.Equals( "bin", StringComparison.OrdinalIgnoreCase ) || segment.Equals( "obj", StringComparison.OrdinalIgnoreCase ) )
				return null;
		return relative.ToLowerInvariant();
	}

	static int Fail( string reason )
	{
		Console.Error.WriteLine( reason );
		return 1;
	}
}

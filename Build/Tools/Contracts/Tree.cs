using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Sandbox.Build.Contracts;

/// <summary>The tree under check: its source files and the types they declare, partials merged.</summary>
internal sealed class Tree
{
	/// <summary>
	/// The package files that carry the markers the s&box compiler would insert. The standalone MSBuild package runs
	/// no project compiler, so a component missing from these never ticks in the installed mount.
	/// </summary>
	public static readonly string[] Registrations =
	[
		"Build/MountPackage/MountUpdates.cs",
		"Build/MountPackage/MountAnimationUpdates.cs",
	];

	public readonly string Root;
	public readonly List<SourceText> Files = [];

	/// <summary>The registration files, read as trees of their own so their rows are not mistaken for components.</summary>
	public readonly List<TypeModel> Registered = [];

	/// <summary>The harness cases: scripts the package project never compiles, so nothing else reads them.</summary>
	public readonly List<SourceText> Cases = [];

	public readonly Dictionary<string, List<TypeModel>> Types = [];

	private Tree( string root )
	{
		Root = root;
	}

	public static Tree Load( string root )
	{
		var tree = new Tree( Path.GetFullPath( root ) );

		foreach ( var folder in new[] { "Code", Path.Combine( "Editor", "DeadlockMount" ) } )
		{
			var path = Path.Combine( tree.Root, folder );
			if ( !Directory.Exists( path ) )
				throw new DirectoryNotFoundException( $"No '{folder}' under '{tree.Root}'." );

			foreach ( var file in Directory.EnumerateFiles( path, "*.cs", SearchOption.AllDirectories ).OrderBy( x => x, StringComparer.Ordinal ) )
			{
				if ( file.Contains( $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}" ) )
					continue;

				var relative = Path.GetRelativePath( tree.Root, file ).Replace( '\\', '/' );
				var text = new SourceText( relative, file, File.ReadAllText( file ) );
				tree.Files.Add( text );

				foreach ( var type in text.Types() )
				{
					tree.Types.TryAdd( type.Key, [] );
					tree.Types[type.Key].Add( type );
				}
			}
		}

		foreach ( var path in Registrations )
		{
			var file = Path.Combine( tree.Root, path.Replace( '/', Path.DirectorySeparatorChar ) );
			tree.Registered.AddRange( new SourceText( path, file, File.ReadAllText( file ) ).Types() );
		}

		foreach ( var file in Directory.EnumerateFiles( Path.Combine( tree.Root, "Build", "Tests" ), "*.csx" ).OrderBy( x => x, StringComparer.Ordinal ) )
		{
			var relative = Path.GetRelativePath( tree.Root, file ).Replace( '\\', '/' );
			tree.Cases.Add( new SourceText( relative, file, File.ReadAllText( file ) ) );
		}

		return tree;
	}

	/// <summary>Whether <paramref name="name"/> is a field or property of any declaration of this type.</summary>
	public static string MemberType( List<TypeModel> partials, string name )
	{
		foreach ( var type in partials )
			if ( type.Members.TryGetValue( name, out var memberType ) )
				return memberType;

		return null;
	}
}

/// <summary>
/// What the installed engine's own metadata says its value types expose. The check reads the assembly rather than a
/// hand-written list so an engine update that adds or drops a member moves the check with it.
/// </summary>
internal sealed class EngineMetadata
{
	public const string DefaultEnginePath = @"C:\Program Files (x86)\Steam\steamapps\common\sbox";

	private readonly Dictionary<string, HashSet<string>> _members = new( StringComparer.Ordinal );

	public EngineMetadata( string enginePath )
	{
		var managed = Path.Combine( enginePath, "bin", "managed" );
		var system = Path.Combine( managed, "Sandbox.System.dll" );

		if ( !File.Exists( system ) )
			throw new FileNotFoundException( $"No engine at '{enginePath}': '{system}' is missing. Pass --engine or set FACEPUNCH_ENGINE." );

		// The math types all live in Sandbox.System today; scan the whole folder so a move cannot make the check
		// silently report every member as missing.
		foreach ( var file in Directory.EnumerateFiles( managed, "Sandbox.*.dll" ).OrderBy( x => x, StringComparer.Ordinal ) )
		{
			try
			{
				Read( file );
			}
			catch ( BadImageFormatException )
			{
				// A native or resource-only file in the folder; it declares no types.
			}
		}
	}

	public IReadOnlyCollection<string> Types => _members.Keys;
	public bool Knows( string type ) => _members.ContainsKey( type );

	public bool Exposes( string type, string member ) => _members.TryGetValue( type, out var members ) && members.Contains( member );

	/// <summary>What the type exposes, in the reader's terms: a compiler's own backing fields are not its names.</summary>
	public string Describe( string type ) =>
		_members.TryGetValue( type, out var members )
			? $"{type} exposes {string.Join( ", ", members.Where( x => !x.StartsWith( '<' ) ).OrderBy( x => x, StringComparer.Ordinal ) )}"
			: $"{type} is not in the engine assemblies";

	private void Read( string file )
	{
		using var stream = File.OpenRead( file );
		using var pe = new PEReader( stream );
		if ( !pe.HasMetadata )
			return;

		var md = pe.GetMetadataReader();
		var names = new[] { "Vector2", "Vector3", "Vector4", "BBox", "Angles", "Rotation" };

		foreach ( var handle in md.TypeDefinitions )
		{
			var type = md.GetTypeDefinition( handle );
			var name = md.GetString( type.Name );
			if ( !names.Contains( name ) || !md.GetString( type.Namespace ).Equals( "", StringComparison.Ordinal ) )
				continue;

			var members = _members.TryGetValue( name, out var known ) ? known : _members[name] = new HashSet<string>( StringComparer.Ordinal );
			foreach ( var field in type.GetFields() )
				members.Add( md.GetString( md.GetFieldDefinition( field ).Name ) );

			foreach ( var property in type.GetProperties() )
				members.Add( md.GetString( md.GetPropertyDefinition( property ).Name ) );
		}
	}
}

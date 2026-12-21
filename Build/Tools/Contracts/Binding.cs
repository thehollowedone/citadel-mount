using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sandbox.Build.Contracts;

/// <summary>
/// CM-7's other half. A script that parses is not a script that binds: a case that calls an internal member, or
/// passes an argument no overload takes, parses clean, builds nothing, and stops at run time before it asserts a
/// row. The mount assembly the gate already builds holds the types a case names, so binding each case against it
/// and the engine assemblies decides those errors here.
/// </summary>
internal static class Binding
{
	public const string MountAssembly = "Build/mount/citadel/package.local.deadlockmount.dll";

	/// <summary>
	/// What a case reads unqualified. Sandbox is the namespace of the types a case names - Scene, GameObject,
	/// Vector3, CloneConfig - and its internal game namespace carries Log; the rest are the BCL usings and Razor's
	/// two, which s&amp;box compiles a script with.
	/// </summary>
	private static readonly string[] Imports =
	[
		"global using Sandbox;",
		"global using System;",
		"global using System.Collections.Generic;",
		"global using System.Linq;",
		"global using System.Threading.Tasks;",
		"global using static Sandbox.Internal.GlobalGameNamespace;",
		"global using Microsoft.AspNetCore.Components;",
		"global using Microsoft.AspNetCore.Components.Rendering;",
	];

	/// <summary>
	/// A case is compiled as the body of an async method rather than as a script submission. The editor's
	/// <c>run_csharp</c> evaluates top-level statements with a return value either way, and a method body also sees
	/// what the class derives from - the cases call <c>ReferenceEquals</c> and the editor runs them, while a script
	/// submission reports that name missing.
	/// </summary>
	private const string Opening = """
		static class CaseScript
		{
			public static async System.Threading.Tasks.Task<object> Run()
			{
		""";

	private const string Closing = "\n#line default\n\t\t}\n\t}\n";

	/// <summary>
	/// A marker the case runner replaces before a case runs: <c>// VIEW_CONTROLS</c> carries view-controls.csx and
	/// <c>// WORLD_SIGNATURE</c> carries world-signature.csx, both of which are snippets and not cases. The marker
	/// names the file, so the list of them is read from the cases rather than written here.
	/// </summary>
	private static readonly Regex Marker = new( @"// (?<name>[A-Z][A-Z0-9_]{2,})\b", RegexOptions.Compiled );

	private static readonly CSharpParseOptions Options = CSharpParseOptions.Default
		.WithLanguageVersion( LanguageVersion.Preview );

	private static readonly CSharpCompilationOptions Compilation = new(
		OutputKind.DynamicallyLinkedLibrary,
		allowUnsafe: true,
		nullableContextOptions: NullableContextOptions.Disable,
		concurrentBuild: false );

	/// <summary>
	/// Binds every case and returns one violation per binding error, with the time the stage took. Nothing is
	/// executed, and each compilation is dropped once its diagnostics are read.
	/// </summary>
	public static (List<Violation> Violations, TimeSpan Elapsed) Run( Tree tree, string enginePath, Stats stats )
	{
		var violations = new List<Violation>();
		if ( tree.Cases.Count == 0 )
			return (violations, TimeSpan.Zero);

		var assembly = Path.Combine( tree.Root, MountAssembly.Replace( '/', Path.DirectorySeparatorChar ) );
		var game = GameAssembly( enginePath );

		if ( !File.Exists( assembly ) )
		{
			Console.WriteLine( $"cases: case binding not run: no mount assembly at {MountAssembly}, which the package stage writes" );
			return (violations, TimeSpan.Zero);
		}

		if ( !File.Exists( game ) )
		{
			Console.WriteLine( $"cases: case binding not run: no sandbox game assembly beside the engine at {game}" );
			return (violations, TimeSpan.Zero);
		}

		// A package older than the tree would read a member the source has already made public as missing, so the
		// stage names the file that moved instead of reporting the mismatch as a case's fault.
		if ( Stale( tree, assembly ) is { } newer )
		{
			Console.WriteLine( $"cases: case binding not run: {newer} is newer than the mount assembly; build the package to bind the cases" );
			return (violations, TimeSpan.Zero);
		}

		// The runner writes the capture folder into a case before it runs; the token reads as an undefined name
		// otherwise, in a case and in the snippet it inlines alike.
		var tests = Path.Combine( tree.Root, "Build", "Tests" );
		var capture = "\"" + tests.Replace( '\\', '/' ) + "\"";
		var inlines = Inlines( tree.Cases, tests, capture );

		// The clock covers the whole stage: reading an assembly's metadata is a real part of what binding costs.
		var clock = Stopwatch.StartNew();
		var references = References( enginePath, assembly, game );
		stats.Add( "CM-7 metadata references", references.Count );

		foreach ( var file in tree.Cases )
		{
			if ( IsSnippet( file, inlines ) )
			{
				stats.Add( "CM-7 snippets inlined rather than bound" );
				continue;
			}

			stats.Add( "CM-7 scripts bound" );

			foreach ( var error in Binds( file, Body( file, inlines, capture ), references ) )
			{
				stats.Add( "CM-7 binding errors" );

				// The mapped span names the file the text came from: the case, or the snippet it inlined.
				var span = error.Location.GetMappedLineSpan();

				violations.Add( new Violation( "CM-7", span.Path.Length > 0 ? span.Path : file.Path,
					span.StartLinePosition.Line + 1,
					$"the script does not bind: {error.Id} {error.GetMessage()}" ) );
			}
		}

		clock.Stop();
		stats.Add( "CM-7 binding milliseconds", (int)clock.ElapsedMilliseconds );

		return (violations, clock.Elapsed);
	}

	/// <summary>The errors one case reports once it is compiled against the mount.</summary>
	private static IEnumerable<Diagnostic> Binds( SourceText file, string body, List<MetadataReference> references )
	{
		// The case's own text is mapped back to the line it is written on, so a diagnostic names that line.
		var script = string.Join( "\n", Imports ) + "\n" + Opening + $"\n#line 1 \"{file.Path}\"\n" + body + Closing;
		var tree = CSharpSyntaxTree.ParseText( script, Options, file.Path );
		var name = "case_" + Path.GetFileNameWithoutExtension( file.Path ).Replace( '-', '_' );

		var compilation = CSharpCompilation.Create( name, [tree], references, Compilation );

		return compilation.GetDiagnostics().Where( x => x.Severity == DiagnosticSeverity.Error );
	}

	/// <summary>
	/// A case's text with the markers the runner substitutes filled in. An inlined snippet is mapped to its own
	/// file and the case's numbering resumes after it, so an error names the file and line it is written on.
	/// </summary>
	private static string Body( SourceText file, List<(string Token, string Text, string Path)> inlines, string capture )
	{
		var text = file.Raw.Replace( "__CAPTURE_DIR__", capture );
		var body = new StringBuilder();
		var at = 0;

		while ( true )
		{
			var marker = inlines
				.Select( x => (x.Token, x.Text, x.Path, Offset: text.IndexOf( x.Token, at, StringComparison.Ordinal )) )
				.Where( x => x.Offset >= 0 )
				.OrderBy( x => x.Offset )
				.ThenByDescending( x => x.Token.Length )
				.FirstOrDefault();

			if ( marker.Token is null )
			{
				body.Append( text, at, text.Length - at );
				return body.ToString();
			}

			// The line the case resumes on is counted in the text being built, since a substituted token shifts
			// the offsets the case's own line starts were measured at.
			var line = 1 + text.AsSpan( 0, marker.Offset ).Count( '\n' );

			body.Append( text, at, marker.Offset - at );
			body.Append( "#line 1 \"" ).Append( marker.Path ).Append( "\"\n" ).Append( marker.Text )
				.Append( "\n#line " ).Append( line ).Append( ' ' ).Append( '"' ).Append( file.Path ).Append( "\"\n" );

			at = marker.Offset + marker.Token.Length;
		}
	}

	/// <summary>The snippets the cases inline, by marker, read from the runner's own subjects beside the cases.</summary>
	private static List<(string Token, string Text, string Path)> Inlines( List<SourceText> cases, string tests, string capture )
	{
		var stems = cases.ToDictionary( x => Path.GetFileNameWithoutExtension( x.Path ), x => x.Path,
			StringComparer.OrdinalIgnoreCase );

		var inlines = new Dictionary<string, (string Text, string Path)>( StringComparer.Ordinal );

		foreach ( var file in cases )
			foreach ( Match marker in Marker.Matches( file.Raw ) )
			{
				var stem = marker.Groups["name"].Value.ToLowerInvariant().Replace( '_', '-' );
				if ( !stems.TryGetValue( stem, out var path ) || inlines.ContainsKey( marker.Value ) )
					continue;

				var absolute = Path.Combine( tests, stem + ".csx" );
				if ( File.Exists( absolute ) )
					inlines[marker.Value] = (File.ReadAllText( absolute ).Replace( "__CAPTURE_DIR__", capture ), path);
			}

		return inlines.Select( x => (x.Key, x.Value.Text, x.Value.Path) ).ToList();
	}

	/// <summary>Whether this file is inlined into a case rather than run on its own.</summary>
	private static bool IsSnippet( SourceText file, List<(string Token, string Text, string Path)> inlines )
	{
		var marker = "// " + Path.GetFileNameWithoutExtension( file.Path ).ToUpperInvariant().Replace( '-', '_' );

		return inlines.Any( x => x.Token == marker );
	}

	/// <summary>The sandbox game a case runs inside: Player, PlayerInventory and the movement modes are its types.</summary>
	private static string GameAssembly( string enginePath ) =>
		Path.Combine( enginePath, "addons", "sandbox", ".bin", "package.facepunch.sandbox.dll" );

	/// <summary>
	/// The metadata a case compiles against: the runtime this tool runs on, every Sandbox assembly the engine ships,
	/// the game, and the mount. Built once and shared, since reading an assembly's metadata is the whole cost.
	/// </summary>
	private static List<MetadataReference> References( string enginePath, string assembly, string game )
	{
		var managed = Path.Combine( enginePath, "bin", "managed" );
		var files = new List<string>();

		if ( AppContext.GetData( "TRUSTED_PLATFORM_ASSEMBLIES" ) is string trusted )
			files.AddRange( trusted.Split( Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries ) );

		files.AddRange( Directory.EnumerateFiles( managed, "Sandbox*.dll" )
			.Where( x => !x.EndsWith( "Sandbox.Generator.dll", StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( x => x, StringComparer.Ordinal ) );

		files.Add( Path.Combine( managed, "Microsoft.AspNetCore.Components.dll" ) );
		files.Add( game );
		files.Add( assembly );

		var references = new List<MetadataReference>( files.Count );
		foreach ( var file in files )
		{
			try
			{
				references.Add( MetadataReference.CreateFromFile( file ) );
			}
			catch ( Exception error ) when ( error is IOException or BadImageFormatException )
			{
				// A native or resource-only file beside the managed ones; it carries no metadata to bind against.
			}
		}

		return references;
	}

	/// <summary>The source the mount assembly is built from that was edited after it was built, if any.</summary>
	private static string Stale( Tree tree, string assembly )
	{
		var built = File.GetLastWriteTimeUtc( assembly );
		var sources = tree.Files.Select( x => x.Absolute )
			.Concat( tree.Registered.Select( x => x.File.Absolute ) )
			.Where( File.Exists )
			.OrderBy( x => x, StringComparer.Ordinal );

		foreach ( var source in sources )
			if ( File.GetLastWriteTimeUtc( source ) > built )
				return Path.GetRelativePath( tree.Root, source ).Replace( '\\', '/' );

		return null;
	}
}

using System;
using System.IO;
using System.Linq;

namespace Sandbox.Build.Contracts;

/// <summary>
/// Runs the source checks of docs/regression-guards.md. Usage: <c>contracts [--root &lt;repo&gt;] [--engine &lt;sbox&gt;]
/// [--explain] [--bind]</c>. Exit 0 when the tree holds every invariant, 1 when it breaks one (each is printed as a
/// named violation), 2 when the check could not run at all - a scanner that cannot see the engine must not report a
/// clean tree. <c>--bind</c> compiles the harness cases against the built mount instead of running the checks.
/// </summary>
internal static class Program
{
	private static int Main( string[] args )
	{
		string root = null;
		string engine = null;
		var explain = false;
		var bind = false;

		for ( var i = 0; i < args.Length; i++ )
		{
			switch ( args[i] )
			{
				case "--root" when i + 1 < args.Length:
					root = args[++i];
					break;
				case "--engine" when i + 1 < args.Length:
					engine = args[++i];
					break;
				case "--explain":
					explain = true;
					break;
				case "--bind":
					bind = true;
					break;
				case "--help":
				case "-h":
					Console.WriteLine( "usage: contracts [--root <repo>] [--engine <sbox folder>] [--explain] [--bind]" );
					return 0;
				default:
					Console.Error.WriteLine( $"contracts: unknown argument '{args[i]}'" );
					return 2;
			}
		}

		root = Path.GetFullPath( root ?? FindRoot() );
		engine = engine ?? Environment.GetEnvironmentVariable( "FACEPUNCH_ENGINE" ) ?? EngineMetadata.DefaultEnginePath;

		Tree tree;
		EngineMetadata metadata;

		try
		{
			tree = Tree.Load( root );
			metadata = new EngineMetadata( engine );
		}
		catch ( Exception error ) when ( error is IOException or DirectoryNotFoundException or BadImageFormatException )
		{
			Console.Error.WriteLine( $"contracts: {error.Message}" );
			return 2;
		}

		var stats = new Stats();

		if ( bind )
			return Binds( tree, engine, stats, explain );

		var violations = Checks.Run( tree, metadata, stats )
			.OrderBy( x => x.Path, StringComparer.Ordinal )
			.ThenBy( x => x.Line )
			.ToList();

		foreach ( var violation in violations )
			Console.WriteLine( violation );

		if ( explain )
			foreach ( var line in stats.Lines() )
				Console.WriteLine( $"  examined {line}" );

		Console.WriteLine( violations.Count == 0
			? $"Contracts: {tree.Files.Count} files, {tree.Types.Count} types, {Checks.Count} checks, no violations."
			: $"Contracts: {violations.Count} violation(s) across {tree.Files.Count} files." );

		return violations.Count == 0 ? 0 : 1;
	}

	/// <summary>
	/// The binding stage: compiles each harness case against the built mount, which decides the errors a parse
	/// cannot see. A run with no mount assembly, or one older than the tree, prints why it did not bind and exits 0.
	/// </summary>
	private static int Binds( Tree tree, string engine, Stats stats, bool explain )
	{
		var (violations, elapsed) = Binding.Run( tree, engine, stats );

		foreach ( var violation in violations )
			Console.WriteLine( violation );

		if ( explain )
			foreach ( var line in stats.Lines() )
				Console.WriteLine( $"  examined {line}" );

		Console.WriteLine( elapsed > TimeSpan.Zero
			? $"Cases: {tree.Cases.Count} scripts bound in {elapsed.TotalSeconds:F1}s, " +
				(violations.Count == 0 ? "no violations." : $"{violations.Count} violation(s).")
			: $"Cases: {tree.Cases.Count} scripts, binding not run." );

		return violations.Count == 0 ? 0 : 1;
	}

	/// <summary>The nearest folder above the current directory or the tool that holds the package project.</summary>
	private static string FindRoot()
	{
		foreach ( var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory } )
		{
			for ( var folder = new DirectoryInfo( start ); folder is not null; folder = folder.Parent )
				if ( File.Exists( Path.Combine( folder.FullName, "deadlockmount.sbproj" ) ) )
					return folder.FullName;
		}

		throw new DirectoryNotFoundException( "contracts: no deadlockmount.sbproj above the working directory. Pass --root." );
	}
}

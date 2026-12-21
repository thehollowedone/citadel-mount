using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sandbox.Build.Contracts;

/// <summary>
/// CM-7: every harness case is a script the compiler would take. The gate builds the package project, which compiles
/// no .csx, so a case that does not compile stays invisible until it runs, where it reports no rows and reads as a
/// case that asserts nothing.
/// </summary>
internal static class Cases
{
	/// <summary>
	/// Script kind at the newest language version: a case is a script, and the check must never report a construct
	/// the compiler accepts. The engine's own Roslyn does the parse, so this reading matches the one that runs.
	/// </summary>
	private static readonly CSharpParseOptions Options = CSharpParseOptions.Default
		.WithKind( SourceCodeKind.Script )
		.WithLanguageVersion( LanguageVersion.Preview );

	public static IEnumerable<Violation> Run( Tree tree, Stats stats )
	{
		foreach ( var file in tree.Cases )
		{
			stats.Add( "CM-7 script files parsed" );

			var script = CSharpSyntaxTree.ParseText( file.Raw, Options, file.Path );
			var diagnostics = script.GetDiagnostics().ToList();
			var errors = diagnostics.Where( x => x.Severity == DiagnosticSeverity.Error ).ToList();
			var elements = TupleElements( script ).ToList();
			var duplicates = Duplicates( script ).ToList();

			stats.Add( "CM-7 syntax errors", errors.Count );
			stats.Add( "CM-7 syntax warnings", diagnostics.Count - errors.Count );
			stats.Add( "CM-7 tuple elements read", elements.Count );
			stats.Add( "CM-7 duplicate locals", duplicates.Count );

			foreach ( var error in errors )
				yield return new Violation( "CM-7", file.Path,
					error.Location.GetLineSpan().StartLinePosition.Line + 1,
					$"the script does not parse: {error.Id} {error.GetMessage()}" );

			foreach ( var element in elements )
				if ( element.Name == "Rest" )
					yield return new Violation( "CM-7", file.Path, element.Line,
						"a tuple element is named 'Rest', which CS8126 disallows at any position: the script does not compile" );

			foreach ( var (name, line) in duplicates )
				yield return new Violation( "CM-7", file.Path, line,
					$"'{name}' is declared twice in one block, which is CS0128 once the script compiles: the case stops " +
					"before it asserts anything" );
		}
	}

	/// <summary>
	/// The names a case gives its tuple elements, in an expression and in a type. Two of the compiler's declaration
	/// rules are decided while binding rather than while parsing, and binding a case needs the whole mount assembly:
	/// the reserved element name here, a repeated local in <see cref="Duplicates"/>. Both are settled by the syntax
	/// tree alone, so they are read here.
	/// </summary>
	private static IEnumerable<(string Name, int Line)> TupleElements( SyntaxTree script )
	{
		foreach ( var node in script.GetRoot().DescendantNodes() )
		{
			IEnumerable<SyntaxToken> tokens = node switch
			{
				TupleExpressionSyntax expression => expression.Arguments
					.Where( x => x.NameColon is not null ).Select( x => x.NameColon.Name.Identifier ),
				TupleTypeSyntax type => type.Elements.Select( x => x.Identifier ),
				_ => Enumerable.Empty<SyntaxToken>(),
			};

			foreach ( var token in tokens )
				if ( token.IsKind( SyntaxKind.IdentifierToken ) )
					yield return (token.ValueText, token.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
		}
	}

	/// <summary>
	/// The locals one block declares under the same name. Scopes this walk does not enter - a switch section, a loop's
	/// own variable, an out variable - are left to the run.
	/// </summary>
	private static IEnumerable<(string Name, int Line)> Duplicates( SyntaxTree script )
	{
		foreach ( var node in script.GetRoot().DescendantNodesAndSelf() )
		{
			var seen = new HashSet<string>( StringComparer.Ordinal );

			foreach ( var declaration in Locals( node ) )
				foreach ( var variable in declaration.Declaration.Variables )
					if ( !seen.Add( variable.Identifier.ValueText ) )
						yield return (variable.Identifier.ValueText,
							variable.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
		}
	}

	/// <summary>The local declarations a node holds as its own statements: a block's, or a script's top level.</summary>
	private static IEnumerable<LocalDeclarationStatementSyntax> Locals( SyntaxNode node )
	{
		switch ( node )
		{
			case BlockSyntax block:
				return block.Statements.OfType<LocalDeclarationStatementSyntax>();

			case CompilationUnitSyntax unit:
				return unit.Members.OfType<GlobalStatementSyntax>()
					.Select( x => x.Statement )
					.OfType<LocalDeclarationStatementSyntax>();

			default:
				return [];
		}
	}
}

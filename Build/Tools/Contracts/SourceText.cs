using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Sandbox.Build.Contracts;

/// <summary>
/// One C# file, with comments and literals blanked so braces, declarations and member access can be read without
/// a compiler. Offsets and line numbers are those of the original file: blanking keeps every character position
/// and every newline.
/// </summary>
internal sealed class SourceText
{
	public readonly string Path;
	public readonly string Absolute;
	public readonly string Code;

	/// <summary>The file as written. A catch names what it dropped inside a string, which <see cref="Code"/> blanks.</summary>
	public readonly string Raw;

	private readonly int[] _lineStarts;
	private readonly int[] _depth;

	public SourceText( string path, string absolute, string raw )
	{
		Path = path;
		Absolute = absolute;
		Raw = raw;
		Code = Blank( raw );
		_lineStarts = LineStarts( raw );
		_depth = Depths( Code );
	}

	public int LineOf( int offset )
	{
		var last = _lineStarts[^1];
		var index = Array.BinarySearch( _lineStarts, Math.Clamp( offset, 0, last ) );

		return index >= 0 ? index + 1 : ~index;
	}

	/// <summary>Brace depth before the character at <paramref name="offset"/>.</summary>
	public int DepthBefore( int offset ) => offset <= 0 ? 0 : _depth[Math.Min( offset - 1, _depth.Length - 1 )];

	/// <summary>The offset of the brace that closes the one at <paramref name="open"/>, or -1.</summary>
	public int MatchBrace( int open )
	{
		var inside = DepthBefore( open ) + 1;
		for ( var i = open + 1; i < Code.Length; i++ )
			if ( Code[i] == '}' && DepthBefore( i ) == inside )
				return i;

		return -1;
	}

	private static int[] LineStarts( string raw )
	{
		var starts = new List<int> { 0 };
		for ( var i = 0; i < raw.Length; i++ )
			if ( raw[i] == '\n' )
				starts.Add( i + 1 );

		return starts.ToArray();
	}

	private static int[] Depths( string code )
	{
		var depth = new int[code.Length];
		var current = 0;
		for ( var i = 0; i < code.Length; i++ )
		{
			if ( code[i] == '{' ) current++;
			else if ( code[i] == '}' ) current--;
			depth[i] = current;
		}

		return depth;
	}

	/// <summary>
	/// Replaces every comment, string and character literal with spaces. An interpolated string is blanked whole,
	/// holes included, so the braces inside a hole never count toward the depth.
	/// </summary>
	private static string Blank( string text )
	{
		var chars = text.ToCharArray();
		var i = 0;

		while ( i < chars.Length )
		{
			var c = chars[i];

			if ( c == '/' && At( chars, i + 1 ) == '/' )
			{
				while ( i < chars.Length && chars[i] != '\n' )
					chars[i++] = ' ';
			}
			else if ( c == '/' && At( chars, i + 1 ) == '*' )
			{
				chars[i++] = ' ';
				chars[i++] = ' ';
				while ( i < chars.Length && !(chars[i] == '*' && At( chars, i + 1 ) == '/') )
				{
					if ( chars[i] != '\n' ) chars[i] = ' ';
					i++;
				}

				for ( var end = 0; end < 2 && i < chars.Length; end++ )
					chars[i++] = ' ';
			}
			else if ( c == '"' || (c is '@' or '$' && StartsString( chars, i )) )
			{
				i = SkipString( chars, i );
			}
			else if ( c == '\'' )
			{
				i = SkipChar( chars, i );
			}
			else
			{
				i++;
			}
		}

		return new string( chars );
	}

	private static char At( char[] chars, int i ) => i >= 0 && i < chars.Length ? chars[i] : '\0';

	private static bool StartsString( char[] chars, int i )
	{
		var j = i;
		while ( j < chars.Length && chars[j] is '@' or '$' )
			j++;

		return At( chars, j ) == '"';
	}

	private static int SkipString( char[] chars, int start )
	{
		// A verbatim string keeps its backslashes and doubles its quotes; neither form may end before its own quote.
		var i = start;
		var verbatim = false;
		while ( i < chars.Length && chars[i] is '@' or '$' )
		{
			if ( chars[i] == '@' ) verbatim = true;
			i++;
		}

		if ( At( chars, i ) != '"' )
			return i;

		i++;
		while ( i < chars.Length )
		{
			if ( verbatim && chars[i] == '"' && At( chars, i + 1 ) == '"' )
			{
				i += 2;
				continue;
			}

			if ( !verbatim && chars[i] == '\\' )
			{
				i += 2;
				continue;
			}

			if ( chars[i] == '"' )
			{
				i++;
				break;
			}

			// An interpolated string's hole is left to be read as code, so the braces inside it count toward the
			// depth and a nested string literal in the hole still blanks itself. The quote that ends this literal
			// is the first unescaped one either way.
			i++;
		}

		for ( var j = start; j < i; j++ )
			if ( chars[j] != '\n' )
				chars[j] = ' ';

		return i;
	}

	private static int SkipChar( char[] chars, int start )
	{
		var i = start + 1;
		while ( i < chars.Length && chars[i] != '\'' )
			i += chars[i] == '\\' ? 2 : 1;

		if ( i < chars.Length ) i++;
		for ( var j = start; j < i; j++ )
			if ( chars[j] != '\n' )
				chars[j] = ' ';

		return i;
	}

	private static readonly Regex TypeDeclaration = new(
		@"\b(?:class|struct|record|interface)\s+(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled );

	private static readonly Regex NamespaceDeclaration = new(
		@"^\s*namespace\s+(?<name>[\w.]+)", RegexOptions.Compiled | RegexOptions.Multiline );

	private static readonly Regex Member = new(
		@"^[ \t]*(?:\[[^\]]*\][ \t]*)*" +
		@"(?:(?:public|private|protected|internal|static|readonly|const|new|volatile|required|partial|unsafe|extern|override|virtual|sealed|async|abstract)[ \t]+)*" +
		@"(?<type>[A-Za-z_][\w<>\[\],.?]*(?:\s*\?)?)[ \t]+(?<name>@?[A-Za-z_]\w*)[ \t]*(?=[=;{(]|\s*=>)",
		RegexOptions.Compiled | RegexOptions.Multiline );

	internal static readonly Regex Call = new(
		@"\b(?<name>[A-Za-z_]\w*)\s*\(", RegexOptions.Compiled );

	private static readonly HashSet<string> NotCalls =
	[
		"if", "for", "foreach", "while", "switch", "return", "new", "typeof", "nameof", "sizeof", "using", "lock",
		"catch", "when", "var", "is", "as", "await", "throw", "else", "do", "case", "fixed", "checked", "unchecked",
		"stackalloc", "default", "in", "out", "ref", "base", "this",
	];

	/// <summary>The namespace this file declares, empty for the global one.</summary>
	public string Namespace
	{
		get
		{
			var match = NamespaceDeclaration.Match( Code );

			return match.Success ? match.Groups["name"].Value : "";
		}
	}

	/// <summary>The keywords an unqualified call-shaped token can be, none of which is a call to a method.</summary>
	public static bool NotACall( string name ) => NotCalls.Contains( name );

	/// <summary>The classes, structs and records this file declares at its own top level.</summary>
	public List<TypeModel> Types()
	{
		var types = new List<TypeModel>();

		// A nested type is not this tree's subject: its members would shadow the outer class's names (a row struct
		// with a Vector4 Color makes every later Color.White read as that field), so only the namespace's own
		// declarations are read.
		var namespaceBlock = Regex.IsMatch( Code, @"\bnamespace\s+[\w.]+\s*\{" );
		var outside = namespaceBlock ? 1 : 0;

		foreach ( Match match in TypeDeclaration.Matches( Code ) )
		{
			if ( DepthBefore( match.Index ) != outside )
				continue;

			var open = Code.IndexOf( '{', match.Index );
			if ( open < 0 || DepthBefore( open ) != outside )
				continue;

			var close = MatchBrace( open );
			if ( close < 0 )
				continue;

			var type = new TypeModel( match.Groups["name"].Value, Namespace, this, open, close,
				Bases( Code[(match.Index + match.Length)..open] ) );
			ReadMembers( type );
			types.Add( type );
		}

		return types;
	}

	/// <summary>
	/// The types this declaration lists after its colon, without namespaces or type arguments. Read as text, so a
	/// generic argument holding a comma does not split an entry.
	/// </summary>
	private static List<string> Bases( string tail )
	{
		var colon = -1;
		var depth = 0;
		for ( var i = 0; i < tail.Length; i++ )
		{
			if ( tail[i] is '<' or '(' ) depth++;
			else if ( tail[i] is '>' or ')' ) depth--;
			else if ( tail[i] == ':' && depth == 0 )
			{
				colon = i;
				break;
			}
		}

		var bases = new List<string>();
		if ( colon < 0 )
			return bases;

		var list = tail[(colon + 1)..];
		var where = Regex.Match( list, @"\bwhere\b" );
		if ( where.Success )
			list = list[..where.Index];

		depth = 0;
		var start = 0;
		for ( var i = 0; i <= list.Length; i++ )
		{
			if ( i < list.Length )
			{
				var c = list[i];
				if ( c is '<' or '(' or '[' ) depth++;
				else if ( c is '>' or ')' or ']' ) depth--;
				else if ( c != ',' || depth != 0 ) continue;
			}

			var name = list[start..i];
			start = i + 1;

			var generic = name.IndexOf( '<' );
			if ( generic >= 0 )
				name = name[..generic];

			var dot = name.LastIndexOf( '.' );
			if ( dot >= 0 )
				name = name[(dot + 1)..];

			name = name.Trim();
			if ( name.Length > 0 )
				bases.Add( name );
		}

		return bases;
	}

	private void ReadMembers( TypeModel type )
	{
		foreach ( Match match in Member.Matches( Code, type.BodyStart ) )
		{
			if ( match.Index > type.BodyEnd )
				break;

			if ( DepthBefore( match.Index ) != type.BodyDepth + 1 )
				continue;

			var name = match.Groups["name"].Value.TrimStart( '@' );
			var tail = match.Index + match.Length;
			var isMethod = tail < Code.Length && Code[tail] == '(';

			if ( isMethod )
			{
				var method = ReadMethod( name, match.Index + match.Length - 1, type.BodyEnd );
				if ( method is not null )
					type.Methods.Add( method );

				continue;
			}

			type.Members.TryAdd( name, match.Groups["type"].Value.Trim() );
		}
	}

	private MethodModel ReadMethod( string name, int paren, int typeEnd )
	{
		var body = BodyOf( paren, typeEnd );
		if ( body < 0 )
			return null;

		var end = Code[body] == '{' ? MatchBrace( body ) : ExpressionEnd( body );
		if ( end < 0 )
			return null;

		return new MethodModel( name, this, paren, body, end );
	}

	/// <summary>The `{` that opens the body after the parameter list at <paramref name="paren"/>, or the `=>`.</summary>
	private int BodyOf( int paren, int limit )
	{
		var depth = 0;
		for ( var i = paren; i < limit; i++ )
		{
			switch ( Code[i] )
			{
				case '(':
					depth++;
					break;
				case ')':
					depth--;
					break;
				case '{' when depth == 0:
					return i;
				case '=' when depth == 0 && i + 1 < Code.Length && Code[i + 1] == '>':
					return i;
				case ';' when depth == 0:
					return -1;
			}
		}

		return -1;
	}

	private int ExpressionEnd( int arrow )
	{
		for ( var i = arrow; i < Code.Length; i++ )
			if ( Code[i] == ';' && DepthBefore( i ) == DepthBefore( arrow ) )
				return i;

		return -1;
	}
}

/// <summary>One type declaration and what its body holds.</summary>
internal sealed class TypeModel
{
	public readonly string Name;
	public readonly string Namespace;
	public readonly SourceText File;
	public readonly int BodyStart;
	public readonly int BodyEnd;

	/// <summary>What this declaration lists after its colon: the base type and the interfaces, by bare name.</summary>
	public readonly List<string> Bases;

	public readonly Dictionary<string, string> Members = [];
	public readonly List<MethodModel> Methods = [];

	public TypeModel( string name, string @namespace, SourceText file, int bodyStart, int bodyEnd, List<string> bases )
	{
		Name = name;
		Namespace = @namespace;
		File = file;
		BodyStart = bodyStart;
		BodyEnd = bodyEnd;
		Bases = bases;
	}

	public int BodyDepth => File.DepthBefore( BodyStart );

	/// <summary>Key that ties the partial declarations of one type together.</summary>
	public string Key => $"{Namespace}.{Name}";

	public string Source => File.Code.Substring( BodyStart, BodyEnd - BodyStart + 1 );
}

/// <summary>One method body, with the unqualified calls it makes.</summary>
internal sealed class MethodModel
{
	public readonly string Name;
	public readonly SourceText File;

	/// <summary>Where the parameter list opens, so a parameter's own declaration counts as in scope.</summary>
	public readonly int Signature;

	public readonly int Start;
	public readonly int End;
	public readonly HashSet<string> Calls = [];

	public MethodModel( string name, SourceText file, int signature, int start, int end )
	{
		Name = name;
		File = file;
		Signature = signature;
		Start = start;
		End = end;

		foreach ( Match match in SourceText.Call.Matches( file.Code, start ) )
		{
			if ( match.Index > end )
				break;

			var called = match.Groups["name"].Value;
			if ( !SourceText.NotACall( called ) )
				Calls.Add( called );
		}
	}

	public string Source => File.Code.Substring( Start, End - Start + 1 );

}

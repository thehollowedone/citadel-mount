using System;
using System.Collections.Generic;
using System.Text;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// A Deadlock localisation file: the loose <c>game/citadel/resource/localization/&lt;group&gt;/&lt;group&gt;_english.txt</c>
/// KeyValues1 documents, whose <c>lang { Tokens { "token" "text" } }</c> block is the game's table of words. The
/// tokens the VData points at (<c>#citadel_ability_hook_desc</c>, <c>citadel_ability_hook_t1_desc</c>,
/// <c>citadel_hotkeys_tooltip_scoreboard</c>) are keys in this table.
/// </summary>
internal sealed class LocalizationTable
{
	// A handful of nesting levels in the shipped files; this only stops a document built to exhaust the stack.
	private const int MaxDepth = 32;

	// The game's largest group is under ten thousand tokens; anything past this is not one of its files.
	private const int MaxTokens = 1 << 20;

	public IReadOnlyDictionary<string, string> Tokens { get; }

	private LocalizationTable( Dictionary<string, string> tokens ) => Tokens = tokens;

	/// <summary>One token's text, without its leading <c>#</c>.</summary>
	public bool TryGet( string token, out string text ) => Tokens.TryGetValue( token, out text );

	/// <summary>The file's token table. Throws <see cref="LocalizationFormatException"/> on text that is not one.</summary>
	public static LocalizationTable Read( ReadOnlySpan<byte> data )
	{
		var text = Encoding.UTF8.GetString( data );
		// Every one of the game's files carries a UTF-8 byte order mark, which is not part of the document.
		if ( text.Length > 0 && text[0] == '\uFEFF' )
			text = text[1..];

		return new LocalizationTable( new Parser( text ).ReadDocument() );
	}

	private sealed class Parser( string text )
	{
		private int _position;
		private int _tokens;

		public Dictionary<string, string> ReadDocument()
		{
			var table = new Dictionary<string, string>( StringComparer.Ordinal );

			// The file's root is a bare sequence of pairs — "lang" { ... } — with no braces of its own; a brace
			// there is one of the encodings the game could also ship.
			SkipTrivia();
			if ( Peek == '{' )
			{
				_position++;
				ReadPairs( 0, null, table );
				SkipTrivia();
				if ( !AtEnd )
					throw new LocalizationFormatException( _position, "The localisation file continues after its document." );
			}
			else
			{
				ReadPairs( 0, null, table );
			}

			return table;
		}

		private char Peek => _position < text.Length ? text[_position] : '\0';

		private bool AtEnd => _position >= text.Length;

		// Pairs to the closing brace of the object they sit in, or to the end of a document that has none.
		private void ReadPairs( int depth, string name, Dictionary<string, string> table )
		{
			if ( depth > MaxDepth )
				throw new LocalizationFormatException( _position, $"Nesting is deeper than {MaxDepth} levels." );

			while ( true )
			{
				SkipTrivia();
				if ( AtEnd )
				{
					// The root of a file that carries no outer braces ends at the file; an object that runs out of
					// text first is a truncated file, and its tokens are missing rather than absent.
					if ( depth > 0 )
						throw new LocalizationEndException( _position );
					return;
				}

				if ( Peek == '}' )
				{
					_position++;
					return;
				}

				var key = Peek == '"' ? ReadQuoted() : ReadBare();
				if ( key.Length == 0 )
					throw new LocalizationFormatException( _position, "A key is missing." );

				SkipTrivia();
				if ( AtEnd )
					throw new LocalizationEndException( _position );

				if ( Peek == '{' )
				{
					_position++;
					ReadPairs( depth + 1, key, table );
					continue;
				}

				// Conditional values read "[$WIN32] "text""; the condition picks one of them at runtime, and the
				// table keeps the text that follows it.
				if ( Peek == '[' )
					SkipCondition();

				var value = Peek == '"' ? ReadQuoted() : ReadBare();
				if ( !IsTableName( name ) )
					continue;

				if ( ++_tokens > MaxTokens )
					throw new LocalizationFormatException( _position, $"The file holds more than {MaxTokens} tokens." );

				table.TryAdd( key, value );
			}
		}

		private static bool IsTableName( string name ) => string.Equals( name, "Tokens", StringComparison.OrdinalIgnoreCase );

		private void SkipCondition()
		{
			var end = text.IndexOf( ']', _position + 1 );
			if ( end < 0 )
				throw new LocalizationFormatException( _position, "A value condition is not closed." );
			_position = end + 1;
			SkipTrivia();
		}

		private string ReadQuoted()
		{
			_position++;
			var value = new StringBuilder();

			while ( true )
			{
				if ( AtEnd )
					throw new LocalizationFormatException( _position, "A string is not closed." );

				var c = text[_position++];
				if ( c == '"' )
					return value.ToString();

				if ( c != '\\' )
				{
					value.Append( c );
					continue;
				}

				if ( AtEnd )
					throw new LocalizationFormatException( _position, "A string ends inside an escape." );

				var escape = text[_position++];
				switch ( escape )
				{
					case 'n': value.Append( '\n' ); break;
					case 't': value.Append( '\t' ); break;
					case 'r': break;
					// The game's text uses \" for a quote and \\ for a backslash, and drops the backslash on the
					// rest (a path in a token keeps its slashes either way).
					default: value.Append( escape ); break;
				}
			}
		}

		private string ReadBare()
		{
			var start = _position;
			while ( !AtEnd && !char.IsWhiteSpace( Peek ) && Peek is not ('{' or '}' or '"') )
				_position++;

			return text[start.._position];
		}

		// Whitespace, // line comments and /* */ block comments. The files also carry a header comment line.
		private void SkipTrivia()
		{
			while ( !AtEnd )
			{
				var c = text[_position];
				if ( char.IsWhiteSpace( c ) )
				{
					_position++;
					continue;
				}

				if ( c != '/' )
					return;

				if ( _position + 1 < text.Length && text[_position + 1] == '/' )
				{
					var end = text.IndexOf( '\n', _position );
					_position = end < 0 ? text.Length : end + 1;
					continue;
				}

				if ( _position + 1 < text.Length && text[_position + 1] == '*' )
				{
					var end = text.IndexOf( "*/", _position + 2, StringComparison.Ordinal );
					if ( end < 0 )
						throw new LocalizationFormatException( _position, "A block comment is not closed." );
					_position = end + 2;
					continue;
				}

				return;
			}
		}
	}

	// A file that stops between its values is the ordinary truncation a half-copied download leaves; it is
	// reported apart from text that says something the format does not.
	internal sealed class LocalizationEndException( int offset )
		: LocalizationFormatException( offset, "The file ends where a value is expected." );
}

/// <summary>Text that is not a localisation document, at the offset it stops being one.</summary>
internal class LocalizationFormatException( int offset, string message )
	: Exception( $"Localisation at 0x{offset:X}: {message}" )
{
	public int Offset { get; } = offset;
}

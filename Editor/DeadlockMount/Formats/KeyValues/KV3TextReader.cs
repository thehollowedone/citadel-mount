using System;
using System.Globalization;
using System.Text;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Reads the text encoding of KeyValues3: the form whose first line is
/// <c>&lt;!-- kv3 encoding:text:version{...} format:generic:version{...} --&gt;</c>, holding brace objects, bracket
/// arrays, <c>key = value</c> pairs and typed values such as <c>resource:"particles/x.vpcf"</c>. The compiled
/// resources the mount reads are the binary form <see cref="KV3Reader"/> decodes; the game's surface property
/// scripts ship as text.
/// </summary>
internal static class KV3TextReader
{
	// The game's text documents nest a handful of levels, so this only stops a document built to exhaust the stack.
	private const int MaxDepth = 64;

	// A document with more values than this is not one the game ships.
	private const int MaxValues = 1 << 22;

	/// <summary>
	/// A document's root object. Throws <see cref="KV3FormatException"/> when the text is not a KeyValues3 document.
	/// </summary>
	public static KVObject Read( ReadOnlySpan<byte> data ) => Read( Decode( data ) );

	/// <summary>A document's root object, from text that is already decoded.</summary>
	public static KVObject Read( string text ) => new Cursor( text ).ReadDocument();

	private static string Decode( ReadOnlySpan<byte> data )
	{
		var text = Encoding.UTF8.GetString( data );
		// The scripts carry a UTF-8 byte order mark, which is not part of the document.
		return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
	}

	private sealed class Cursor( string text )
	{
		private int _position;
		private int _values;

		public KVObject ReadDocument()
		{
			var root = ReadValue( 0 ) as KVObject
				?? throw new KV3FormatException( _position, "KeyValues3 text root is not an object." );

			SkipTrivia();
			if ( !AtEnd )
				throw new KV3FormatException( _position, "KeyValues3 text continues after its root object." );

			return root;
		}

		private char Peek => _position < text.Length ? text[_position] : '\0';

		private bool AtEnd => _position >= text.Length;

		private object ReadValue( int depth )
		{
			if ( depth > MaxDepth )
				throw new KV3FormatException( _position, $"Nesting is deeper than {MaxDepth} levels." );

			if ( ++_values > MaxValues )
				throw new KV3FormatException( _position, $"The document holds more than {MaxValues} values." );

			SkipTrivia();
			if ( AtEnd )
				throw new KV3FormatException( _position, "The document ends where a value is expected." );

			return Peek switch
			{
				'{' => ReadObject( depth ),
				'[' => ReadArray( depth ),
				'"' => ReadQuoted(),
				_ => ReadAtom( depth ),
			};
		}

		private KVObject ReadObject( int depth )
		{
			_position++;
			var result = new KVObject();

			while ( true )
			{
				SkipTrivia();
				if ( AtEnd )
					throw new KV3FormatException( _position, "An object is not closed." );

				if ( Peek == '}' )
				{
					_position++;
					return result;
				}

				var key = Peek == '"' ? ReadQuoted() : ReadBareKey();
				SkipTrivia();
				if ( AtEnd || Peek != '=' )
					throw new KV3FormatException( _position, $"'{key}' has no value after it." );

				_position++;
				result[key] = ReadValue( depth + 1 );

				SkipTrivia();
				if ( !AtEnd && Peek == ',' )
					_position++;
			}
		}

		private object[] ReadArray( int depth )
		{
			_position++;
			var result = new System.Collections.Generic.List<object>();

			while ( true )
			{
				SkipTrivia();
				if ( AtEnd )
					throw new KV3FormatException( _position, "An array is not closed." );

				if ( Peek == ']' )
				{
					_position++;
					return result.ToArray();
				}

				result.Add( ReadValue( depth + 1 ) );

				SkipTrivia();
				if ( !AtEnd && Peek == ',' )
					_position++;
			}
		}

		private string ReadQuoted()
		{
			_position++;
			var value = new StringBuilder();

			while ( true )
			{
				if ( AtEnd )
					throw new KV3FormatException( _position, "A string is not closed." );

				var c = text[_position++];
				if ( c == '"' )
					return value.ToString();

				if ( c != '\\' )
				{
					value.Append( c );
					continue;
				}

				if ( AtEnd )
					throw new KV3FormatException( _position, "A string ends inside an escape." );

				var escape = text[_position++];
				switch ( escape )
				{
					case 'n': value.Append( '\n' ); break;
					case 'r': value.Append( '\r' ); break;
					case 't': value.Append( '\t' ); break;
					case 'b': value.Append( '\b' ); break;
					case 'f': value.Append( '\f' ); break;
					case 'u':
						if ( _position + 4 > text.Length ||
							!ushort.TryParse( text.AsSpan( _position, 4 ), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code ) )
							throw new KV3FormatException( _position, "A \\u escape is not four hex digits." );
						value.Append( (char)code );
						_position += 4;
						break;
					default: value.Append( escape ); break;
				}
			}
		}

		private string ReadBareKey()
		{
			var start = _position;
			while ( !AtEnd && !IsKeyEnd( Peek ) )
				_position++;

			if ( _position == start )
				throw new KV3FormatException( start, "An object key is missing." );

			return text[start.._position];
		}

		/// <summary>
		/// A value with no quotes: a number, a flag, or the type tag of a typed value (<c>resource:"..."</c>), in
		/// which case the value after the colon is the one that counts.
		/// </summary>
		private object ReadAtom( int depth )
		{
			var start = _position;
			while ( !AtEnd && !IsAtomEnd( Peek ) )
				_position++;

			var token = text[start.._position];
			if ( token.Length == 0 )
				throw new KV3FormatException( start, "A value is missing." );

			// resource:"x", string:"x", file:"x": the tag says what the value is, and every one is a name.
			if ( !AtEnd && Peek == ':' )
			{
				_position++;
				return ReadValue( depth );
			}

			if ( token is "true" )
				return true;
			if ( token is "false" )
				return false;
			if ( token is "null" )
				return null;

			if ( long.TryParse( token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signed ) )
				return signed;
			if ( ulong.TryParse( token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsigned ) )
				return unsigned;
			if ( double.TryParse( token, NumberStyles.Float, CultureInfo.InvariantCulture, out var real ) )
				return real;

			return token;
		}

		private static bool IsKeyEnd( char c ) => char.IsWhiteSpace( c ) || c is '{' or '[' or ']' or '}' or '=' or ',' or '"';

		private static bool IsAtomEnd( char c ) => char.IsWhiteSpace( c ) || c is '{' or '[' or ']' or '}' or '=' or ',' or ':' or '"';

		/// <summary>
		/// Whitespace, <c>//</c> and <c>/* */</c> comments, and the <c>&lt;!-- --&gt;</c> header line.
		/// </summary>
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

				if ( c != '/' && c != '<' )
					return;

				if ( c == '/' && _position + 1 < text.Length && text[_position + 1] == '/' )
				{
					var end = text.IndexOf( '\n', _position );
					_position = end < 0 ? text.Length : end + 1;
					continue;
				}

				if ( c == '/' && _position + 1 < text.Length && text[_position + 1] == '*' )
				{
					var end = text.IndexOf( "*/", _position + 2, StringComparison.Ordinal );
					if ( end < 0 )
						throw new KV3FormatException( _position, "A block comment is not closed." );
					_position = end + 2;
					continue;
				}

				if ( c == '<' && text.AsSpan( _position ).StartsWith( "<!--" ) )
				{
					var end = text.IndexOf( "-->", _position + 4, StringComparison.Ordinal );
					if ( end < 0 )
						throw new KV3FormatException( _position, "A header comment is not closed." );
					_position = end + 3;
					continue;
				}

				return;
			}
		}
	}
}

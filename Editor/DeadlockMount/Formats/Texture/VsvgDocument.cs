using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// A compiled panorama vector graphic (a <c>.vsvg_c</c>, the file a stylesheet names with a <c>.vsvg</c> URL),
/// read back out of its DATA block and rasterized into the pixels a texture is made from. Panorama's compiler
/// keeps the authored SVG document in the resource, so the reader takes the text between the document's
/// <c>&lt;svg&gt;</c> and <c>&lt;/svg&gt;</c> tags and fills its shapes; it does not decompile the compiled draw
/// list.
/// <para>
/// The subset covers what the interface's icons are authored with: <c>path</c>, <c>rect</c>, <c>circle</c>,
/// <c>ellipse</c>, <c>polygon</c> and <c>polyline</c> inside <c>g</c> groups, filled with a solid colour and
/// honouring <c>fill-rule</c>, <c>fill-opacity</c> and <c>opacity</c>. What the reader cannot paint — a stroke, a
/// gradient fill, a <c>use</c> of a symbol — is named in <see cref="Unsupported"/>, so a loader can say what it
/// left out instead of drawing silently less than the file holds.
/// </para>
/// </summary>
internal sealed class VsvgDocument
{
	// Scanlines per pixel row, and the horizontal span coverage is exact, so a curve's edge is smooth.
	const int SubSamples = 4;

	/// <summary>The longest side a raster is made at, in pixels; an icon is authored far smaller than this.</summary>
	internal const int MaxSide = 512;

	readonly List<Shape> shapes = [];

	/// <summary>The document's authored size, from its <c>viewBox</c>.</summary>
	public float ViewX { get; private set; }
	public float ViewY { get; private set; }
	public float ViewWidth { get; private set; } = 1;
	public float ViewHeight { get; private set; } = 1;

	/// <summary>The element names this document held and the reader could not paint, in document order.</summary>
	public List<string> Unsupported { get; } = [];

	sealed class Shape
	{
		public readonly List<Polygon> Polygons = [];
		public bool EvenOdd;
		public float R, G, B, A = 1;
	}

	sealed class Polygon
	{
		public readonly List<(float X, float Y)> Points = [];

		public void Add( float x, float y )
		{
			if ( !float.IsFinite( x ) || !float.IsFinite( y ) ) return;
			if ( Points.Count > 0 )
			{
				var last = Points[^1];
				if ( MathF.Abs( last.X - x ) < 1e-5f && MathF.Abs( last.Y - y ) < 1e-5f ) return;
			}
			Points.Add( (x, y) );
		}

		public float MinX { get; private set; } = float.MaxValue;
		public float MinY { get; private set; } = float.MaxValue;
		public float MaxY { get; private set; } = float.MinValue;

		public void Measure()
		{
			foreach ( var (x, y) in Points )
			{
				MinX = MathF.Min( MinX, x );
				MinY = MathF.Min( MinY, y );
				MaxY = MathF.Max( MaxY, y );
			}
		}
	}

	/// <summary>
	/// Reads the SVG text out of a compiled vector graphic. The resource's DATA block holds the authored
	/// document as UTF-8 between its root tags.
	/// </summary>
	public static VsvgDocument Read( byte[] data )
	{
		var resource = new ResourceFile( data );
		if ( resource.FindBlock( "DATA" ) is not { Size: > 0 } block )
			throw new InvalidDataException( "The vector graphic has no DATA block." );

		var text = Encoding.UTF8.GetString( resource.GetBlockData( block ) );
		int open = text.IndexOf( "<svg", StringComparison.Ordinal );
		int close = text.LastIndexOf( "</svg>", StringComparison.Ordinal );
		if ( open < 0 || close < open )
			throw new InvalidDataException( "The vector graphic holds no SVG document." );

		var document = new VsvgDocument();
		document.Parse( text[open..(close + "</svg>".Length)] );
		if ( document.ViewWidth <= 0 || document.ViewHeight <= 0 )
			throw new InvalidDataException( "The vector graphic's document has no size." );

		return document;
	}

	/// <summary>
	/// The document drawn into RGBA8888 pixels at <paramref name="scale"/> times its authored size, no side larger
	/// than <see cref="MaxSide"/>. A pixel's colour is the document's and its alpha is its coverage.
	/// </summary>
	public byte[] Rasterize( int scale, out int width, out int height )
	{
		scale = Math.Max( 1, scale );
		float longest = MathF.Max( ViewWidth, ViewHeight );
		if ( longest * scale > MaxSide ) scale = Math.Max( 1, (int)(MaxSide / longest) );

		width = Math.Max( 1, (int)MathF.Round( ViewWidth * scale ) );
		height = Math.Max( 1, (int)MathF.Round( ViewHeight * scale ) );
		float sx = width / ViewWidth, sy = height / ViewHeight;

		// Colour is kept premultiplied while the shapes composite; a texture holds it straight.
		var color = new float[width * height * 3];
		var alpha = new float[width * height];
		var coverage = new float[width * height];

		foreach ( var shape in shapes )
		{
			Array.Clear( coverage );
			Fill( coverage, width, height, shape.Polygons, sx, sy, shape.EvenOdd );

			for ( var i = 0; i < coverage.Length; i++ )
			{
				float covered = Math.Clamp( coverage[i], 0f, 1f );
				if ( covered <= 0 ) continue;
				float a = covered * shape.A;
				float keep = 1 - a;
				color[i * 3] = shape.R * a + color[i * 3] * keep;
				color[i * 3 + 1] = shape.G * a + color[i * 3 + 1] * keep;
				color[i * 3 + 2] = shape.B * a + color[i * 3 + 2] * keep;
				alpha[i] = a + alpha[i] * keep;
			}
		}

		var pixels = new byte[width * height * 4];
		for ( var i = 0; i < alpha.Length; i++ )
		{
			float a = Math.Clamp( alpha[i], 0f, 1f );
			pixels[i * 4 + 3] = (byte)Math.Clamp( (int)MathF.Round( a * 255f ), 0, 255 );
			if ( a <= 0 ) continue;
			pixels[i * 4] = (byte)Math.Clamp( (int)MathF.Round( color[i * 3] / a * 255f ), 0, 255 );
			pixels[i * 4 + 1] = (byte)Math.Clamp( (int)MathF.Round( color[i * 3 + 1] / a * 255f ), 0, 255 );
			pixels[i * 4 + 2] = (byte)Math.Clamp( (int)MathF.Round( color[i * 3 + 2] / a * 255f ), 0, 255 );
		}
		return pixels;
	}

	/// <summary>
	/// Adds one shape's coverage: <see cref="SubSamples"/> scanlines to the pixel row, each span between the
	/// row's crossings accumulated exactly across the columns it covers. Every subpath of the shape crosses the
	/// row together, so a hole is subtracted under <paramref name="evenOdd"/> (or turned by opposite winding
	/// under the nonzero rule) instead of being filled over the shape it belongs to.
	/// </summary>
	static void Fill( float[] coverage, int width, int height, List<Polygon> polygons, float sx, float sy, bool evenOdd )
	{
		int first = height, last = 0;
		foreach ( var polygon in polygons )
		{
			if ( polygon.Points.Count < 3 ) continue;
			polygon.Measure();
			first = Math.Min( first, Math.Max( 0, (int)MathF.Floor( polygon.MinY * sy ) ) );
			last = Math.Max( last, Math.Min( height, (int)MathF.Ceiling( polygon.MaxY * sy ) ) );
		}
		if ( last <= first ) return;

		var spanning = new List<(float X, int Direction)>( 64 );

		for ( var row = first; row < last; row++ )
		{
			for ( var sub = 0; sub < SubSamples; sub++ )
			{
				float y = (row + (sub + .5f) / SubSamples) / sy;
				spanning.Clear();

				foreach ( var polygon in polygons )
				{
					int count = polygon.Points.Count;
					if ( count < 3 ) continue;

					for ( var i = 0; i < count; i++ )
					{
						var (x0, y0) = polygon.Points[i];
						var (x1, y1) = polygon.Points[(i + 1) % count];
						if ( y1 == y0 ) continue;
						bool down = y1 > y0;
						if ( y < (down ? y0 : y1) || y >= (down ? y1 : y0) ) continue;
						spanning.Add( ((x0 + (y - y0) / (y1 - y0) * (x1 - x0)) * sx, down ? 1 : -1) );
					}
				}

				if ( spanning.Count < 2 ) continue;
				spanning.Sort( static ( a, b ) => a.X.CompareTo( b.X ) );

				int winding = 0;
				for ( var i = 0; i < spanning.Count - 1; i++ )
				{
					winding += spanning[i].Direction;
					bool inside = evenOdd ? (i % 2) == 0 : winding != 0;
					if ( inside ) Span( coverage, width, row, spanning[i].X, spanning[i + 1].X );
				}
			}
		}
	}

	static void Span( float[] coverage, int width, int row, float from, float to )
	{
		float left = MathF.Max( 0, from ), right = MathF.Min( width, to );
		if (right <= left) return;

		int at = row * width;
		int first = Math.Clamp( (int)MathF.Floor( left ), 0, width - 1 );
		int last = Math.Clamp( (int)MathF.Floor( right - 1e-4f ), 0, width - 1 );
		if ( first == last )
		{
			coverage[at + first] += (right - left) / SubSamples;
			return;
		}

		coverage[at + first] += (first + 1 - left) / SubSamples;
		for ( var i = first + 1; i < last; i++ ) coverage[at + i] += 1f / SubSamples;
		coverage[at + last] += (right - last) / SubSamples;
	}

	// ---- the document ----

	struct Paint
	{
		public float R, G, B, A;
		public float StrokeR, StrokeG, StrokeB, StrokeA, StrokeWidth;
		public bool EvenOdd;
	}

	/// <summary>Walks the element tree, carrying the fill a group hands its children down with it.</summary>
	void Parse( string body )
	{
		var stack = new Stack<Paint>();
		var paint = new Paint { A = 1 };
		stack.Push( paint );
		int at = 0;
		// The depth of a definition the reader is inside. What a <defs>, <clipPath> or <mask> holds paints
		// nothing on its own, so its subtree is walked past instead of drawn at the document's origin.
		int skipping = 0;

		while ( at < body.Length )
		{
			int open = body.IndexOf( '<', at );
			if ( open < 0 ) break;
			int close = body.IndexOf( '>', open );
			if ( close < 0 ) break;

			var tag = body[(open + 1)..close].Trim();
			at = close + 1;

			if ( tag.StartsWith( "!--", StringComparison.Ordinal ) )
			{
				int end = body.IndexOf( "-->", open, StringComparison.Ordinal );
				at = end < 0 ? body.Length : end + 3;
				continue;
			}
			if ( tag.StartsWith( "!", StringComparison.Ordinal ) || tag.StartsWith( "?", StringComparison.Ordinal ) ) continue;

			if ( tag.Length > 0 && tag[0] == '/' )
			{
				if ( skipping > 0 ) skipping--;
				else if ( stack.Count > 1 ) stack.Pop();
				paint = stack.Peek();
				continue;
			}

			bool selfClosing = tag.EndsWith( "/", StringComparison.Ordinal );
			if ( selfClosing ) tag = tag[..^1];

			int space = tag.IndexOfAny( [' ', '\t', '\n', '\r'] );
			string name = space < 0 ? tag : tag[..space];
			var attributes = Attributes( space < 0 ? "" : tag[space..] );

			if ( skipping > 0 )
			{
				if ( !selfClosing ) skipping++;
				continue;
			}

			if ( IsDefinition( name ) )
			{
				if ( !selfClosing ) skipping = 1;
				continue;
			}

			if ( name.Equals( "svg", StringComparison.OrdinalIgnoreCase ) )
			{
				Measure( attributes );
				continue;
			}

			var inherited = paint;
			var own = new Paint
			{
				R = inherited.R, G = inherited.G, B = inherited.B, A = inherited.A,
				StrokeR = inherited.StrokeR, StrokeG = inherited.StrokeG, StrokeB = inherited.StrokeB,
				StrokeA = inherited.StrokeA, StrokeWidth = inherited.StrokeWidth,
				EvenOdd = inherited.EvenOdd
			};
			if ( Paint_( attributes, ref own ) ) paint = own;

			if ( name.Equals( "g", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( !selfClosing ) stack.Push( paint );
				continue;
			}

			Draw( name, attributes, paint );
		}
	}

	/// <summary>An element whose content is not painted where it stands: a definition, a mask or a clip shape.</summary>
	static bool IsDefinition( string name ) =>
		name.Equals( "defs", StringComparison.OrdinalIgnoreCase ) || name.Equals( "clipPath", StringComparison.OrdinalIgnoreCase ) ||
		name.Equals( "mask", StringComparison.OrdinalIgnoreCase ) || name.Equals( "linearGradient", StringComparison.OrdinalIgnoreCase ) ||
		name.Equals( "radialGradient", StringComparison.OrdinalIgnoreCase ) || name.Equals( "pattern", StringComparison.OrdinalIgnoreCase ) ||
		name.Equals( "symbol", StringComparison.OrdinalIgnoreCase ) || name.Equals( "style", StringComparison.OrdinalIgnoreCase ) ||
		name.Equals( "filter", StringComparison.OrdinalIgnoreCase );

	void Measure( Dictionary<string, string> attributes )
	{
		if ( attributes.TryGetValue( "viewBox", out var box ) )
		{
			var values = Numbers( box );
			if ( values.Count == 4 )
			{
				(ViewX, ViewY, ViewWidth, ViewHeight) = (values[0], values[1], values[2], values[3]);
				if ( ViewWidth > 0 && ViewHeight > 0 ) return;
			}
		}

		ViewWidth = Value( attributes, "width" );
		ViewHeight = Value( attributes, "height" );
	}

	/// <summary>Reads the paint a shape or group declares; false when it declares none of it.</summary>
	static bool Paint_( Dictionary<string, string> attributes, ref Paint paint )
	{
		bool declared = false;

		if ( attributes.TryGetValue( "fill", out var fill ) )
		{
			// A gradient or a pattern is not a colour this reader has, so the shape paints nothing rather than
			// painting a colour the file never asked for.
			if ( fill.Equals( "none", StringComparison.OrdinalIgnoreCase ) || fill.Contains( "url(", StringComparison.Ordinal ) )
			{
				paint.A = 0;
				declared = true;
			}
			else if ( Colour( fill ) is { } colour )
			{
				(paint.R, paint.G, paint.B) = colour;
				declared = true;
			}
		}

		if ( attributes.TryGetValue( "stroke", out var stroke ) )
		{
			if ( stroke.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
			{
				paint.StrokeA = 0;
				declared = true;
			}
			else if ( Colour( stroke ) is { } colour )
			{
				(paint.StrokeR, paint.StrokeG, paint.StrokeB) = colour;
				paint.StrokeA = 1;
				declared = true;
			}
		}

		if ( attributes.TryGetValue( "stroke-width", out var width ) && Number( width ) is { } thick )
		{
			paint.StrokeWidth = Math.Clamp( thick, 0, 64 );
			declared = true;
		}

		if ( attributes.TryGetValue( "stroke-opacity", out var strokeAlpha ) && Number( strokeAlpha ) is { } strokeShare )
		{
			paint.StrokeA *= Math.Clamp( strokeShare, 0, 1 );
			declared = true;
		}

		if ( attributes.TryGetValue( "fill-rule", out var rule ) )
		{
			paint.EvenOdd = rule.Equals( "evenodd", StringComparison.OrdinalIgnoreCase );
			declared = true;
		}

		if ( attributes.TryGetValue( "fill-opacity", out var fillAlpha ) && Number( fillAlpha ) is { } fillShare )
		{
			paint.A *= Math.Clamp( fillShare, 0, 1 );
			declared = true;
		}

		if ( attributes.TryGetValue( "opacity", out var whole ) && Number( whole ) is { } wholeShare )
		{
			paint.A *= Math.Clamp( wholeShare, 0, 1 );
			paint.StrokeA *= Math.Clamp( wholeShare, 0, 1 );
			declared = true;
		}

		if ( attributes.TryGetValue( "display", out var display ) && display.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
		{
			paint.A = 0;
			paint.StrokeA = 0;
			declared = true;
		}

		return declared;
	}

	/// <summary>Draws one element's geometry with the paint in force, or names it as one the reader left out.</summary>
	void Draw( string name, Dictionary<string, string> attributes, Paint paint )
	{
		bool stroked = attributes.TryGetValue( "stroke", out var stroke ) && !stroke.Equals( "none", StringComparison.OrdinalIgnoreCase );

		if ( name.Equals( "path", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( attributes.TryGetValue( "d", out var d ) ) Add( Path( d ), paint, stroked );
			return;
		}
		if ( name.Equals( "rect", StringComparison.OrdinalIgnoreCase ) )
		{
			Add( Rectangle( attributes ), paint, stroked );
			return;
		}
		if ( name.Equals( "circle", StringComparison.OrdinalIgnoreCase ) )
		{
			float radius = Value( attributes, "r" );
			Add( Ellipse( Value( attributes, "cx" ), Value( attributes, "cy" ), radius, radius ), paint, stroked );
			return;
		}
		if ( name.Equals( "ellipse", StringComparison.OrdinalIgnoreCase ) )
		{
			Add( Ellipse( Value( attributes, "cx" ), Value( attributes, "cy" ),
				Value( attributes, "rx" ), Value( attributes, "ry" ) ), paint, stroked );
			return;
		}
		if ( name.Equals( "polygon", StringComparison.OrdinalIgnoreCase ) || name.Equals( "polyline", StringComparison.OrdinalIgnoreCase ) )
		{
			Add( Polyline( attributes.GetValueOrDefault( "points" ) ), paint, stroked );
			return;
		}

		// A definition, a mask or a title holds no shape of its own; the elements that do are drawn above. The
		// ones that hold a subtree are skipped whole by the walk, so only the leaf names land here.
		if ( name.Equals( "title", StringComparison.OrdinalIgnoreCase ) || name.Equals( "desc", StringComparison.OrdinalIgnoreCase ) )
			return;

		if ( !Unsupported.Contains( name, StringComparer.OrdinalIgnoreCase ) ) Unsupported.Add( name );
	}

	void Add( List<Polygon> polygons, Paint paint, bool stroked )
	{
		// The fill first: a shape with no fill draws nothing, and the shapes before it keep the pixels they have.
		if ( paint.A > 0 && polygons.Count > 0 )
		{
			var shape = new Shape { EvenOdd = paint.EvenOdd, R = paint.R, G = paint.G, B = paint.B, A = paint.A };
			shape.Polygons.AddRange( polygons );
			shapes.Add( shape );
		}

		if ( !stroked || paint.StrokeA <= 0 || paint.StrokeWidth <= 0 || polygons.Count == 0 ) return;

		// The stroke's own geometry rides one shape, so the bands it is built from union where they meet instead
		// of blending over each other and darkening the joins.
		var outline = new Shape { R = paint.StrokeR, G = paint.StrokeG, B = paint.StrokeB, A = paint.StrokeA };
		foreach ( var polygon in polygons ) outline.Polygons.AddRange( Band( polygon, paint.StrokeWidth * .5f ) );
		if ( outline.Polygons.Count > 0 ) shapes.Add( outline );
	}

	/// <summary>
	/// A path drawn as a band half <paramref name="half"/> wide either side of it, with a round join and cap at
	/// every point — what a stroked path paints.
	/// </summary>
	static List<Polygon> Band( Polygon line, float half )
	{
		var parts = new List<Polygon>();
		var points = line.Points;
		if ( points.Count < 2 || half <= 0 ) return parts;

		for ( var i = 0; i + 1 < points.Count; i++ )
		{
			var (x0, y0) = points[i];
			var (x1, y1) = points[i + 1];
			float dx = x1 - x0, dy = y1 - y0;
			float length = MathF.Sqrt( dx * dx + dy * dy );
			if ( length <= 1e-5f ) continue;

			float nx = -dy / length * half, ny = dx / length * half;
			var quad = new Polygon();
			quad.Add( x0 + nx, y0 + ny );
			quad.Add( x1 + nx, y1 + ny );
			quad.Add( x1 - nx, y1 - ny );
			quad.Add( x0 - nx, y0 - ny );
			parts.Add( quad );
		}

		foreach ( var (x, y) in points ) parts.Add( Octagon( x, y, half ) );
		return parts;
	}

	static Polygon Octagon( float cx, float cy, float radius )
	{
		var polygon = new Polygon();
		for ( var i = 0; i < 8; i++ )
		{
			float angle = MathF.PI * 2 * i / 8;
			polygon.Add( cx + MathF.Cos( angle ) * radius, cy + MathF.Sin( angle ) * radius );
		}
		return polygon;
	}

	static List<Polygon> Rectangle( Dictionary<string, string> attributes )
	{
		float x = Value( attributes, "x" ), y = Value( attributes, "y" );
		float width = Value( attributes, "width" ), height = Value( attributes, "height" );
		float radius = MathF.Min( Value( attributes, "rx" ), Value( attributes, "ry" ) );
		if ( width <= 0 || height <= 0 ) return [];

		var polygon = new Polygon();
		if ( radius <= 0 )
		{
			polygon.Add( x, y );
			polygon.Add( x + width, y );
			polygon.Add( x + width, y + height );
			polygon.Add( x, y + height );
			return [polygon];
		}

		radius = MathF.Min( radius, MathF.Min( width, height ) * .5f );
		Corner( polygon, x + width - radius, y + radius, radius, -MathF.PI * .5f );
		Corner( polygon, x + width - radius, y + height - radius, radius, 0 );
		Corner( polygon, x + radius, y + height - radius, radius, MathF.PI * .5f );
		Corner( polygon, x + radius, y + radius, radius, MathF.PI );
		return [polygon];
	}

	static void Corner( Polygon polygon, float cx, float cy, float radius, float from )
	{
		const int steps = 8;
		for ( var i = 0; i <= steps; i++ )
		{
			float angle = from + MathF.PI * .5f * i / steps;
			polygon.Add( cx + MathF.Cos( angle ) * radius, cy + MathF.Sin( angle ) * radius );
		}
	}

	static List<Polygon> Ellipse( float cx, float cy, float rx, float ry )
	{
		if ( rx <= 0 || ry <= 0 ) return [];
		var polygon = new Polygon();
		const int steps = 48;
		for ( var i = 0; i < steps; i++ )
		{
			float angle = MathF.PI * 2 * i / steps;
			polygon.Add( cx + MathF.Cos( angle ) * rx, cy + MathF.Sin( angle ) * ry );
		}
		return [polygon];
	}

	static List<Polygon> Polyline( string points )
	{
		if ( string.IsNullOrWhiteSpace( points ) ) return [];
		var polygon = new Polygon();
		var values = Numbers( points );
		for ( var i = 0; i + 1 < values.Count; i += 2 ) polygon.Add( values[i], values[i + 1] );
		return [polygon];
	}

	/// <summary>Flattens an SVG path's <c>d</c> into filled polygons, one per subpath.</summary>
	static List<Polygon> Path( string d )
	{
		var polygons = new List<Polygon>();
		var polygon = new Polygon();

		float x = 0, y = 0, startX = 0, startY = 0;
		float lastControlX = float.NaN, lastControlY = float.NaN;
		char command = 'M';
		int at = 0;

		void Move( float nx, float ny )
		{
			x = nx;
			y = ny;
			polygon.Add( x, y );
		}

		void Curve( float cx1, float cy1, float cx2, float cy2, float nx, float ny )
		{
			float span = MathF.Sqrt( (nx - x) * (nx - x) + (ny - y) * (ny - y) ) +
				MathF.Sqrt( (cx1 - x) * (cx1 - x) + (cy1 - y) * (cy1 - y) ) +
				MathF.Sqrt( (cx2 - cx1) * (cx2 - cx1) + (cy2 - cy1) * (cy2 - cy1) );
			int steps = Math.Clamp( (int)MathF.Ceiling( span * .5f ), 4, 48 );
			for ( var i = 1; i <= steps; i++ )
			{
				float t = (float)i / steps, u = 1 - t;
				polygon.Add( u * u * u * x + 3 * u * u * t * cx1 + 3 * u * t * t * cx2 + t * t * t * nx,
					u * u * u * y + 3 * u * u * t * cy1 + 3 * u * t * t * cy2 + t * t * t * ny );
			}
			lastControlX = cx2;
			lastControlY = cy2;
		}

		void Quadratic( float cx, float cy, float nx, float ny )
		{
			float span = MathF.Sqrt( (nx - x) * (nx - x) + (ny - y) * (ny - y) ) +
				MathF.Sqrt( (cx - x) * (cx - x) + (cy - y) * (cy - y) );
			int steps = Math.Clamp( (int)MathF.Ceiling( span * .5f ), 4, 48 );
			for ( var i = 1; i <= steps; i++ )
			{
				float t = (float)i / steps, u = 1 - t;
				polygon.Add( u * u * x + 2 * u * t * cx + t * t * nx, u * u * y + 2 * u * t * cy + t * t * ny );
			}
			lastControlX = cx;
			lastControlY = cy;
		}

		float Take()
		{
			while ( at < d.Length && (char.IsWhiteSpace( d[at] ) || d[at] == ',') ) at++;
			int start = at;
			if ( at < d.Length && (d[at] == '-' || d[at] == '+') ) at++;
			while ( at < d.Length && char.IsDigit( d[at] ) ) at++;
			if ( at < d.Length && d[at] == '.' )
			{
				at++;
				while ( at < d.Length && char.IsDigit( d[at] ) ) at++;
			}
			if ( at < d.Length && (d[at] == 'e' || d[at] == 'E') )
			{
				at++;
				if ( at < d.Length && (d[at] == '-' || d[at] == '+') ) at++;
				while ( at < d.Length && char.IsDigit( d[at] ) ) at++;
			}
			return at > start && float.TryParse( d[start..at], NumberStyles.Float, CultureInfo.InvariantCulture, out var value )
				? value : float.NaN;
		}

		while ( true )
		{
			while ( at < d.Length && (char.IsWhiteSpace( d[at] ) || d[at] == ',') ) at++;
			if ( at >= d.Length ) break;

			char c = d[at];
			if ( "MLHVCSQTAZmlhvcsqtaz".Contains( c ) )
			{
				command = c;
				at++;
				if ( char.ToUpperInvariant( c ) == 'Z' )
				{
					if ( polygon.Points.Count > 1 ) polygons.Add( polygon );
					polygon = new Polygon();
					x = startX;
					y = startY;
					lastControlX = lastControlY = float.NaN;
					continue;
				}
			}
			else if ( !(c == '-' || c == '+' || c == '.' || char.IsDigit( c )) )
			{
				at++;
				continue;
			}

			bool relative = char.IsLower( command );
			char upper = char.ToUpperInvariant( command );
			float first = Take();
			if ( float.IsNaN( first ) ) break;

			switch ( upper )
			{
				case 'M':
					if ( polygon.Points.Count > 1 ) polygons.Add( polygon );
					polygon = new Polygon();
					x = relative ? x + first : first;
					y = relative ? y + Take() : Take();
					startX = x;
					startY = y;
					polygon.Add( x, y );
					command = relative ? 'l' : 'L';
					break;
				case 'L':
					Move( relative ? x + first : first, relative ? y + Take() : Take() );
					break;
				case 'H':
					Move( relative ? x + first : first, y );
					break;
				case 'V':
					Move( x, relative ? y + first : first );
					break;
				case 'C':
				{
					float cx1 = relative ? x + first : first, cy1 = relative ? y + Take() : Take();
					float cx2 = relative ? x + Take() : Take(), cy2 = relative ? y + Take() : Take();
					float nx = relative ? x + Take() : Take(), ny = relative ? y + Take() : Take();
					Curve( cx1, cy1, cx2, cy2, nx, ny );
					x = nx;
					y = ny;
					break;
				}
				case 'S':
				{
					bool smooth = float.IsFinite( lastControlX );
					float cx1 = smooth ? 2 * x - lastControlX : x, cy1 = smooth ? 2 * y - lastControlY : y;
					float cx2 = relative ? x + first : first, cy2 = relative ? y + Take() : Take();
					float nx = relative ? x + Take() : Take(), ny = relative ? y + Take() : Take();
					Curve( cx1, cy1, cx2, cy2, nx, ny );
					x = nx;
					y = ny;
					break;
				}
				case 'Q':
				{
					float cx = relative ? x + first : first, cy = relative ? y + Take() : Take();
					float nx = relative ? x + Take() : Take(), ny = relative ? y + Take() : Take();
					Quadratic( cx, cy, nx, ny );
					x = nx;
					y = ny;
					break;
				}
				case 'T':
				{
					bool smooth = float.IsFinite( lastControlX );
					float cx = smooth ? 2 * x - lastControlX : x, cy = smooth ? 2 * y - lastControlY : y;
					float nx = relative ? x + first : first, ny = relative ? y + Take() : Take();
					Quadratic( cx, cy, nx, ny );
					x = nx;
					y = ny;
					break;
				}
				case 'A':
				{
					float rx = first, ry = Take(), turn = Take();
					bool large = Take() != 0, sweep = Take() != 0;
					float nx = relative ? x + Take() : Take(), ny = relative ? y + Take() : Take();
					Arc( polygon, x, y, rx, ry, turn, large, sweep, nx, ny );
					x = nx;
					y = ny;
					break;
				}
				default:
					at = d.Length;
					break;
			}

			// Only a cubic or quadratic command leaves a control point the next smooth one reflects.
			if ( upper is not ('C' or 'S' or 'Q' or 'T') ) lastControlX = lastControlY = float.NaN;
		}

		if ( polygon.Points.Count > 1 ) polygons.Add( polygon );
		return polygons;
	}

	/// <summary>One elliptical arc, in the endpoint parameterisation SVG writes it in.</summary>
	static void Arc( Polygon polygon, float x, float y, float rx, float ry, float turn, bool large, bool sweep, float nx, float ny )
	{
		if ( !float.IsFinite( rx ) || !float.IsFinite( ry ) || rx <= 0 || ry <= 0 )
		{
			polygon.Add( nx, ny );
			return;
		}

		float radians = turn * MathF.PI / 180f;
		float cos = MathF.Cos( radians ), sin = MathF.Sin( radians );
		float dx = (x - nx) * .5f, dy = (y - ny) * .5f;
		float ux = cos * dx + sin * dy, uy = -sin * dx + cos * dy;

		float grown = ux * ux / (rx * rx) + uy * uy / (ry * ry);
		if ( grown > 1 )
		{
			grown = MathF.Sqrt( grown );
			rx *= grown;
			ry *= grown;
		}

		float denominator = rx * rx * uy * uy + ry * ry * ux * ux;
		float factor = denominator <= 0 ? 0 : MathF.Sqrt( MathF.Max( 0,
			(rx * rx * ry * ry - denominator) / denominator ) ) * (large == sweep ? -1 : 1);
		float centreX = factor * rx * uy / ry, centreY = -factor * ry * ux / rx;
		float cx = cos * centreX - sin * centreY + (x + nx) * .5f;
		float cy = sin * centreX + cos * centreY + (y + ny) * .5f;

		float start = Angle( 1, 0, (ux - centreX) / rx, (uy - centreY) / ry );
		float end = Angle( (ux - centreX) / rx, (uy - centreY) / ry, (-ux - centreX) / rx, (-uy - centreY) / ry );
		if ( !sweep && end > 0 ) end -= MathF.PI * 2;
		else if ( sweep && end < 0 ) end += MathF.PI * 2;

		int steps = Math.Clamp( (int)MathF.Ceiling( MathF.Abs( end ) * 12 ), 4, 128 );
		for ( var i = 1; i <= steps; i++ )
		{
			float angle = start + end * i / steps;
			polygon.Add( cos * rx * MathF.Cos( angle ) - sin * ry * MathF.Sin( angle ) + cx,
				sin * rx * MathF.Cos( angle ) + cos * ry * MathF.Sin( angle ) + cy );
		}
	}

	static float Angle( float ux, float uy, float vx, float vy )
	{
		float dot = ux * vx + uy * vy;
		float length = MathF.Sqrt( (ux * ux + uy * uy) * (vx * vx + vy * vy) );
		if ( length <= 0 ) return 0;
		float angle = MathF.Acos( Math.Clamp( dot / length, -1, 1 ) );
		return ux * vy - uy * vx < 0 ? -angle : angle;
	}

	// ---- attributes and paint values ----

	static Dictionary<string, string> Attributes( string text )
	{
		var attributes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		int at = 0;

		while ( at < text.Length )
		{
			while ( at < text.Length && char.IsWhiteSpace( text[at] ) ) at++;
			int nameAt = at;
			while ( at < text.Length && text[at] is not ('=' or ' ' or '\t' or '\n' or '\r') ) at++;
			var name = text[nameAt..at];
			while ( at < text.Length && text[at] != '=' ) at++;
			if ( at >= text.Length ) break;
			at++;
			while ( at < text.Length && char.IsWhiteSpace( text[at] ) ) at++;
			if ( at >= text.Length || (text[at] != '"' && text[at] != '\'') ) break;

			char quote = text[at];
			int valueAt = ++at;
			while ( at < text.Length && text[at] != quote ) at++;
			if ( name.Length > 0 ) attributes[name] = text[valueAt..Math.Min( at, text.Length )];
			at++;
		}

		return attributes;
	}

	static float Value( Dictionary<string, string> attributes, string name ) =>
		attributes.TryGetValue( name, out var text ) && Number( text ) is { } value ? value : 0;

	static float? Number( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return null;
		var trimmed = text.Trim();
		int end = trimmed.Length;
		while ( end > 0 && (trimmed[end - 1] == '%' || char.IsLetter( trimmed[end - 1] )) ) end--;
		return end > 0 && float.TryParse( trimmed[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) ? value : null;
	}

	static (float R, float G, float B)? Colour( string text )
	{
		var trimmed = text.Trim();
		if ( trimmed.StartsWith( '#' ) )
		{
			var hex = trimmed[1..];
			if ( hex.Length == 3 && int.TryParse( hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var short3 ) )
				return ((short3 >> 8 & 15) / 15f, (short3 >> 4 & 15) / 15f, (short3 & 15) / 15f);
			if ( hex.Length is 6 or 8 && int.TryParse( hex[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value ) )
				return ((value >> 16 & 255) / 255f, (value >> 8 & 255) / 255f, (value & 255) / 255f);
			return null;
		}

		if ( trimmed.StartsWith( "rgb", StringComparison.OrdinalIgnoreCase ) )
		{
			var inside = trimmed[(trimmed.IndexOf( '(' ) + 1)..].TrimEnd( ')' ).Split( ',' );
			if ( inside.Length >= 3 && Number( inside[0] ) is { } r && Number( inside[1] ) is { } g && Number( inside[2] ) is { } b )
				return (Math.Clamp( r / 255f, 0, 1 ), Math.Clamp( g / 255f, 0, 1 ), Math.Clamp( b / 255f, 0, 1 ));
			return null;
		}

		return trimmed.ToLowerInvariant() switch
		{
			"white" => (1f, 1f, 1f),
			"currentcolor" => (1f, 1f, 1f),
			"black" => (0f, 0f, 0f),
			"red" => (1f, 0f, 0f),
			_ => null
		};
	}

	/// <summary>Every number a point list holds, in order.</summary>
	static List<float> Numbers( string text )
	{
		var values = new List<float>( 32 );
		int at = 0;

		while ( at < text.Length )
		{
			char c = text[at];
			if ( !(c == '-' || c == '+' || c == '.' || char.IsDigit( c )) )
			{
				at++;
				continue;
			}

			int start = at++;
			while ( at < text.Length && (char.IsDigit( text[at] ) || text[at] == '.' || text[at] is 'e' or 'E' ||
				((text[at] is '-' or '+') && text[at - 1] is 'e' or 'E')) ) at++;
			if ( float.TryParse( text[start..at], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) ) values.Add( value );
		}

		return values;
	}
}

using Editor;
using System;
using System.Collections.Generic;

namespace Sandbox.Mounting.Deadlock;

/// <summary>
/// Picks a Deadlock hero for a string property marked <c>[Editor( "deadlock_hero" )]</c> (the Deadlock Hero and
/// Deadlock Map components), from the heroes the mounted game has, by the names the game shows and with the
/// portraits it draws for them.
/// </summary>
[CustomEditor( typeof( string ), NamedEditor = "deadlock_hero" )]
internal sealed class DeadlockHeroControlWidget : ControlWidget
{
	// Portraits by the resource path they come from, failures included: painting must not read the VPKs.
	private static readonly Dictionary<string, Pixmap> Portraits = new( StringComparer.OrdinalIgnoreCase );
	private static DeadlockMount portraitsFrom;

	public override bool IsControlButton => true;

	public DeadlockHeroControlWidget( SerializedProperty property ) : base( property )
	{
		Cursor = CursorShape.Finger;
	}

	protected override void PaintControl()
	{
		// Painting doesn't read the heroes (opening the menu does), so before that this shows the VData name.
		var value = SerializedProperty.GetValue<string>( null );
		var hero = string.IsNullOrEmpty( value ) ? null : DeadlockMount.Current?.CachedHeroes?.FirstOrDefault( x => x.Name == value );
		var title = string.IsNullOrEmpty( value ) ? "None" : hero?.Title ?? value;

		var color = IsControlHovered ? Theme.Blue : Theme.TextControl;
		if ( IsControlDisabled )
			color = color.WithAlpha( 0.5f );

		var rect = LocalRect.Shrink( 8, 0 );
		var text = SerializedProperty.IsMultipleDifferentValues ? "Multiple Values" : title;

		if ( hero?.Portrait is { } portrait && Portrait( portrait ) is { } pixmap )
		{
			var size = MathF.Min( rect.Height - 6, 28 );
			Paint.Draw( new Rect( rect.Left, rect.Center.y - size * 0.5f, size, size ), pixmap, 1f, 3f );
			rect = new Rect( rect.Left + size + 6, rect.Top, rect.Width - size - 6, rect.Height );
		}

		Paint.SetPen( color );
		Paint.DrawText( rect, text, TextFlag.LeftCenter );
		Paint.DrawIcon( rect, "Arrow_Drop_Down", 17, TextFlag.RightCenter );
	}

	protected override void OnMouseClick( MouseEvent e )
	{
		if ( IsControlDisabled || !e.LeftMouseButton )
			return;

		var menu = new Editor.Menu( this );
		menu.AddOption( "None", "block", () => Choose( "" ) );

		foreach ( var hero in Heroes() )
		{
			var name = hero.Name;
			if ( hero.Portrait is { } portrait && Portrait( portrait ) is { } pixmap )
				menu.AddOptionWithImage( hero.Title, pixmap, () => Choose( name ) );
			else
				menu.AddOption( hero.Title, "person", () => Choose( name ) );
		}

		if ( DeadlockMount.Current is null )
			menu.AddOption( "(mount Deadlock to list its heroes)", "warning" );

		menu.OpenAtCursor();
	}

	private void Choose( string hero )
	{
		SerializedProperty.SetValue( hero );
		SignalValuesChanged();
		Update();
	}

	private static IReadOnlyList<DeadlockHeroChoice> Heroes() => DeadlockMount.Current?.GetHeroes() ?? [];

	/// <summary>
	/// A hero's portrait, as an editor bitmap. Null when the mount can't serve the texture; the answer is
	/// remembered either way, and dropped when the mount is swapped out from under it.
	/// </summary>
	private static Pixmap Portrait( string path )
	{
		if ( portraitsFrom != DeadlockMount.Current )
		{
			Portraits.Clear();
			portraitsFrom = DeadlockMount.Current;
		}

		if ( Portraits.TryGetValue( path, out var cached ) )
			return cached;

		Pixmap pixmap = null;
		try
		{
			if ( Texture.Load( global::Deadlock.DeadlockMounts.Path( path ) ) is { IsValid: true, IsError: false } texture )
				pixmap = Pixmap.FromTexture( texture );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Couldn't load the hero portrait '{path}': {e.Message}" );
		}

		Portraits[path] = pixmap;
		return pixmap;
	}
}

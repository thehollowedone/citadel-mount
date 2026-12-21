using System;

namespace Deadlock;

public sealed partial class DeadlockHero
{
	// The material group the body wears, by the model's own name. The game's heroes carry a second set of materials
	// for one state each - Haze's smoke, Yamato's shadow, Shiv's ultimate, the nurse's healing - and the model names
	// the set. Empty means the model's first group, which is what a hero wears by default.
	private string bodyVariant = "";
	private string bodyVariantDefault = "";

	/// <summary>
	/// Wears the model's material group <paramref name="group"/> from now until the state that asked for it ends, and
	/// with an empty name wears the default one again. A model that doesn't ship the group keeps the default: the
	/// state still happens, it just has nothing to change.
	/// </summary>
	internal void SetBodyVariant( string group )
	{
		group ??= "";
		if ( string.Equals( bodyVariant, group, StringComparison.OrdinalIgnoreCase ) )
			return;

		bodyVariant = group;
		ApplyBodyVariant();
	}

	private void ApplyBodyVariant()
	{
		if ( !body.IsValid() || body.Model is not { } model || model.MaterialGroupCount <= 1 )
			return;

		if ( bodyVariantDefault.Length == 0 )
			bodyVariantDefault = model.GetMaterialGroupName( 0 );

		body.MaterialGroup = bodyVariant.Length > 0 && model.GetMaterialGroupIndex( bodyVariant ) >= 0
			? bodyVariant
			: bodyVariantDefault;
	}
}

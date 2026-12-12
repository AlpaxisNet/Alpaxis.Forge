using System;
using Avalonia;
using Avalonia.Media.Fonts;

namespace Alpaxis.Forge.UI;

/// <summary>Registers the fonts bundled with the interface.</summary>
public static class ForgeFonts
{
	/// <summary>Adds the bundled fonts to an application builder.</summary>
	public static AppBuilder UseForgeFonts(this AppBuilder builder) => builder.ConfigureFonts(manager => manager.AddFontCollection(new EmbeddedFontCollection(new Uri(Toolkit.PaintCache.FontCollection, UriKind.Absolute), new Uri("avares://Alpaxis.Forge.UI/Assets/Fonts", UriKind.Absolute))));
}

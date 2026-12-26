using System;
using System.Collections.Generic;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Tabs that lie side by side behind a colored label and can be folded away together.</summary>
public sealed class TabGroup
{
	/// <summary>The colors a group can have, with their names.</summary>
	public static IReadOnlyList<(string Name, Rgba Color)> Colors { get; } =
	[
		("Blue", Rgba.Rgb(0x5b8cff)), ("Purple", Rgba.Rgb(0xa77bf0)), ("Teal", Rgba.Rgb(0x35b8b0)), ("Orange", Rgba.Rgb(0xf0913c)), ("Pink", Rgba.Rgb(0xea6fae)),
		("Green", Rgba.Rgb(0x5cb85c)), ("Yellow", Rgba.Rgb(0xe3c04a)), ("Red", Rgba.Rgb(0xe2574c)), ("Gray", Rgba.Rgb(0x9aa0a6)),
	];

	/// <summary>The name; may be empty.</summary>
	public string Name { get; set; } = "";

	/// <summary>The position of its color in <see cref="Colors"/>.</summary>
	public int Color { get; set => field = Math.Clamp(value, 0, Colors.Count - 1); }

	/// <summary>A color picked by the user instead, or null.</summary>
	public Rgba? Own { get; set; }

	/// <summary>The color it is shown in.</summary>
	public Rgba Shade => Own ?? Colors[Color].Color;

	/// <summary>Whether only its label and the active tab are shown.</summary>
	public bool Collapsed { get; set; }

	/// <summary>The state of its label.</summary>
	internal ButtonState State { get; } = new();
}

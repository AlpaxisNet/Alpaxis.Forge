using System;
using System.Collections.Generic;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

/// <summary>An entry in the menu of the icon beside the clock.</summary>
/// <param name="Text">What it says; empty for a line between two groups.</param>
/// <param name="Chosen">What it does.</param>
/// <param name="Marked">Whether it has the dot of the server that is shown; null for an entry that never has one.</param>
public sealed record TrayItem(string Text, Action? Chosen, bool? Marked = null);

/// <summary>What the icon beside the clock of the system shows.</summary>
/// <param name="Hint">The text under the pointer.</param>
/// <param name="Waiting">Opens the message that waits, which makes the icon blink; null when none does.</param>
/// <param name="Items">The entries of its menu.</param>
/// <param name="Look">The colors of its menu, where the program draws it.</param>
public sealed record TrayContent(string Hint, Action? Waiting, IReadOnlyList<TrayItem> Items, Palette Look)
{
	/// <summary>A copy of a picture with a red dot in its lower right corner.</summary>
	/// <param name="picture">The picture.</param>
	public static PixelImage WithDot(PixelImage picture)
	{
		ArgumentNullException.ThrowIfNull(picture);
		var pixels = (byte[])picture.Pixels.Clone();
		var size = Math.Min(picture.Width, picture.Height);
		var (radius, edge) = (size * 0.27, size * 0.05);
		var (left, top) = (picture.Width - radius, picture.Height - radius);
		for (var y = 0; y < picture.Height; y++)
			for (var x = 0; x < picture.Width; x++)
				if (Math.Sqrt(((x + 0.5 - left) * (x + 0.5 - left)) + ((y + 0.5 - top) * (y + 0.5 - top))) is var far && far <= radius)
					((ReadOnlySpan<byte>)(far > radius - edge ? [0x1a, 0x1a, 0x1a, 0xff] : [0xe5, 0x39, 0x35, 0xff])).CopyTo(pixels.AsSpan(((y * picture.Width) + x) * 4));
		return new PixelImage(picture.Width, picture.Height, pixels, picture.Premultiplied);
	}
}

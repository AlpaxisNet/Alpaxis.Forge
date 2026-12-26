using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The closed hand for things that are dragged, which the systems have no cursor for.</summary>
internal static class HandCursor
{
	private static readonly string[] Closed =
	[
		"................",
		"................",
		"................",
		"....##.##.##....",
		"...#oo#oo#oo##..",
		"...#oo#oo#oo#o#.",
		"...#oooooooooo#.",
		"..##oooooooooo#.",
		".#o#oooooooooo#.",
		".#oooooooooooo#.",
		"..#ooooooooooo#.",
		"..#oooooooooo#..",
		"...#ooooooooo#..",
		"....#ooooooo#...",
		"....#ooooooo#...",
		"....#########...",
	];

	private static readonly Dictionary<int, Cursor> Made = [];

	/// <summary>The cursor for a screen of this scale.</summary>
	public static Cursor At(double scale)
	{
		var factor = Math.Max(1, (int)Math.Round(scale));
		if (Made.TryGetValue(factor, out var made))
			return made;
		var size = Closed.Length * factor;
		var bitmap = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
		using (var buffer = bitmap.Lock())
			for (var y = 0; y < size; y++)
				for (var x = 0; x < size; x++)
					Marshal.WriteInt32(buffer.Address, y * buffer.RowBytes + x * 4, Closed[y / factor][x / factor] switch { '#' => unchecked((int)0xff000000), 'o' => -1, _ => 0 });
		return Made[factor] = new Cursor(bitmap, new PixelPoint(size / 2, size / 2));
	}
}

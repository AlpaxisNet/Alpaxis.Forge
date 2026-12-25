using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;

namespace Alpaxis.Forge.Levels;

/// <summary>Turned tiles: a tile holds in its upper bits how it is turned, so that it is copied and moved with the tile.</summary>
public static class TileTurn
{
	/// <summary>Mirrored left to right.</summary>
	public const int Mirror = 1;

	/// <summary>Mirrored top to bottom.</summary>
	public const int Flip = 2;

	/// <summary>Turned clockwise by 90 degrees, after it was mirrored.</summary>
	public const int Rotate = 4;

	private const int Shift = 24;

	/// <summary>The place of a tile in the tileset.</summary>
	/// <param name="tile">The tile.</param>
	/// <returns>The place; -1 for an empty tile.</returns>
	public static int Index(int tile) => tile < 0 ? tile : tile & ((1 << Shift) - 1);

	/// <summary>How a tile is turned.</summary>
	/// <param name="tile">The tile.</param>
	/// <returns>The sum of <see cref="Mirror"/>, <see cref="Flip"/> and <see cref="Rotate"/>; 0 when it is not.</returns>
	public static int Of(int tile) => tile < 0 ? 0 : tile >> Shift;

	/// <summary>Gives a tile a turn in place of its own.</summary>
	/// <param name="tile">The tile.</param>
	/// <param name="turn">The turn.</param>
	/// <returns>The turned tile; an empty one stays empty.</returns>
	public static int With(int tile, int turn) => tile < 0 ? tile : Index(tile) | ((turn & 7) << Shift);

	/// <summary>Turns what is turned already once more.</summary>
	/// <param name="turn">The turn.</param>
	/// <param name="step"><see cref="Mirror"/>, <see cref="Flip"/> or <see cref="Rotate"/>.</param>
	/// <returns>The turn of both.</returns>
	public static int Then(int turn, int step) => step == Rotate ? (turn & Rotate) == 0 ? turn | Rotate : (turn & ~Rotate) ^ (Mirror | Flip) : turn ^ ((turn & Rotate) == 0 ? step : step ^ (Mirror | Flip));

	/// <summary>Finds the pixel of a tile that a turned one shows at a place.</summary>
	/// <param name="x">The place, horizontally.</param>
	/// <param name="y">The place, vertically.</param>
	/// <param name="size">The width and height of the tile.</param>
	/// <param name="turn">The turn.</param>
	/// <returns>The pixel.</returns>
	public static (int X, int Y) Source(int x, int y, int size, int turn)
	{
		if ((turn & Rotate) != 0)
			(x, y) = (y, size - 1 - x);
		return ((turn & Mirror) != 0 ? size - 1 - x : x, (turn & Flip) != 0 ? size - 1 - y : y);
	}

	/// <summary>Turns a block of tiles as if it was one picture.</summary>
	/// <param name="tiles">The tiles, row by row.</param>
	/// <param name="width">The width of the block.</param>
	/// <param name="step"><see cref="Mirror"/>, <see cref="Flip"/> or <see cref="Rotate"/>.</param>
	/// <returns>The turned tiles and the width they have then.</returns>
	public static (int[] Tiles, int Width) Block(int[] tiles, int width, int step)
	{
		var height = tiles.Length / width;
		var (columns, rows) = step == Rotate ? (height, width) : (width, height);
		var turned = new int[tiles.Length];
		for (var y = 0; y < rows; y++)
		{
			for (var x = 0; x < columns; x++)
			{
				var (fromX, fromY) = step switch { Rotate => (y, height - 1 - x), Mirror => (width - 1 - x, y), _ => (x, height - 1 - y) };
				var tile = tiles[fromY * width + fromX];
				turned[y * columns + x] = With(tile, Then(Of(tile), step));
			}
		}
		return (turned, columns);
	}

	/// <summary>Turns a block of tiles by a whole turn.</summary>
	/// <param name="tiles">The tiles, row by row.</param>
	/// <param name="width">The width of the block.</param>
	/// <param name="turn">The turn.</param>
	/// <returns>The turned tiles and the width they have then.</returns>
	public static (int[] Tiles, int Width) Whole(int[] tiles, int width, int turn)
	{
		foreach (var step in new[] { Mirror, Flip, Rotate })
			if ((turn & step) != 0)
				(tiles, width) = Block(tiles, width, step);
		return (tiles, width);
	}

	/// <summary>Cuts a tile out of a picture and turns it.</summary>
	/// <param name="sheet">The picture.</param>
	/// <param name="from">The square the tile is in.</param>
	/// <param name="turn">The turn.</param>
	/// <returns>A picture of the size of the tile.</returns>
	public static PixelImage Picture(PixelImage sheet, RectI from, int turn)
	{
		var pixels = new byte[from.Dx * from.Dx * 4];
		for (var y = 0; y < from.Dx; y++)
		{
			for (var x = 0; x < from.Dx; x++)
			{
				var (sourceX, sourceY) = Source(x, y, from.Dx, turn);
				var (column, row) = (from.Min.X + sourceX, from.Min.Y + sourceY);
				if (column < sheet.Width && row < sheet.Height)
					Array.Copy(sheet.Pixels, (row * sheet.Width + column) * 4, pixels, (y * from.Dx + x) * 4, 4);
			}
		}
		return new PixelImage(from.Dx, from.Dx, pixels, sheet.Premultiplied) { Retained = true };
	}
}

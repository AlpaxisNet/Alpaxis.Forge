using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Formats;

namespace Alpaxis.Forge.Levels;

/// <summary>An editable level: tile layers, objects, a tileset and an optional terrain height map.</summary>
public sealed class Level
{
	/// <summary>Width of a tile in the tileset, in pixels.</summary>
	public const int TileWidth = 16;

	/// <summary>Height of a tile in the tileset, in pixels.</summary>
	public const int TileHeight = 16;

	/// <summary>Number of tiles in one row of the tileset.</summary>
	public const int TilesPerRow = 128;

	/// <summary>Width and height of most levels, of all in the older formats and of all on a map.</summary>
	public const int UsualSize = 64;

	/// <summary>The largest width and height of a level.</summary>
	public const int LargestSize = 1024;

	/// <summary>Width in tiles.</summary>
	public int Width { get; set; } = UsualSize;

	/// <summary>Height in tiles.</summary>
	public int Height { get; set; } = UsualSize;

	/// <summary>The tile layers; layer 0 is the board.</summary>
	public List<TileLayer> Layers { get; set; } = [];

	/// <summary>The objects.</summary>
	public List<LevelObject> Objects { get; set; } = [];

	/// <summary>The tileset image's file name.</summary>
	public string TilesetName { get; set; } = "";

	/// <summary>The tileset type.</summary>
	public int TilesetType { get; set; }

	/// <summary>The tilesets beside the first one; only the Alpaxis format holds them.</summary>
	public IReadOnlyList<ExtraTileset> Tilesets { get; set; } = [];

	/// <summary>Who made the level and what it is; only the Alpaxis format holds this.</summary>
	public FileAbout About { get; set; } = FileAbout.None;

	/// <summary>The music, light, weather and rules the level sets itself; only the Alpaxis format holds them.</summary>
	public LevelSettings Settings { get; set; } = LevelSettings.None;

	/// <summary>The optional 9 by 9 terrain height map, row by row; null when the level has none.</summary>
	public double[]? Heights { get; set; }

	/// <summary>The format the level was read from: <see cref="ApxFormat.Name"/>, "nw", <see cref="LegacyFormat.Classic"/> or "zelda".</summary>
	public string SourceFormat { get; set; } = "nw";

	/// <summary>Whether the level is in the Alpaxis format, the only one that holds spots, notes and links to spots.</summary>
	public bool Own => SourceFormat == ApxFormat.Name;

	/// <summary>Whether the level has another size than most.</summary>
	public bool HasOwnSize => (Width, Height) != (UsualSize, UsualSize);

	/// <summary>Whether any tile is turned.</summary>
	public bool HasTurns => Layers.Exists(layer => Array.Exists(layer.Tiles, tile => TileTurn.Of(tile) != 0));

	/// <summary>Makes the level larger or smaller on the right and at the bottom.</summary>
	/// <param name="width">The new width in tiles.</param>
	/// <param name="height">The new height in tiles.</param>
	/// <param name="fill">The tile the ground gets where it is new.</param>
	/// <returns>How many objects lay outside and are gone.</returns>
	public int Resize(int width, int height, int fill)
	{
		foreach (var layer in Layers)
		{
			var tiles = new int[width * height];
			Array.Fill(tiles, layer == Layers[0] ? fill : -1);
			for (var y = 0; y < Math.Min(height, Height); y++)
				Array.Copy(layer.Tiles, y * Width, tiles, y * width, Math.Min(width, Width));
			layer.Tiles = tiles;
		}
		(Width, Height) = (width, height);
		return Objects.RemoveAll(item => item.X >= width || item.Y >= height);
	}

	/// <summary>Takes from the level what the older formats have no place for in its tiles: turns, further tilesets and another size.</summary>
	/// <param name="fill">The tile the ground gets where it is new.</param>
	public void Reduce(int fill)
	{
		foreach (var layer in Layers)
			layer.Tiles = [.. layer.Tiles.Select(TileTurn.Index)];
		Tilesets = [];
		if (HasOwnSize)
			Resize(UsualSize, UsualSize, fill);
	}

	/// <summary>Makes an independent copy.</summary>
	public Level Clone()
	{
		var copy = (Level)MemberwiseClone();
		copy.Layers = [.. Layers.Select(layer => layer.Clone())];
		copy.Objects = [.. Objects.Select(item => item.Clone())];
		copy.Heights = (double[]?)Heights?.Clone();
		return copy;
	}

	/// <summary>Makes a copy that shares the layers, objects and height map with this level.</summary>
	public Level ShallowCopy() => (Level)MemberwiseClone();

	/// <summary>Makes a blank 64 by 64 level with one layer.</summary>
	public static Level Create()
	{
		var level = new Level();
		level.Layers.Add(level.NewLayer());
		return level;
	}

	/// <summary>Allocates an empty layer of the level's size.</summary>
	public TileLayer NewLayer() => new() { Tiles = [.. Enumerable.Repeat(-1, Width * Height)], Visible = true };

	/// <summary>Grows the layer list until it holds the given index.</summary>
	public void EnsureLayer(int index)
	{
		while (index >= Layers.Count)
			Layers.Add(NewLayer());
	}

	/// <summary>Returns a tile, or -1 outside the level or the layers.</summary>
	public int GetTile(int layer, int x, int y) => layer < 0 || layer >= Layers.Count || x < 0 || y < 0 || x >= Width || y >= Height ? -1 : Layers[layer].Tiles[y * Width + x];

	/// <summary>Writes a tile, adding layers when needed; positions outside the level are ignored.</summary>
	public void SetTile(int layer, int x, int y, int tile)
	{
		if (layer < 0 || x < 0 || y < 0 || x >= Width || y >= Height)
			return;
		EnsureLayer(layer);
		Layers[layer].Tiles[y * Width + x] = tile;
	}

	/// <summary>Appends an object.</summary>
	public void AddObject(LevelObject item) => Objects.Add(item);

	/// <summary>Returns the height map value at grid coordinates 0 to 8, or 0 where there is none.</summary>
	public double HeightAt(int x, int y) => Heights is null || x < 0 || y < 0 || x > 8 || y > 8 ? 0 : Heights[y * 9 + x];
}

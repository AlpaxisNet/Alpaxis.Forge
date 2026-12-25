using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private const int KeptTurns = 4096;
	private readonly Dictionary<(PixelImage Sheet, int X, int Y, int Turn), PixelImage> _turned = [];
	private PixelImage? _mainTileset;
	private (int Revision, int Layer, PixelImage? Picture) _layerTileset = (-1, -1, null);
	private int _turn;

	/// <summary>The picture of the tileset the active layer uses.</summary>
	public PixelImage? Tileset
	{
		get
		{
			if (_layerTileset.Revision != _revision || _layerTileset.Layer != Layer)
				_layerTileset = (_revision, Layer, TilesetPicture(ExtraOf(Layer)?.Name ?? ""));
			return _layerTileset.Picture ?? _mainTileset;
		}
		set => _mainTileset = value;
	}

	/// <summary>The picture of the first tileset, which every layer uses that names no other.</summary>
	public PixelImage? MainTileset => _mainTileset;

	/// <summary>How the tiles that are painted next are turned; only levels in the Alpaxis format hold turned tiles.</summary>
	public int Turn
	{
		get => AnyOwn ? _turn : 0;
		set => _turn = value & 7;
	}

	/// <summary>The tileset a layer uses instead of the first one; on a map that of the first level with one.</summary>
	/// <param name="layer">The layer.</param>
	/// <returns>The tileset; null for the first one.</returns>
	public ExtraTileset? ExtraOf(int layer) => GMap is null ? ExtraIn(Level, layer) : Members.Select(member => ExtraIn(member.Level, layer)).FirstOrDefault(extra => extra is not null);

	/// <summary>The tileset a layer uses at a tile instead of the first one.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The tileset; null for the first one.</returns>
	public ExtraTileset? ExtraAt(int layer, double x, double y) => ExtraIn(GMap is null ? Level : MemberAt(x, y) is >= 0 and var index ? Members[index].Level : null, layer);

	/// <summary>The picture a layer is drawn with at a tile.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The picture; that of the first tileset when the one of the layer cannot be read.</returns>
	public PixelImage? PictureAt(int layer, double x, double y) => TilesetPicture(ExtraAt(layer, x, y)?.Name ?? "") ?? _mainTileset;

	/// <summary>Gives a layer a tileset; tilesets that no layer uses any more are dropped.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="name">The file name of the picture; empty for the first tileset.</param>
	/// <param name="type">Which table tells its walls and water.</param>
	/// <returns>False when the picture does not exist.</returns>
	public bool SetLayerTileset(int layer, string name, int type)
	{
		if (name != "" && TilesetPicture(name) is null)
			return false;
		foreach (var level in Layered().Where(level => level.Own))
		{
			level.EnsureLayer(layer);
			var id = 0;
			if (name != "")
			{
				id = level.Tilesets.FirstOrDefault(extra => extra.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && extra.Type == type)?.Id ?? level.Tilesets.Select(extra => extra.Id).DefaultIfEmpty().Max() + 1;
				if (!level.Tilesets.Any(extra => extra.Id == id))
					level.Tilesets = [.. level.Tilesets, new ExtraTileset(id, name, type)];
			}
			level.Layers[layer].Look = level.Layers[layer].Look with { Tileset = id };
			level.Tilesets = [.. level.Tilesets.Where(extra => level.Layers.Exists(other => other.Look.Tileset == extra.Id))];
		}
		Dirty = true;
		Touch();
		return true;
	}

	/// <summary>The source rectangle of a tile in a tileset picture.</summary>
	/// <param name="tile">The tile; how it is turned does not count.</param>
	/// <param name="picture">The picture.</param>
	/// <returns>The rectangle.</returns>
	public RectI TileRect(int tile, PixelImage? picture)
	{
		var index = Math.Max(0, TileTurn.Index(tile));
		var perRow = TileColumns(picture);
		var (x, y) = (index % perRow * Level.TileWidth, index / perRow * Level.TileWidth);
		return RectI.From(x, y, x + Level.TileWidth, y + Level.TileWidth);
	}

	/// <summary>The number of tiles in a row of a tileset picture; terrain fixes it at 128 whatever the width.</summary>
	/// <param name="picture">The picture.</param>
	/// <returns>The number.</returns>
	public int TileColumns(PixelImage? picture) => picture is null || Terrain() is not null ? Level.TilesPerRow : Math.Max(1, picture.Width / Level.TileWidth);

	/// <summary>The picture of one turned tile.</summary>
	/// <param name="tile">The tile.</param>
	/// <param name="picture">The tileset picture.</param>
	/// <param name="look">The look of the layer.</param>
	/// <param name="detail">The factor the tileset is shrunk by.</param>
	/// <returns>The picture.</returns>
	public PixelImage TurnedTile(int tile, PixelImage picture, LayerLook look, int detail = 1)
	{
		var sheet = TileSheet(detail, look, picture);
		var source = TileRect(tile, picture);
		var (x, y, size) = (source.Min.X / detail, source.Min.Y / detail, Level.TileWidth / detail);
		var key = (sheet, x, y, TileTurn.Of(tile));
		if (_turned.TryGetValue(key, out var known))
			return known;
		if (_turned.Count >= KeptTurns)
			_turned.Clear();
		return _turned[key] = TileTurn.Picture(sheet, RectI.From(x, y, x + size, y + size), TileTurn.Of(tile));
	}

	/// <summary>Makes a single level larger or smaller on the right and at the bottom.</summary>
	/// <param name="width">The new width in tiles.</param>
	/// <param name="height">The new height in tiles.</param>
	/// <returns>How many objects lay outside and are gone.</returns>
	public int Resize(int width, int height)
	{
		var gone = Level.Resize(Math.Clamp(width, 1, Level.LargestSize), Math.Clamp(height, 1, Level.LargestSize), Math.Max(0, TileTurn.Index(Primary)));
		foreach (var item in Level.Objects)
			KeepInside(item);
		Dirty = true;
		Touch();
		return gone;
	}

	/// <summary>A tile as the level at a place can hold it: only the Alpaxis format has turned ones.</summary>
	private int Held(int tile, int x, int y) => TileTurn.Of(tile) == 0 || OwnAt(x, y) ? tile : TileTurn.Index(tile);

	private static ExtraTileset? ExtraIn(Level? level, int layer) => LookIn(level, layer).Tileset is > 0 and var id ? level!.Tilesets.FirstOrDefault(extra => extra.Id == id) : null;
}

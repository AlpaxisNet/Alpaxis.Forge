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
	private IReadOnlyList<ScriptTileset> _loads = [];
	private int _turn;

	/// <summary>The picture of the tileset the active layer uses.</summary>
	public PixelImage? Tileset
	{
		get
		{
			if (_layerTileset.Revision != _revision || _layerTileset.Layer != Layer)
				_layerTileset = (_revision, Layer, TilesetPicture(Usable(ExtraOf(Layer))?.Name ?? (GMap is null ? RulesFile : GMap.Rules)));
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
	public ExtraTileset? ExtraAt(int layer, double x, double y) => ExtraIn(LevelAt(x, y), layer);

	/// <summary>The picture a layer is drawn with at a tile.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The picture; that of the first tileset when the one of the layer cannot be read.</returns>
	public PixelImage? PictureAt(int layer, double x, double y) => TilesetPicture(Usable(ExtraAt(layer, x, y))?.Name ?? FirstNameAt(x, y)) ?? _mainTileset;

	/// <summary>Which table tells the walls and water of a layer at a tile when no .apt does.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The tile, horizontally.</param>
	/// <param name="y">The tile, vertically.</param>
	/// <returns>The type of the tileset that counts there.</returns>
	public int TypeAt(int layer, double x, double y) => Usable(ExtraAt(layer, x, y))?.Type ?? (GMap is { } map && Level.TilesetType != 5 && LevelAt(x, y) is { Own: true } level ? level.TilesetName != "" ? level.TilesetType : map.Own ? map.TilesetType : Level.TilesetType : Level.TilesetType);

	/// <summary>What the tiles of a layer do at a place; null when no .apt counts there and the built-in tables do.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The column, in tiles.</param>
	/// <param name="y">The row, in tiles.</param>
	/// <returns>The tileset.</returns>
	public TilesetRules? RulesAt(int layer, double x, double y) => LevelAt(x, y) is not { Own: true } level ? null : Assets.Tileset(Usable(ExtraIn(level, layer))?.Name ?? RulesNameAt(x, y));

	/// <summary>Whether an .apt describes the tiles of any layer at a place.</summary>
	/// <param name="x">The column, in tiles.</param>
	/// <param name="y">The row, in tiles.</param>
	/// <returns>Whether one does.</returns>
	public bool HasRulesAt(double x, double y)
	{
		for (var layer = 0; layer < Level.Layers.Count; layer++)
			if (RulesAt(layer, x, y) is not null)
				return true;
		return false;
	}

	/// <summary>What the walking speed at a place is multiplied with.</summary>
	/// <param name="worldX">The place, in level pixels.</param>
	/// <param name="worldY">The place, in level pixels.</param>
	/// <returns>The speed of the lowest tile that sets one or is more than walkable; 1 without an .apt.</returns>
	public double SpeedAt(double worldX, double worldY)
	{
		var (x, y) = ((int)Math.Floor(worldX / Level.TileWidth), (int)Math.Floor(worldY / Level.TileWidth));
		for (var layer = 0; OwnAt(x, y) && x >= 0 && y >= 0 && x < Level.Width && y < Level.Height && layer < Level.Layers.Count; layer++)
			if (Level.GetTile(layer, x, y) is >= 0 and var tile && RulesAt(layer, x, y) is { } rules && (rules.SpeedAt(PlaceOf(tile)) != 1 || rules.TypeAt(PlaceOf(tile)) != 0))
				return rules.SpeedAt(PlaceOf(tile));
		return 1;
	}

	/// <summary>The place of a tile on a sheet that an .apt describes.</summary>
	/// <param name="tile">The tile; how it is turned does not count.</param>
	/// <returns>Its column and row.</returns>
	public static PointI PlaceOf(int tile) => new(TileTurn.Index(tile) % Level.TilesPerRow, TileTurn.Index(tile) / Level.TilesPerRow);

	/// <summary>The thing of an .apt that a tile of a layer belongs to. It counts only when all its tiles are in place, and also when it was mirrored or turned as a whole.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The column, in tiles.</param>
	/// <param name="y">The row, in tiles.</param>
	/// <returns>The last thing of the file that fits; null when there is none or the layer is above the player.</returns>
	public PlacedThing? ThingAt(int layer, int x, int y)
	{
		if (x < 0 || y < 0 || x >= Level.Width || y >= Level.Height || LookAt(layer, x, y).Above || RulesAt(layer, x, y) is not { } rules || Level.GetTile(layer, x, y) is not (>= 0 and var tile))
			return null;
		foreach (var thing in Enumerable.Reverse(rules.Things).Where(thing => PlaceOf(tile).In(thing.Area)))
		{
			var width = thing.Area.Dx;
			(int[] Tiles, int Width) Turned(PointI from) => TileTurn.Whole([.. Enumerable.Range(0, width * thing.Area.Dy).Select(cell => (from.Y + cell / width) * Level.TilesPerRow + from.X + cell % width)], width, TileTurn.Of(tile));
			var (whole, columns) = Turned(thing.Area.Min);
			var (cell, rows) = (Array.IndexOf(whole, tile), whole.Length / columns);
			var area = RectI.From(x - cell % columns, y - cell / columns, x - cell % columns + columns, y - cell / columns + rows);
			if (area.Min.X >= 0 && area.Min.Y >= 0 && area.Max.X <= Level.Width && area.Max.Y <= Level.Height && whole.Select((wanted, at) => Level.GetTile(layer, area.Min.X + at % columns, area.Min.Y + at / columns) == wanted).All(fits => fits))
				return new PlacedThing(thing, area, whole, Turned(thing.Left).Tiles);
		}
		return null;
	}

	/// <summary>The animation a tile of a layer belongs to.</summary>
	/// <param name="layer">The layer.</param>
	/// <param name="x">The column, in tiles.</param>
	/// <param name="y">The row, in tiles.</param>
	/// <returns>The animation of the .apt that counts there; null when the tile stands still.</returns>
	public TileAnimation? AnimationAt(int layer, int x, int y) => RulesAt(layer, x, y) is { Animations.Count: > 0 } rules && Level.GetTile(layer, x, y) is >= 0 and var tile ? rules.Animations.FindLast(animation => PlaceOf(tile).In(animation.Area)) : null;

	/// <summary>A tile as it looks at a time of its animation.</summary>
	/// <param name="tile">The tile of the first step.</param>
	/// <param name="animation">The animation; null for none.</param>
	/// <param name="time">The time in milliseconds.</param>
	/// <returns>The tile to draw.</returns>
	public static int Moved(int tile, TileAnimation? animation, long time) => animation is null ? tile : (int)(time / animation.Time % animation.Steps) is var step ? tile + step * (animation.Step.Y * Level.TilesPerRow + animation.Step.X) : tile;

	/// <summary>A number for what moves in a level; it changes with the animations of its tilesets.</summary>
	/// <param name="x">A column in the level, in tiles.</param>
	/// <param name="y">A row in the level, in tiles.</param>
	/// <returns>The number; 0 when nothing can move.</returns>
	public int MovingKey(int x, int y)
	{
		var key = new HashCode();
		var any = false;
		for (var layer = 0; OwnAt(x, y) && layer < Level.Layers.Count; layer++)
			foreach (var animation in RulesAt(layer, x, y)?.Animations ?? [])
			{
				key.Add(animation);
				any = true;
			}
		return any ? key.ToHashCode() | 1 : 0;
	}

	/// <summary>The places with a tile that moves.</summary>
	/// <param name="tiles">Where to look, in tiles; on a map within one level.</param>
	/// <param name="pass">What is shown, as in <see cref="Bitmap"/>.</param>
	/// <returns>The places.</returns>
	public HashSet<PointI> MovingPlaces(RectI tiles, int pass)
	{
		var found = new HashSet<PointI>();
		for (var layer = 0; layer < Level.Layers.Count; layer++)
			if (Draws(layer, LookAt(layer, tiles.Min.X, tiles.Min.Y), pass) && RulesAt(layer, tiles.Min.X, tiles.Min.Y) is { Animations.Count: > 0 })
				for (var y = tiles.Min.Y; y < tiles.Max.Y; y++)
					for (var x = tiles.Min.X; x < tiles.Max.X; x++)
						if (AnimationAt(layer, x, y) is { Steps: > 1 })
							found.Add(new PointI(x, y));
		return found;
	}

	/// <summary>The .apt a level uses for the layers without a tileset of their own.</summary>
	/// <param name="x">A column in the level, in tiles.</param>
	/// <param name="y">A row in the level, in tiles.</param>
	/// <returns>Its file name; empty when the level uses none.</returns>
	public string RulesNameAt(double x, double y) => LevelAt(x, y) is { Own: true } level ? RulesName(level, GMap is null ? Name : Members[MemberAt(x, y)].Name) : "";

	/// <summary>The .apt that counts for the whole document: the one of the level, or the one the map names.</summary>
	public string RulesFile => GMap?.Rules ?? (Level.Own ? RulesName(Level, Name) : "");

	private string FirstNameAt(double x, double y)
	{
		var rules = GMap is null && _loads.Count == 0 ? "" : RulesNameAt(x, y);
		if (rules != "" || GMap is not { } map || Level.TilesetType == 5 || LevelAt(x, y) is not { Own: true } level || AptFormat.Is(level.TilesetName))
			return rules;
		if (level.TilesetName != "")
			return level.TilesetName;
		if (_ownTileset is { } own)
			return map.Own && TilesetName != own ? map.Tileset() : "";
		return map.Own && TilesetName != "" && map.Tileset() == "" ? Assets.DefaultTileset : "";
	}

	private Level? LevelAt(double x, double y) => GMap is null ? Level : MemberAt(x, y) is >= 0 and var index ? Members[index].Level : null;

	private string RulesName(Level level, string name)
	{
		if (_loads.Where(load => name.StartsWith(load.Start, StringComparison.OrdinalIgnoreCase)).MaxBy(load => load.Start.Length) is { } load)
			return load.File;
		var own = GMap is null ? TilesetName : level.TilesetName;
		if (AptFormat.Is(own) && Assets.Tileset(own) is not null)
			return own;
		return GMap is { Rules: { Length: > 0 } rules } && (own == "" || AptFormat.Is(own)) && Assets.Tileset(rules) is not null ? rules : "";
	}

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

	/// <summary>The tileset of a layer; null for an .apt that is missing or refused, because the layer then uses the first tileset.</summary>
	private ExtraTileset? Usable(ExtraTileset? extra) => extra is not null && AptFormat.Is(extra.Name) && Assets.Tileset(extra.Name) is null ? null : extra;

	private sealed record ScriptTileset(string File, string Start);

	private static ExtraTileset? ExtraIn(Level? level, int layer) => LookIn(level, layer).Tileset is > 0 and var id ? level!.Tilesets.FirstOrDefault(extra => extra.Id == id) : null;
}

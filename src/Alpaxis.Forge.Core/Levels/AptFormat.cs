using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Levels;

/// <summary>Reads and writes tilesets (.apt).</summary>
public static class AptFormat
{
	/// <summary>The extension of the files.</summary>
	public const string Extension = ".apt";

	private static readonly (string Word, BreakBy By)[] Ways = [("sword", BreakBy.Sword), ("bomb", BreakBy.Bomb), ("lift", BreakBy.Lift), ("horse", BreakBy.Horse)];

	/// <summary>Whether a file name is one of a tileset.</summary>
	/// <param name="name">The file name.</param>
	/// <returns>Whether it is.</returns>
	public static bool Is(string name) => name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

	/// <summary>Whether a text can be the name of an own type.</summary>
	/// <param name="name">The text.</param>
	/// <returns>Whether it can.</returns>
	public static bool IsTypeName(string name) => name != "" && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-') && TilesetRules.BuiltInNumber(name) < 0;

	/// <summary>Reads a file.</summary>
	/// <param name="data">Its bytes.</param>
	/// <returns>The tileset.</returns>
	public static TilesetRules Read(ReadOnlySpan<byte> data)
	{
		var elements = ApxText.Read(data, ApxText.TilesetHeader);
		var rules = new TilesetRules();
		foreach (var element in elements)
			switch (element.Name)
			{
				case "image" when rules.Image == "":
					rules.Image = element.Value(0);
					break;
				case "like" when element.Whole("type", -1) is >= 0 and <= 2 and var like:
					rules.Like = like;
					break;
				case "outside" when Point(element, "at", default) is var outside && TilesetRules.Has(outside):
					rules.Outside = outside;
					break;
				case "type" when rules.OwnType(element.Value(0)) is null:
					rules.Types.Add(ReadType(element));
					break;
				case "animate" when new TileAnimation(Area(element, new PointI(1, 1)), Math.Max(1, element.Whole("steps", 4)), Point(element, "step", new PointI(0, 1)), Math.Max(1, element.Whole("time", 150))) is var animation && animation.Fits:
					rules.Animations.Add(animation);
					break;
				case "break" when (Area(element, new PointI(2, 2)), Point(element, "left", default)) is var (area, left) && TilesetRules.Has(area) && TilesetRules.Has(area.Add(new PointI(left.X - area.Min.X, left.Y - area.Min.Y))):
					var words = element.Text("by").Split(',');
					rules.Things.Add(new BreakableThing(element.Value(0), area, left, Ways.Where(way => words.Contains(way.Word)).Aggregate(BreakBy.None, (by, way) => by | way.By), element.Whole("glove", 1), element.Whole("carry", 261), element.Whole("leaps")));
					break;
			}
		if (rules.Image == "")
			throw new LevelFormatException("the tileset names no image");
		foreach (var element in elements.Where(element => element.Name == "tiles"))
			Paint(rules, element);
		return rules;
	}

	/// <summary>Writes a file.</summary>
	/// <param name="rules">The tileset.</param>
	/// <returns>Its bytes.</returns>
	public static byte[] Write(TilesetRules rules)
	{
		var text = ApxText.Begin(ApxText.TilesetHeader);
		text.Append("image").Value(rules.Image).Append('\n');
		if (rules.Like is { } like)
			text.Append("like").Named("type", like).Append('\n');
		if (rules.Outside != default)
			text.Append("outside").Named("at", Pair(rules.Outside)).Append('\n');
		foreach (var type in rules.Types)
			text.Append("type").Value(type.Name).Named("like", TilesetRules.BuiltIn[type.Like], TilesetRules.BuiltIn[0]).Named("speed", type.Speed, 1).Named("color", type.Color is { } color ? ColorText(color) : "", "").Append('\n');
		foreach (var element in rules.Undefined)
			WriteElement(text, element);
		WriteTiles(text, rules);
		foreach (var animation in rules.Animations)
			WriteArea(text.Append("animate"), animation.Area, new PointI(1, 1)).Named("steps", animation.Steps, 4).Named("step", Pair(animation.Step), "0,1").Named("time", animation.Time, 150).Append('\n');
		foreach (var thing in rules.Things)
			WriteArea(text.Append("break").Value(thing.Name), thing.Area, new PointI(2, 2)).Named("left", Pair(thing.Left)).Named("by", thing.By == BreakBy.None ? "none" : string.Join(',', Ways.Where(way => thing.By.HasFlag(way.By)).Select(way => way.Word))).Named("glove", thing.Glove, 1).Named("carry", thing.Carry, 261).Named("leaps", thing.Leaps, 0).Append('\n');
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Gives the tiles of a line their type; a line with a type nobody defined is kept aside.</summary>
	/// <param name="rules">The tileset.</param>
	/// <param name="element">The line.</param>
	internal static void Paint(TilesetRules rules, ApxElement element)
	{
		var type = element.Value(0);
		var number = TilesetRules.BuiltInNumber(type);
		if (number < 0 && rules.OwnType(type) is null)
		{
			if (type != "" && type.All(char.IsAsciiDigit))
				throw new LevelFormatException("there is no tile type " + type);
			rules.Undefined.Add(element);
			return;
		}
		var name = number < 0 ? type : TilesetRules.BuiltIn[number];
		foreach (var value in element.Values.Skip(1))
			if (Tile(value) is { } tile)
				rules.Paint(new RectI(tile, new PointI(tile.X + 1, tile.Y + 1)), name);
		if (element.Text("at") != "")
			rules.Paint(Area(element, new PointI(1, 1)), name);
	}

	private static PointI? Tile(string text) => text.Split(',') is [var x, var y]
		? int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var column) && int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var row) ? new PointI(column, row) : null
		: int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < TilesetRules.Columns * TilesetRules.Rows ? TilesetRules.Place(number) : null;

	private static OwnTileType ReadType(ApxElement element)
	{
		var name = element.Value(0);
		if (!IsTypeName(name))
			throw new LevelFormatException(TilesetRules.BuiltInNumber(name) < 0 ? $"\"{name}\" cannot be the name of a tile type" : $"{name} is a built-in tile type and cannot be defined again");
		var parts = element.Text("color").Split(',').Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= 1 ? (int)Math.Round(number * 255) : -1).ToArray();
		return new OwnTileType(name, Math.Max(0, TilesetRules.BuiltInNumber(element.Text("like"))), Math.Max(0, element.Number("speed", 1)), parts is [>= 0 and var red, >= 0 and var green, >= 0 and var blue] ? new Rgba((byte)red, (byte)green, (byte)blue) : null);
	}

	private static PointI Point(ApxElement element, string key, PointI missing) => element.Text(key) == "" ? missing : element.Numbers(key, 2) is [var x, var y] ? new PointI((int)x, (int)y) : missing;

	private static RectI Area(ApxElement element, PointI size) => (Point(element, "at", default), Point(element, "size", size)) is var (at, wide) ? new RectI(at, new PointI(at.X + wide.X, at.Y + wide.Y)) : default;

	private static string Pair(PointI point) => string.Create(CultureInfo.InvariantCulture, $"{point.X},{point.Y}");

	private static string ColorText(Rgba color) => string.Join(',', new[] { color.R, color.G, color.B }.Select(part => Math.Round(part / 255.0, 3).ToString(CultureInfo.InvariantCulture)));

	private static StringBuilder WriteArea(StringBuilder text, RectI area, PointI usual) => text.Named("at", Pair(area.Min)).Named("size", Pair(new PointI(area.Max.X - area.Min.X, area.Max.Y - area.Min.Y)), Pair(usual));

	private static void WriteElement(StringBuilder text, ApxElement element)
	{
		text.Append(element.Name);
		foreach (var value in element.Values)
			text.Value(value);
		foreach (var (key, value) in element.Named)
			text.Named(key, value);
		text.Append('\n');
	}

	private static void WriteTiles(StringBuilder text, TilesetRules rules)
	{
		var left = rules.Painted.Select((type, cell) => type is not null && (rules.OwnType(type) is not null || rules.NumberOf(type) != rules.StartOf(new PointI(cell % TilesetRules.Columns, cell / TilesetRules.Columns))) ? type : null).ToArray();
		foreach (var type in left.OfType<string>().Distinct().ToList())
		{
			var single = new List<string>();
			while (Largest(left, type) is { } area)
			{
				for (var y = area.Min.Y; y < area.Max.Y; y++)
					Array.Clear(left, y * TilesetRules.Columns + area.Min.X, area.Max.X - area.Min.X);
				if (area.Max.X - area.Min.X == 1 && area.Max.Y - area.Min.Y == 1)
					single.Add(Pair(area.Min));
				else
					WriteArea(text.Append("tiles").Value(type), area, new PointI(1, 1)).Append('\n');
			}
			foreach (var some in single.Chunk(16))
				some.Aggregate(text.Append("tiles").Value(type), (line, tile) => line.Value(tile)).Append('\n');
		}
	}

	private static RectI? Largest(string?[] cells, string type)
	{
		var heights = new int[TilesetRules.Columns];
		RectI? best = null;
		var most = 0;
		for (var y = 0; y < TilesetRules.Rows; y++)
			for (var x = 0; x < TilesetRules.Columns; x++)
			{
				heights[x] = cells[y * TilesetRules.Columns + x] == type ? heights[x] + 1 : 0;
				for (var (from, height) = (x, heights[x]); from >= 0 && (height = Math.Min(height, heights[from])) > 0; from--)
					if ((x - from + 1) * height is var size && size > most)
						(best, most) = (new RectI(new PointI(from, y - height + 1), new PointI(x + 1, y + 1)), size);
			}
		return best;
	}
}

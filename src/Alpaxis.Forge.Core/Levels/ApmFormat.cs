using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The Alpaxis map format (.apm), read into and written from the lines of the older one; FORMATS.md describes it.</summary>
public static class ApmFormat
{
	private static readonly (string Old, string New)[] Texts = [("MAPIMG", "image"), ("MINIMAPIMG", "minimap"), ("TILESET", "tileset"), ("GENERATED", "generated")];
	private static readonly (string Old, string New)[] Flags = [("LOADFULLMAP", "loadall"), ("NOAUTOMAPPING", "noautomap")];
	private static readonly (string Old, string New)[] Terrain = [("GENSEED", "seed"), ("GENBASE", "base"), ("GENEVENBORDERS", "evenborders"), ("GENHEIGHT", "height"), ("GENCHAOS", "chaos"), ("LEVHEIGHT", "levelheight"), ("LEVCHAOS", "levelchaos")];
	private static readonly (string Old, string New)[] Tables = [("HEIGHTMAP", "heightmap"), ("RANDOMSEEDS", "seeds")];

	/// <summary>Writes a map of levels that lie side by side.</summary>
	/// <param name="levels">The file names, row by row; an empty name is a place without a level.</param>
	/// <param name="tileset">The tileset of the whole map, or nothing.</param>
	/// <returns>The bytes of the file.</returns>
	public static byte[] Write(IReadOnlyList<IReadOnlyList<string>> levels, string tileset)
	{
		var text = ApxText.Begin(ApxText.MapHeader, AptFormat.Is(tileset) ? ApxText.Second : ApxText.First).Append(CultureInfo.InvariantCulture, $"size {levels[0].Count} {levels.Count}\n");
		if (tileset != "")
			text.Append("tileset").Value(tileset).Append('\n');
		return ByteText.Encode(text.Append("levels").Block(levels.Select(row => row.Aggregate(new StringBuilder(), (line, name) => name == "" ? line.Append(" -") : line.Value(name)).ToString().Trim())).ToString());
	}

	/// <summary>Turns an Alpaxis map into the lines of the older format.</summary>
	/// <param name="data">The bytes of the file.</param>
	/// <returns>The bytes in the older format.</returns>
	public static byte[] ToOld(ReadOnlySpan<byte> data)
	{
		var text = new StringBuilder("GRMAP001\n");
		var elements = ApxText.Read(data, ApxText.MapHeader);
		var size = elements.Find(element => element.Name == "size");
		var (width, height) = Size(size?.Value(0) ?? "", size?.Value(1) ?? "");
		text.Append(CultureInfo.InvariantCulture, $"WIDTH {width}\nHEIGHT {height}\n");
		foreach (var element in elements)
		{
			var rows = element.Block ?? [];
			switch (element.Name)
			{
				case "tilemap":
					text.Append("TILEMAP ").Append(string.Join(' ', element.Values)).Append('\n');
					break;
				case "terrain":
					foreach (var (old, name) in Terrain)
						if (element.Text(name) is { Length: > 0 } value)
							text.Append(old).Append(' ').Append(value).Append('\n');
					break;
				case "levels" when element.Whole("floor") == 0:
					Section(text, "LEVELNAMES", Enumerable.Range(0, height).Select(row => row < rows.Count ? ApxText.Words(rows[row]) : []).Select(names => string.Join(',', Enumerable.Range(0, width).Select(column => column < names.Count && names[column] != "-" ? "\"" + names[column] + "\"" : "\"\""))));
					break;
				case "loadfirst":
					Section(text, "LOADATSTART", rows.Select(row => string.Join(',', ApxText.Words(row).Select(name => "\"" + name + "\""))));
					break;
				case "heights":
					text.Append("HEIGHTS ").Append(element.Value(0)).Append(" 8 8\n").AppendJoin('\n', rows).Append("\nHEIGHTSEND\n");
					break;
				default:
					if (Find(Texts, element.Name) is { } word)
						text.Append(word).Append(' ').Append(element.Value(0)).Append('\n');
					else if (Find(Flags, element.Name) is { } flag)
						text.Append(flag).Append('\n');
					else if (Find(Tables, element.Name) is { } table)
						Section(text, table, rows.Select(row => string.Join(',', NwFormat.SplitValues(row))));
					break;
			}
		}
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Turns a map in the older format into an Alpaxis map.</summary>
	/// <param name="data">The bytes in the older format.</param>
	/// <param name="own">Lines the older format has no place for; they go before the levels.</param>
	/// <param name="floors">The floors beside the usual one; they go to the end.</param>
	/// <param name="type">The tile type table of the tileset.</param>
	/// <returns>The bytes of the file.</returns>
	public static byte[] FromOld(ReadOnlySpan<byte> data, string own = "", string floors = "", int type = 0)
	{
		var lines = ByteText.Decode(data).Split('\n').Select(line => line.Trim()).ToArray();
		string One(string key) => Array.Find(lines, line => Key(line) == key) is { } line ? line[key.Length..].Trim() : "";
		var text = ApxText.Begin(ApxText.MapHeader, floors == "" && !AptFormat.Is(One("TILESET")) ? ApxText.First : ApxText.Second);
		var (width, height) = Size(One("WIDTH"), One("HEIGHT"));
		text.Append(CultureInfo.InvariantCulture, $"size {width} {height}\n");
		var terrain = false;
		for (var index = 1; index < lines.Length; index++)
		{
			var key = Key(lines[index]);
			var value = lines[index][key.Length..].Trim();
			if (Array.Find(Texts, pair => pair.Old == key).New is { } word)
				text.Append(word).Value(value).Named("type", word == "tileset" && !AptFormat.Is(value) ? type : 0, 0).Append('\n');
			else if (Array.Find(Flags, pair => pair.Old == key).New is { } flag && !value.Equals("false", StringComparison.OrdinalIgnoreCase))
				text.Append(flag).Append('\n');
			else if (Array.Find(Tables, pair => pair.Old == key).New is { } table)
				text.Append(table).Block(Body(lines, ref index, key).Select(row => string.Join(' ', NwFormat.SplitValues(row))));
			else if (!terrain && Array.Exists(Terrain, pair => pair.Old == key))
			{
				terrain = true;
				text.Append("terrain");
				foreach (var (old, name) in Terrain)
					if (One(old) is { Length: > 0 } number)
						text.Named(name, number);
				text.Append('\n');
			}
			else if (key == "TILEMAP")
			{
				text.Append("tilemap");
				foreach (var part in NwFormat.SplitValues(value))
					text.Value(part);
				text.Append('\n');
			}
			else if (key == "LEVELNAMES")
			{
				var rows = Body(lines, ref index, key);
				text.Append(own).Append("levels").Block(Enumerable.Range(0, height).Select(row => Names(row < rows.Count ? rows[row] : "", width)));
				own = "";
			}
			else if (key == "LOADATSTART")
				text.Append("loadfirst").Block(Body(lines, ref index, key).Where(row => row != "").Select(row => Names(row)));
			else if (key == "HEIGHTS")
				text.Append("heights").Value(Member(value)).Block(Body(lines, ref index, key).Select(row => string.Join(' ', NwFormat.SplitValues(row))));
		}
		return ByteText.Encode(text.Append(own).Append(floors).ToString());
	}

	/// <summary>Reads the names of the levels of a floor.</summary>
	/// <param name="rows">The lines of the block.</param>
	/// <param name="width">The width of the map.</param>
	/// <param name="height">The height of the map.</param>
	/// <returns>The names, row by row; an empty name is a place without a level.</returns>
	internal static List<List<string>> Floor(List<string> rows, int width, int height) => [.. Enumerable.Range(0, height).Select(row => row < rows.Count ? ApxText.Words(rows[row]) : []).Select(names => Enumerable.Range(0, width).Select(column => column < names.Count && names[column] != "-" ? names[column] : "").ToList())];

	/// <summary>Writes the names of the levels of a floor.</summary>
	/// <param name="text">The text to write to.</param>
	/// <param name="floor">The number of the floor.</param>
	/// <param name="names">The names, row by row.</param>
	internal static void WriteFloor(StringBuilder text, int floor, List<List<string>> names) => text.Append("levels").Named("floor", floor).Block(names.Select(row => row.Aggregate(new StringBuilder(), (line, name) => name == "" ? line.Append(" -") : line.Value(name)).ToString().Trim()));

	private static (int Width, int Height) Size(string width, string height) => (GoNumber.Atoi(width), GoNumber.Atoi(height)) is (> 0, > 0) and var size ? size : throw new LevelFormatException("the map has no size");

	private static string? Find((string Old, string New)[] pairs, string name) => Array.Find(pairs, pair => pair.New == name).Old;

	private static string Key(string line) => line.IndexOfAny([' ', '\t']) is >= 0 and var end ? line[..end] : line;

	/// <summary>The level a HEIGHTS line names: everything before the two sizes at its end.</summary>
	private static string Member(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 2 } words ? string.Join(' ', words[..^2]) : value;

	/// <summary>The names of a row; with a width, every place up to it has a name or the sign for none.</summary>
	private static string Names(string row, int width = 0)
	{
		var names = row.Split(',').Select(name => name.Trim().Trim('"')).ToList();
		var text = new StringBuilder();
		for (var column = 0; column < (width == 0 ? names.Count : width); column++)
			if (column < names.Count && names[column] != "")
				text.Value(names[column]);
			else if (width > 0)
				text.Append(" -");
		return text.ToString().Trim();
	}

	private static List<string> Body(string[] lines, ref int index, string key)
	{
		var rows = new List<string>();
		for (index++; index < lines.Length && lines[index] != key + "END"; index++)
			rows.Add(lines[index]);
		return rows;
	}

	private static void Section(StringBuilder text, string name, IEnumerable<string> rows) => text.Append(name).Append('\n').Append(string.Concat(rows.Select(row => row + "\n"))).Append(name).Append("END\n");
}

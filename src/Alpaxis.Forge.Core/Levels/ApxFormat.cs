using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Levels;

/// <summary>The Alpaxis level format (.apx); FORMATS.md describes it.</summary>
public static class ApxFormat
{
	/// <summary>The name of the format.</summary>
	public const string Name = "apx";

	/// <summary>The extension of level files.</summary>
	public const string Extension = "." + Name;

	private const string NoTile = "//";

	/// <summary>Writes a level.</summary>
	/// <param name="level">The level.</param>
	/// <returns>The bytes of the file.</returns>
	public static byte[] Encode(Level level)
	{
		var text = ApxText.Begin(ApxText.LevelHeader, level.HasOwnSize || level.Tilesets.Count > 0 || level.HasTurns || AptFormat.Is(level.TilesetName) ? ApxText.Second : ApxText.First);
		level.About.Write(text);
		if (level.HasOwnSize)
			text.Append(CultureInfo.InvariantCulture, $"size {level.Width} {level.Height}\n");
		if (level.TilesetName != "")
			text.Append("tileset").Value(level.TilesetName).Named("type", level.TilesetType, 0).Append('\n');
		foreach (var extra in level.Tilesets)
			text.Append("tileset").Value(extra.Name).Named("id", extra.Id).Named("type", extra.Type, 0).Append('\n');
		if (!level.Settings.IsEmpty)
			level.Settings.Write(text.Append("settings")).Append('\n');
		for (var index = 0; index < level.Layers.Count; index++)
		{
			if (index == 0 || !level.Layers[index].Look.IsPlain || Array.Exists(level.Layers[index].Tiles, tile => tile >= 0))
				level.Layers[index].Look.Write(text.Append(CultureInfo.InvariantCulture, $"layer {index}")).Block(Rows(level, index));
			if (Array.Exists(level.Layers[index].Tiles, tile => TileTurn.Of(tile) != 0))
				text.Append(CultureInfo.InvariantCulture, $"turns {index}").Block(Turns(level, index));
		}
		foreach (var item in level.Objects)
			AppendObject(text, item);
		if (level.Heights is { } heights)
			text.Append("heights").Block(Enumerable.Range(0, 9).Select(row => string.Join(' ', heights.Skip(row * 9).Take(9).Select(height => Math.Abs(height) < 0.0001 ? "0" : GoNumber.FormatPlain(height)))));
		return ByteText.Encode(text.ToString());
	}

	/// <summary>Reads a level.</summary>
	/// <param name="data">The bytes of the file.</param>
	/// <returns>The level.</returns>
	public static Level Decode(ReadOnlySpan<byte> data)
	{
		var elements = ApxText.Read(data, ApxText.LevelHeader);
		var level = new Level { SourceFormat = Name };
		if (elements.Find(element => element.Name == "size") is { } size)
		{
			(level.Width, level.Height) = (GoNumber.Atoi(size.Value(0)), GoNumber.Atoi(size.Value(1)));
			if (level.Width is < 1 or > Level.LargestSize || level.Height is < 1 or > Level.LargestSize)
				throw new LevelFormatException(string.Create(CultureInfo.InvariantCulture, $"a level is 1 to {Level.LargestSize} tiles wide and high"));
		}
		level.EnsureLayer(0);
		foreach (var element in elements)
		{
			switch (element.Name)
			{
				case "tileset" when element.Whole("id") is > 0 and var id:
					level.Tilesets = [.. level.Tilesets.Where(extra => extra.Id != id), new ExtraTileset(id, element.Value(0), element.Whole("type"))];
					break;
				case "tileset":
					(level.TilesetName, level.TilesetType) = (element.Value(0), element.Whole("type"));
					break;
				case FileAbout.Element:
					level.About = FileAbout.Read(element);
					break;
				case "settings":
					level.Settings = LevelSettings.Read(element);
					break;
				case "layer" when element.Block is { } rows && GoNumber.Atoi(element.Value(0)) is var layer and >= 0:
					level.EnsureLayer(layer);
					level.Layers[layer].Look = LayerLook.Read(element);
					foreach (var row in rows)
						ReadRow(level, layer, row);
					break;
				case "heights" when element.Block is { } rows:
					level.Heights = new double[81];
					for (var row = 0; row < 9 && row < rows.Count; row++)
						foreach (var (value, column) in NwFormat.SplitValues(rows[row]).Take(9).Select((value, column) => (value, column)))
							level.Heights[row * 9 + column] = GoNumber.ParseFloat(value);
					break;
				default:
					if (ReadObject(element) is { } item)
						level.AddObject(item);
					break;
			}
		}
		foreach (var element in elements)
			if (element is { Name: "turns", Block: { } rows } && GoNumber.Atoi(element.Value(0)) is var layer and >= 0 && layer < level.Layers.Count)
				foreach (var row in rows)
					ReadTurns(level, layer, row);
		return level;
	}

	private static IEnumerable<string> Turns(Level level, int layer)
	{
		for (var y = 0; y < level.Height; y++)
		{
			var turns = level.Layers[layer].Tiles.Skip(y * level.Width).Take(level.Width).Select(TileTurn.Of).ToList();
			var (start, end) = (turns.FindIndex(turn => turn != 0), turns.FindLastIndex(turn => turn != 0));
			if (start >= 0)
				yield return string.Create(CultureInfo.InvariantCulture, $"{start} {y} {string.Concat(turns[start..(end + 1)])}");
		}
	}

	private static void ReadTurns(Level level, int layer, string row)
	{
		var words = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length < 3)
			return;
		var (x, y) = (GoNumber.Atoi(words[0]), GoNumber.Atoi(words[1]));
		foreach (var digit in words[2])
		{
			if (digit is >= '0' and <= '7')
				level.SetTile(layer, x, y, TileTurn.With(level.GetTile(layer, x, y), digit - '0'));
			x++;
		}
	}

	private static IEnumerable<string> Rows(Level level, int layer)
	{
		var tiles = level.Layers[layer].Tiles;
		for (var y = 0; y < level.Height; y++)
		{
			var end = level.Width;
			while (layer > 0 && end > 0 && tiles[y * level.Width + end - 1] < 0)
				end--;
			var start = 0;
			while (layer > 0 && start < end && tiles[y * level.Width + start] < 0)
				start++;
			if (start >= end)
				continue;
			var row = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{start} {y} ");
			for (var x = start; x < end; x++)
				row.Append(layer > 0 && tiles[y * level.Width + x] < 0 ? NoTile : NwFormat.EncodeTile(tiles[y * level.Width + x]));
			yield return row.ToString();
		}
	}

	private static void ReadRow(Level level, int layer, string row)
	{
		var words = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length < 3)
			return;
		var (x, y, tiles) = (GoNumber.Atoi(words[0]), GoNumber.Atoi(words[1]), words[2]);
		for (var at = 0; at + 1 < tiles.Length; at += 2, x++)
			if (tiles.Substring(at, 2) is var pair && (layer == 0 || pair != NoTile) && NwFormat.TryDecodeTile(pair, out var tile))
				level.SetTile(layer, x, y, tile);
	}

	private static StringBuilder Place(StringBuilder text, string name, LevelObject item) => text.Append(name).Append(" x=").Append(GoNumber.FormatCoordinate(item.X)).Append(" y=").Append(GoNumber.FormatCoordinate(item.Y));

	private static void AppendObject(StringBuilder text, LevelObject item)
	{
		switch (item.Type)
		{
			case LevelObjectKind.Link:
				Place(text, "link", item).Named("width", item.Width).Named("height", item.Height).Named("to", item.NextLevel).Named("at", item.Spot, "").Named("newx", item.NextX == "" ? "0" : item.NextX).Named("newy", item.NextY == "" ? "0" : item.NextY).Named("newlayer", item.NextLayer, 0).Named("layer", item.LayerIndex, 0).Append('\n');
				break;
			case LevelObjectKind.Sign:
				Place(text, "sign", item).Named("layer", item.LayerIndex, 0).Block(ApxText.Lines(item.Text));
				break;
			case LevelObjectKind.Chest:
				Place(text, "chest", item).Named("item", item.ItemName == "" ? "greenrupee" : item.ItemName).Named("sign", item.SignIndex, -1).Named("layer", item.LayerIndex, 0).Append('\n');
				break;
			case LevelObjectKind.Baddy:
				Place(text, "baddy", item).Named("type", item.BaddyType).Named("layer", item.LayerIndex, 0).Block(item.Verses.Take(3));
				break;
			case LevelObjectKind.Npc:
				Place(item.Name == "" ? text.Append("npc") : text.Append("npc").Value(item.Name), "", item).Named("image", item.Image, "").Named("class", item.Class, "").Named("layer", item.LayerIndex, 0).Block(ApxText.Lines(item.Code.TrimEnd('\n')));
				break;
			case LevelObjectKind.Spot:
				Place(text.Append("spot").Value(item.Spot), "", item).Named("dir", item.Direction, "").Named("layer", item.LayerIndex, 0).Append('\n');
				break;
			case LevelObjectKind.Area:
				Place(text.Append("area").Value(item.Name), "", item).Named("width", item.Width).Named("height", item.Height).Append('\n');
				break;
			case LevelObjectKind.Note:
				Place(text.Append("note").Value(item.Text), "", item).Named("layer", item.LayerIndex, 0).Append('\n');
				break;
		}
	}

	private static LevelObject? ReadObject(ApxElement element)
	{
		var item = new LevelObject { X = element.Number("x"), Y = element.Number("y"), LayerIndex = element.Whole("layer") };
		var block = element.Block ?? [];
		switch (element.Name)
		{
			case "link":
				item.Type = LevelObjectKind.Link;
				(item.Width, item.Height, item.NextLevel, item.NextX, item.NextY, item.NextLayer, item.Spot) = (element.Whole("width", 1), element.Whole("height", 1), element.Text("to"), element.Text("newx", "0"), element.Text("newy", "0"), element.Whole("newlayer"), element.Text("at"));
				return item;
			case "sign":
				item.Type = LevelObjectKind.Sign;
				item.Text = string.Concat(block.Select(line => line + "\n"));
				return item;
			case "chest":
				item.Type = LevelObjectKind.Chest;
				(item.ItemName, item.SignIndex) = (element.Text("item", "greenrupee"), element.Whole("sign", -1));
				return item;
			case "baddy":
				item.Type = LevelObjectKind.Baddy;
				item.BaddyType = element.Whole("type");
				for (var verse = 0; verse < 3 && verse < block.Count; verse++)
					item.Verses[verse] = block[verse];
				return item;
			case "npc":
				item.Type = LevelObjectKind.Npc;
				(item.Name, item.Image, item.Class, item.Code) = (element.Value(0), element.Text("image"), element.Text("class"), string.Join('\n', block).TrimEnd('\n'));
				return item;
			case "spot":
				(item.Type, item.Spot, item.Direction) = (LevelObjectKind.Spot, element.Value(0), LevelSpots.Directions.Contains(element.Text("dir")) ? element.Text("dir") : "");
				return item;
			case "area":
				(item.Type, item.Name, item.Width, item.Height) = (LevelObjectKind.Area, element.Value(0), Math.Max(1, element.Whole("width", 1)), Math.Max(1, element.Whole("height", 1)));
				return item;
			case "note":
				(item.Type, item.Text) = (LevelObjectKind.Note, element.Value(0));
				return item;
			default:
				return null;
		}
	}
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	private Dictionary<int, FloorState> _floors = [];

	/// <summary>The floor of the map that is shown and edited; 0 is the usual one.</summary>
	public int Floor { get; private set; }

	/// <summary>The floors of the map from the lowest to the highest.</summary>
	/// <returns>Their numbers; only 0 for a level and for a map without further floors.</returns>
	public List<int> Floors() => [.. _floors.Keys.Append(Floor).Order()];

	/// <summary>Shows another floor of the map.</summary>
	/// <param name="floor">Its number.</param>
	/// <returns>False when the map has no such floor.</returns>
	public bool ShowFloor(int floor)
	{
		if (!Floors().Contains(floor))
			return false;
		SwapTo(floor);
		Layer = Math.Min(Layer, Math.Max(0, Level.Layers.Count - 1));
		Touch();
		return true;
	}

	/// <summary>Adds an empty floor to a map in the Alpaxis format and shows it.</summary>
	/// <param name="floor">Its number.</param>
	/// <returns>False when the map cannot hold it or has it.</returns>
	public bool AddFloor(int floor)
	{
		if (GMap is not { Own: true } map || Floors().Contains(floor))
			return false;
		map.Floors[floor] = [.. Enumerable.Range(0, map.Height).Select(_ => Enumerable.Repeat("", map.Width).ToList())];
		BuildFloor(map, floor);
		return Changed(floor);
	}

	/// <summary>Takes a floor out of the map; the files of its levels stay.</summary>
	/// <param name="floor">Its number; the usual floor cannot be taken out.</param>
	/// <returns>False when there is no such floor.</returns>
	public bool RemoveFloor(int floor)
	{
		if (floor == 0 || GMap is not { } map || !Floors().Contains(floor))
			return false;
		SwapTo(0);
		map.Floors.Remove(floor);
		_floors.Remove(floor);
		return Changed(0);
	}

	/// <summary>Puts a new, empty level on the floor that is shown.</summary>
	/// <param name="column">Its column on the map.</param>
	/// <param name="row">Its row on the map.</param>
	/// <returns>The name of its file; null when the place is taken or lies on the usual floor.</returns>
	public string? AddToFloor(int column, int row)
	{
		if (Floor == 0 || GMap is not { } map || !map.Floors.TryGetValue(Floor, out var names) || row < 0 || row >= names.Count || column < 0 || column >= names[row].Count || names[row][column] != "")
			return null;
		var below = map.Grid() is var ground && row < ground.Count && column < ground[row].Count && ground[row][column] != "" ? ground[row][column] : string.Create(CultureInfo.InvariantCulture, $"{GoPath.Base(Name)[..^GoPath.Ext(Name).Length]}_{column}_{row}");
		var stem = below[..^GoPath.Ext(below).Length] + string.Create(CultureInfo.InvariantCulture, $"_{(Floor < 0 ? "b" : "f")}{Math.Abs(Floor)}");
		var name = stem + ApxFormat.Extension;
		for (var number = 2; MapLevels().Contains(name, StringComparer.OrdinalIgnoreCase); number++)
			name = string.Create(CultureInfo.InvariantCulture, $"{stem}_{number}{ApxFormat.Extension}");
		names[row][column] = name;
		var level = Level.Create();
		(level.SourceFormat, level.TilesetName, level.TilesetType) = (ApxFormat.Name, Level.TilesetName, TilesetType);
		Array.Fill(level.Layers[0].Tiles, Math.Max(0, TileTurn.Index(Primary)));
		Members.Add(new GMapCell { Name = name, X = column, Y = row });
		_places = null;
		Merge(member => member.Name == name ? level : null);
		Changed(Floor);
		return name;
	}

	/// <summary>Takes a level off the floor that is shown; its file stays.</summary>
	/// <param name="column">Its column on the map.</param>
	/// <param name="row">Its row on the map.</param>
	/// <returns>False when none is there or it lies on the usual floor.</returns>
	public bool RemoveFromFloor(int column, int row)
	{
		if (Floor == 0 || GMap is not { } map || Members.FindIndex(member => member.X == column && member.Y == row) is not (>= 0 and var index))
			return false;
		Level.Objects.RemoveAll(item => Owner(item) == index);
		foreach (var item in Level.Objects)
			item.Home = Owner(item) is var owner && owner > index ? owner : owner + 1;
		foreach (var layer in Level.Layers)
			for (var y = row * MemberSize; y < (row + 1) * MemberSize; y++)
				Array.Fill(layer.Tiles, -1, y * Level.Width + column * MemberSize, MemberSize);
		Members.RemoveAt(index);
		_places = null;
		map.Floors[Floor][row][column] = "";
		return Changed(Floor);
	}

	/// <summary>The file names of the levels on every floor.</summary>
	/// <returns>The names, those of the usual floor first.</returns>
	public List<string> MapLevels() => GMap is not { } map ? [] : [.. map.Grid().Concat(map.Floors.Values.SelectMany(names => names)).SelectMany(row => row).Where(name => name != "").Select(name => new GMapCell { Name = name }.File()).Distinct(StringComparer.OrdinalIgnoreCase)];

	private bool Changed(int floor)
	{
		ClearHistory();
		SwapTo(floor);
		Dirty = true;
		Touch();
		return true;
	}

	private void BuildFloor(GMap map, int floor)
	{
		var (level, cells) = NewMapLevel(map, floor);
		_floors[floor] = new FloorState(level, cells, []);
	}

	private void SwapTo(int floor)
	{
		if (floor == Floor || !_floors.Remove(floor, out var next))
			return;
		_floors[Floor] = new FloorState(Level, Members, Holes);
		(Floor, Level, Members, Holes) = (floor, next.Level, next.Members, next.Holes);
		(Level.TilesetName, Level.TilesetType) = (_ownTileset ?? TilesetName, TilesetType);
	}

	/// <summary>Goes through every floor, each shown while it is its turn, and shows the former one again.</summary>
	private void OnEveryFloor(Action act)
	{
		var shown = Floor;
		foreach (var floor in Floors())
		{
			SwapTo(floor);
			act();
		}
		SwapTo(shown);
	}

	/// <summary>The levels of every floor of a map.</summary>
	/// <returns>Those of the shown floor first.</returns>
	public List<GMapCell> AllMembers() => [.. Members, .. _floors.Values.SelectMany(floor => floor.Members)];

	/// <summary>The levels of every floor as they would be written; null for one that is not loaded.</summary>
	/// <returns>The levels with their data.</returns>
	public List<(GMapCell Cell, byte[]? Data)> EveryMember()
	{
		var found = new List<(GMapCell, byte[]?)>();
		OnEveryFloor(() => found.AddRange(Members.Select((member, index) => (member, Member(index) is { } level ? LevelFormat.Encode(level) : null))));
		return found;
	}

	/// <summary>A floor that is not shown.</summary>
	/// <param name="Level">The merged level.</param>
	/// <param name="Members">Its levels.</param>
	/// <param name="Holes">The cleared cells of the terrain.</param>
	private sealed record FloorState(Level Level, List<GMapCell> Members, HashSet<int> Holes);
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Editing;

public sealed partial class LevelDocument
{
	/// <summary>How many layers of a level in an older format a map takes over.</summary>
	private const int OldMapLayers = 3;

	private static (Level Level, List<GMapCell> Cells) NewMapLevel(GMap map, int floor = 0)
	{
		var cells = new List<GMapCell>();
		var columns = 0;
		var rows = 0;
		var grid = map.Grid(floor);
		for (var y = 0; y < grid.Count; y++)
		{
			for (var x = 0; x < grid[y].Count; x++)
				if (grid[y][x] != "")
					cells.Add(new GMapCell { Name = grid[y][x], X = x, Y = y });
			columns = Math.Max(columns, grid[y].Count);
			rows = y + 1;
		}
		columns = Math.Max(Math.Max(columns, map.Width), 1);
		rows = Math.Max(Math.Max(rows, map.Height), 1);
		var level = new Level { Width = columns * MemberSize, Height = rows * MemberSize, SourceFormat = "nw" };
		level.EnsureLayer(2);
		if (map.HasTerrain && floor == 0)
			level.TilesetType = 5;
		if (map.Tileset() is { Length: > 0 } tileset && !AptFormat.Is(tileset))
			level.TilesetName = tileset;
		return (level, cells);
	}

	/// <summary>Reads the member levels not loaded yet from beside the map, or else by file name from the working folder; for a map on a server from the other folders there.</summary>
	/// <param name="storage">The files.</param>
	/// <param name="progress">Gets how many levels of a map on a server were read, and of how many.</param>
	/// <param name="cancel">Ends the wait.</param>
	public async Task LoadMembersAsync(IForgeStorage storage, IProgress<(int Read, int All)>? progress = null, CancellationToken cancel = default)
	{
		if (GMap is null || Path == "")
			return;
		var found = new Dictionary<string, string>();
		var contents = new Dictionary<string, Level>();
		var fresh = !Members.Any(member => member.Level is not null);
		var wanted = AllMembers().Where(member => member.Level is null).ToList();
		Dictionary<string, FoundFile>? far = null;
		if (storage is IFarFiles files && files.IsFar(Path))
		{
			var names = wanted.Select(member => member.File()).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var read = progress is null ? null : new Counted(count => progress.Report((count, names.Count)));
			far = (await files.ReadManyAsync(GoPath.Dir(Path), names, read, cancel).ConfigureAwait(false)).ToDictionary(file => GoPath.Base(file.Path), StringComparer.OrdinalIgnoreCase);
		}
		foreach (var member in wanted)
		{
			var path = GoPath.Join(GoPath.Dir(Path), member.File());
			byte[]? data;
			if (far is not null)
			{
				var there = far.GetValueOrDefault(member.File());
				(path, data) = (there?.Path ?? path, there?.Content);
			}
			else
			{
				if (!await storage.ExistsAsync(path, cancel).ConfigureAwait(false) && Assets.TryFindWorkspaceFile(member.File(), out var indexed))
					path = indexed;
				data = await storage.ReadAsync(path, cancel).ConfigureAwait(false);
			}
			if (data is null)
				continue;
			try
			{
				var level = LevelFormat.Decode(data, path);
				member.Refused = level.HasOwnSize ? string.Create(CultureInfo.InvariantCulture, $"it is {level.Width}x{level.Height}, and on a map every level is {MemberSize}x{MemberSize}") : "";
				if (member.Refused != "")
					continue;
				contents[member.Name] = level;
				found[member.Name] = path;
			}
			catch (LevelFormatException)
			{
			}
		}
		OnEveryFloor(() => Merge(member => contents.GetValueOrDefault(member.Name)));
		var firstLoaded = Members.FindIndex(member => member.Level is not null && !AptFormat.Is(member.Level.TilesetName));
		if (fresh && firstLoaded >= 0 && GMap.Tileset() == "" && !GMap.HasTerrain && Members[firstLoaded].Level is { } sub && sub.TilesetName != TilesetName)
		{
			TilesetName = sub.TilesetName;
			Level.TilesetName = sub.TilesetName;
			TilesetType = sub.TilesetType;
			Level.TilesetType = sub.TilesetType;
			LoadTileset();
		}
		foreach (var (member, data) in EveryMember())
			if (data is not null && found.TryGetValue(member.Name, out var path) && path != "")
				(member.Path, member.Saved) = (path, data);
		_source = Path;
	}

	private sealed class Counted(Action<int> report) : IProgress<int>
	{
		public void Report(int value) => report(value);
	}

	/// <summary>Cuts one loaded member level out of the merged map level; null when it is not loaded.</summary>
	public Level? Member(int index)
	{
		if (index < 0 || index >= Members.Count || Members[index].Level is null)
			return null;
		var member = Members[index];
		var sub = member.Level!.ShallowCopy();
		sub.Width = MemberSize;
		sub.Height = MemberSize;
		if (!sub.Own)
			sub.TilesetName = Level.TilesetName;
		sub.Layers = [];
		sub.Objects = [];
		var originX = member.X * MemberSize;
		var originY = member.Y * MemberSize;
		for (var layer = 0; layer < Level.Layers.Count; layer++)
		{
			sub.EnsureLayer(layer);
			sub.Layers[layer].Look = LookIn(member.Level, layer);
			for (var y = 0; y < MemberSize; y++)
				for (var x = 0; x < MemberSize; x++)
					sub.SetTile(layer, x, y, Level.GetTile(layer, originX + x, originY + y));
		}
		foreach (var item in Level.Objects)
		{
			if (Owner(item) != index)
				continue;
			var moved = item.Clone();
			moved.X -= originX;
			moved.Y -= originY;
			sub.AddObject(moved);
		}
		return sub;
	}

	private void Merge(Func<GMapCell, Level?> load)
	{
		for (var index = 0; index < Members.Count; index++)
		{
			var member = Members[index];
			if (member.Level is not null)
				continue;
			var sub = load(member);
			if (sub is null)
				continue;
			member.Level = sub;
			for (var layer = 0; layer < (sub.Own ? sub.Layers.Count : Math.Min(OldMapLayers, sub.Layers.Count)); layer++)
			{
				Level.EnsureLayer(layer);
				for (var y = 0; y < MemberSize; y++)
				{
					for (var x = 0; x < MemberSize; x++)
					{
						var tile = sub.GetTile(layer, x, y);
						if (tile >= 0)
							Level.SetTile(layer, member.X * MemberSize + x, member.Y * MemberSize + y, tile);
					}
				}
			}
			foreach (var item in sub.Objects)
			{
				var placed = item.Clone();
				placed.X += member.X * MemberSize;
				placed.Y += member.Y * MemberSize;
				placed.Home = index + 1;
				placed.HomeX = placed.X;
				placed.HomeY = placed.Y;
				Level.AddObject(placed);
			}
		}
		Touch();
	}

	private int Owner(LevelObject item)
	{
		if (item.Home > 0 && item.X == item.HomeX && item.Y == item.HomeY)
			return item.Home - 1;
		return MemberAt(item.X, item.Y) is >= 0 and var index ? index : item.Home - 1;
	}

	private async Task<byte[]> SaveMapAsync(IForgeStorage storage, CancellationToken cancel)
	{
		var (map, changes) = (GMap!.SaveText(), Changes);
		var written = new List<(GMapCell Member, string Path, byte[] Data)>();
		foreach (var (member, data) in EveryMember())
		{
			var here = Path == _source && member.Path != "";
			if (data is null || (here && member.Saved is not null && data.AsSpan().SequenceEqual(member.Saved)))
				continue;
			var target = here ? member.Path : GoPath.Join(GoPath.Dir(Path), member.File());
			await storage.WriteAsync(target, data, cancel).ConfigureAwait(true);
			if (here)
				member.Saved = data;
			else
				written.Add((member, target, data));
		}
		var old = await storage.ReadAsync(Path, cancel).ConfigureAwait(true);
		if (old is null || !old.AsSpan().SequenceEqual(map))
			await storage.WriteAsync(Path, map, cancel).ConfigureAwait(true);
		foreach (var (member, target, data) in written)
			(member.Path, member.Saved) = (target, data);
		_source = Path;
		Dirty = Changes != changes;
		return map;
	}
}

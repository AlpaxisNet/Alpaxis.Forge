using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Mcp;
using static Alpaxis.Forge.UI.App.McpLevelSupport;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private void RegisterSettingsTools(McpRegistry r)
	{
		r.Tool("level_set_settings", args =>
		{
			var t = McpUse(args.Str("level"));
			var (owner, index) = McpSettingsOwner(t, args.Str("zone"));
			if (!t.Ed.HoldsSettings(owner, index))
				throw McpToolError.Failf("{0} cannot hold settings. Only .apx levels and .apm maps do: convert it first.", t.Label);
			var clear = args.Strings("clear").ToHashSet(StringComparer.Ordinal);
			var now = t.Ed.SettingsOf(owner, index);
			T? Value<T>(string key, T? old, Func<T?> given) => args.Has(key) ? given() : clear.Contains(key) ? default : old;
			var settings = new LevelSettings
			{
				Music = Value("music", now.Music, () => args.Str("music")),
				Volume = Value("volume", now.Volume, () => args.Num("volume")),
				Light = Value("light", now.Light, () => args.Num("light")),
				Weather = Value("weather", now.Weather, () => args.Str("weather") is { Length: > 0 } weather ? weather : null),
				Pk = Value("pk", now.Pk, () => args.Bool("pk")),
				Sparring = Value("sparring", now.Sparring, () => args.Bool("sparring")),
				Zoom = Value("zoom", now.Zoom, () => args.Num("zoom")),
			};
			if (settings != now)
			{
				t.Ed.Snapshot();
				t.Ed.SetSettings(owner, index, settings);
				McpCommit(t, false);
			}
			return Map(("level", t.Name), ("settings", McpSettings(settings)), ("in_force", McpSettings(settings.Over(t.Ed.SettingsBelow(owner, index)))));
		});
		r.Tool("map_set_zone", args =>
		{
			var t = McpUse(args.Str("level"));
			if (t.Ed.GMap is not { } map || t.Member >= 0)
				throw McpToolError.Failf("{0} is not a map. Zones belong to maps.", t.Label);
			if (!map.Own)
				throw McpToolError.Failf("{0} cannot hold zones. Only .apm maps do: convert it first.", t.Label);
			var name = args.Str("name");
			if (name.Trim() == "" || (args.Has("new_name") && args.Str("new_name").Trim() == ""))
				throw new McpToolError("The name of the zone is empty.");
			var at = map.Zones.FindIndex(zone => zone.Name == name);
			if (args.Bool("delete"))
			{
				if (at < 0)
					throw McpToolError.Failf("{0} has no zone {1}.", t.Label, name);
				t.Ed.Snapshot();
				map.Zones.RemoveAt(at);
			}
			else
			{
				var old = at < 0 ? new MapZone(name, 1, 1, map.Width, map.Height, LevelSettings.None) : map.Zones[at];
				var zone = old with { Name = args.Has("new_name") ? args.Str("new_name") : name, Left = args.IntOr("from_column", old.Left), Top = args.IntOr("from_row", old.Top), Right = args.IntOr("to_column", old.Right), Bottom = args.IntOr("to_row", old.Bottom) };
				if (zone.Left > zone.Right || zone.Top > zone.Bottom || zone.Right > map.Width || zone.Bottom > map.Height)
					throw McpToolError.Failf("Columns {0} to {1} and rows {2} to {3} are not a block of the map, which has {4} columns and {5} rows.", zone.Left, zone.Right, zone.Top, zone.Bottom, map.Width, map.Height);
				t.Ed.Snapshot();
				if (at < 0)
					map.Zones.Add(zone);
				else
					map.Zones[at] = zone;
			}
			McpCommit(t, false);
			return Map(("level", t.Name), ("zones", McpZones(map)));
		});
		r.Tool("map_set_mark", args =>
		{
			var t = McpUse(args.Str("level"));
			if (t.Ed.GMap is not { } map || t.Member >= 0)
				throw McpToolError.Failf("{0} is not a map. Marks belong to maps.", t.Label);
			if (!map.Own)
				throw McpToolError.Failf("{0} cannot hold marks. Only .apm maps do: convert it first.", t.Label);
			var name = args.Str("name");
			if (name.Trim() == "" || (args.Has("new_name") && args.Str("new_name").Trim() == ""))
				throw new McpToolError("The name of the mark is empty.");
			var at = map.Marks.FindIndex(mark => mark.Name == name);
			if (args.Bool("delete"))
			{
				if (at < 0)
					throw McpToolError.Failf("{0} has no mark {1}.", t.Label, name);
				t.Ed.Snapshot();
				map.Marks.RemoveAt(at);
			}
			else
			{
				var old = at < 0 ? new MapMark(name, "", LevelDocument.MemberSize / 2, LevelDocument.MemberSize / 2, "") : map.Marks[at];
				var mark = old with { Name = args.Has("new_name") ? args.Str("new_name") : name, Level = args.Has("in") ? args.Str("in") : old.Level, X = args.NumOr("x", old.X), Y = args.NumOr("y", old.Y), Icon = args.Has("icon") ? args.Str("icon") : old.Icon };
				if (!t.Ed.Members.Exists(member => member.File().Equals(mark.Level, StringComparison.OrdinalIgnoreCase)))
					throw McpToolError.Failf("in names the level the mark is in; {0} has no level \"{1}\".", t.Label, mark.Level);
				t.Ed.Snapshot();
				if (at < 0)
					map.Marks.Add(mark);
				else
					map.Marks[at] = mark;
			}
			McpCommit(t, false);
			return Map(("level", t.Name), ("marks", McpMarks(map)));
		});
	}

	private static (SettingsOwner Owner, int Index) McpSettingsOwner(McpLevelTarget t, string zone)
	{
		if (t.Ed.GMap is not { } map)
			return zone == "" ? (SettingsOwner.Level, 0) : throw McpToolError.Failf("{0} is not a map. Zones belong to maps.", t.Label);
		if (zone == "")
			return t.Member >= 0 ? (SettingsOwner.Member, t.Member) : (SettingsOwner.Map, 0);
		return map.Zones.FindIndex(item => item.Name == zone) is >= 0 and var index ? (SettingsOwner.Zone, index) : throw McpToolError.Failf("{0} has no zone {1}. Add it with map_set_zone.", t.Name, zone);
	}

	private static SortedDictionary<string, object?> McpSettings(LevelSettings settings) => new(settings.Values().ToDictionary(pair => pair.Key, pair => (object?)pair.Value), StringComparer.Ordinal);

	private static List<object?> McpMarks(GMap map) => [.. map.Marks.Select(mark => (object?)Map(("name", mark.Name), ("in", mark.Level), ("x", mark.X), ("y", mark.Y), ("icon", mark.Icon)))];

	private static List<object?> McpZones(GMap map) => [.. map.Zones.Select(zone => (object?)Map(("name", zone.Name), ("from", new List<object?> { zone.Left, zone.Top }), ("to", new List<object?> { zone.Right, zone.Bottom }), ("settings", McpSettings(zone.Settings))))];
}

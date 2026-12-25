using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly string[] YesNo = ["not set", "yes", "no"];
	private readonly Dictionary<string, (InputState State, string Seen)> _levelFields = [];
	private readonly ScrollState _levelSettingsScroll = new();
	private (SettingsOwner Owner, int Index) _settingsOwner;
	private (LevelDocument? Level, (SettingsOwner Owner, int Index) Owner) _settingsShown;
	private string _settingsEdited = "";

	/// <summary>Draws the settings of the level, or of the map, its zones and its levels.</summary>
	private void DrawLevelSettings(UiContext c, RectI r, LevelDocument level)
	{
		var owners = level.SettingsOwners().ToList();
		if (_settingsShown.Level != level || !owners.Contains(_settingsOwner))
			_settingsOwner = owners[0];
		if (_settingsShown != (level, _settingsOwner))
		{
			(_settingsShown, _settingsEdited) = ((level, _settingsOwner), "");
			_levelFields.Clear();
		}
		var (owner, index) = _settingsOwner;
		c.WithClip(r, () =>
		{
			var y = r.Min.Y + c.Dp(8) - _levelSettingsScroll.Offset;
			var (left, right) = (r.Min.X + c.Dp(8), r.Max.X - c.Dp(12));
			RectI Row(int height)
			{
				var row = RectI.From(left, y, right, y + c.Dp(height));
				y = row.Max.Y + c.Dp(5);
				return row;
			}
			if (level.GMap is { } map)
				DrawZoneRows(c, level, map, owners, Row);
			if (owner == SettingsOwner.Map && _settingsOwner == (owner, index) && level.GMap is { Own: true } floors)
				DrawFloorRows(c, level, floors, Row);
			if (_settingsOwner.Owner == SettingsOwner.Member && _settingsOwner.Index >= level.Members.Count)
				return;
			if (owner == SettingsOwner.Mark)
				return;
			if (!level.HoldsSettings(owner, index))
			{
				DrawNeedsOwn(c, "settings.needsOwn", Row(22), owner is SettingsOwner.Level or SettingsOwner.Member ? ApxFormat.Extension : FileTypes.Map);
				return;
			}
			if (owner == SettingsOwner.Level)
				DrawLevelSize(c, level, Row);
			var (now, below) = (level.SettingsOf(owner, index), level.SettingsBelow(owner, index));
			void Set(string key, LevelSettings settings)
			{
				if (settings != now)
					ChangeSettings(level, key, () => level.SetSettings(owner, index, settings));
			}
			void Text(string key, string label, string? value, string? inherited, string hint, Func<string, LevelSettings?> read)
			{
				var row = Row(24);
				c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				LevelField(c, key, RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), value ?? "", inherited is { Length: > 0 } ? inherited : hint, text => read(text) is { } settings ? () => Set(key, settings) : null);
			}
			void Number(string key, string label, double? value, double? inherited, string hint, double least, double most, Func<double?, LevelSettings> with) =>
				Text(key, label, value is { } set ? GoNumber.FormatPlain(set) : null, inherited is { } from ? GoNumber.FormatPlain(from) : null, hint, text => text == "" ? with(null) : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most ? with(number) : null);
			void Choice(string key, string label, string? value, string? inherited, IReadOnlyList<string> choices, Func<string?, LevelSettings> with)
			{
				var row = Row(24);
				c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
				var items = value is not null && !choices.Contains(value) ? [.. choices, value] : choices.ToList();
				DropdownButton(c, "settings." + key, RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), value ?? (inherited is null ? choices[0] : inherited + " (from the map)"), items, value is null ? 0 : items.IndexOf(value), at => Set(key + at.ToString(CultureInfo.InvariantCulture), with(at == 0 ? null : items[at])));
			}
			static string? Word(bool? flag) => flag switch { true => "yes", false => "no", null => null };
			static bool? Flag(string? word) => word switch { "yes" => true, "no" => false, _ => null };
			Text("music", "Music", now.Music, below.Music, "not set", text => now with { Music = text.Trim() is { Length: > 0 } file ? file : null });
			Number("volume", "Volume", now.Volume, below.Volume, "0 to 1", 0, 1, number => now with { Volume = number });
			Number("light", "Light", now.Light, below.Light, "0 (dark) to 1 (day)", 0, 1, number => now with { Light = number });
			Choice("weather", "Weather", now.Weather, below.Weather, ["not set", .. LevelSettings.Weathers], word => now with { Weather = word });
			Choice("pk", "PK", Word(now.Pk), Word(below.Pk), YesNo, word => now with { Pk = Flag(word) });
			Choice("sparring", "Sparring", Word(now.Sparring), Word(below.Sparring), YesNo, word => now with { Sparring = Flag(word) });
			Number("zoom", "Zoom", now.Zoom, below.Zoom, "1", 0.1, 10, number => now with { Zoom = number });
			if (owner != SettingsOwner.Zone)
			{
				var about = level.AboutOf(owner, index);
				foreach (var (key, label, said, hint) in new[] { ("author", "Author", about.Author, "who made it"), ("about", "About", about.Text, "what it is") })
				{
					var row = Row(24);
					c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
					LevelField(c, key, RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), said, hint, text => () => ChangeSettings(level, key, () => level.SetAbout(owner, index, key == "author" ? level.AboutOf(owner, index) with { Author = text.Trim() } : level.AboutOf(owner, index) with { Text = text.Trim() })));
				}
			}
			var height = y + _levelSettingsScroll.Offset - r.Min.Y;
			_levelSettingsScroll.Offset = Clamp(_levelSettingsScroll.Offset + Area("settings.scroll").UpdateScroll(c.Frame, r), 0, Math.Max(0, height - r.Dy));
			ScrollBar(c, "settings.bar", r, _levelSettingsScroll, height);
		});
	}

	private void DrawZoneRows(UiContext c, LevelDocument level, GMap map, List<(SettingsOwner Owner, int Index)> owners, Func<int, RectI> nextRow)
	{
		string NameOf((SettingsOwner Owner, int Index) item) => item.Owner switch
		{
			SettingsOwner.Map => "Whole map",
			SettingsOwner.Zone => "Zone: " + (map.Zones[item.Index].Name is { Length: > 0 } name ? name : "(no name)"),
			SettingsOwner.Mark => "Mark: " + (map.Marks[item.Index].Name is { Length: > 0 } name ? name : "(no name)"),
			_ => level.Members[item.Index].File(),
		};
		DropdownButton(c, "settings.owner", nextRow(24), NameOf(_settingsOwner), [.. owners.Select(NameOf)], owners.IndexOf(_settingsOwner), at => _settingsOwner = owners[at]);
		if (!map.Own)
			return;
		var (owner, index) = _settingsOwner;
		var buttons = nextRow(24);
		DrawButtons(c, buttons, ("settings.newZone", "New Zone", "Give a block of levels a name and settings", () => ChangeSettings(level, "zone+", () =>
		{
			map = level.GMap!;
			map.Zones.Add(new MapZone("New Zone", 1, 1, Math.Max(1, map.Width), Math.Max(1, map.Height), LevelSettings.None));
			_settingsOwner = (SettingsOwner.Zone, map.Zones.Count - 1);
		})), ("settings.newMark", "New Mark", "Show a place on the map screen of players", () => NewMapMark(level)));
		if (owner == SettingsOwner.Mark && _settingsOwner == (owner, index))
			DrawMapMarkRows(c, level, map, index, nextRow);
		if (owner != SettingsOwner.Zone || index >= map.Zones.Count)
			return;
		DrawButtons(c, nextRow(24), ("settings.deleteZone", "Delete Zone", "", () => ChangeSettings(level, "zone-", () =>
		{
			level.GMap!.Zones.RemoveAt(index);
			_settingsOwner = (SettingsOwner.Map, 0);
		})));
		if (_settingsOwner != (owner, index))
			return;
		var zone = map.Zones[index];
		void Change(string key, MapZone to)
		{
			if (to != zone)
				ChangeSettings(level, key, () => level.GMap!.Zones[index] = to);
		}
		var row = nextRow(24);
		c.TextMid(row, "Name", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		LevelField(c, "zone.name", RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), zone.Name, "", text => () => Change("zone.name", zone with { Name = text }));
		foreach (var (label, keys, column, line, most) in new[] { ("Columns", "x", zone.Left, zone.Right, map.Width), ("Rows", "y", zone.Top, zone.Bottom, map.Height) })
		{
			row = nextRow(24);
			c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			var (from, half) = (row.Min.X + c.Dp(70), (row.Max.X - row.Min.X - c.Dp(70) - c.Dp(24)) / 2);
			c.TextMid(RectI.From(from + half, row.Min.Y, from + half + c.Dp(24), row.Max.Y), "to", c.Metrics.BodySize, c.Th.TextDim, TextAlign.Center);
			foreach (var (key, first, value, x) in new[] { ("zone." + keys + "1", true, column, from), ("zone." + keys + "2", false, line, row.Max.X - half) })
				LevelField(c, key, RectI.From(x, row.Min.Y, x + half, row.Max.Y), value.ToString(CultureInfo.InvariantCulture), "", text =>
					!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number > most || (first ? number > line : number < column) ? null
						: () => Change(key, (keys, first) switch { ("x", true) => zone with { Left = number }, ("x", false) => zone with { Right = number }, ("y", true) => zone with { Top = number }, _ => zone with { Bottom = number } }));
		}
	}

	/// <summary>Changes settings of a level as one step to undo; typing on in the same field is the same step.</summary>
	private void ChangeSettings(LevelDocument level, string key, Action change)
	{
		if (_settingsEdited != key)
			level.Snapshot();
		_settingsEdited = key;
		change();
		level.Dirty = true;
		level.Touch();
		Host.RequestFrame();
	}

	/// <summary>Draws a field that changes the level while it is typed in; a text that cannot be used gets a red frame and changes nothing.</summary>
	private void LevelField(UiContext c, string key, RectI r, string now, string hint, Func<string, Action?> read)
	{
		var (state, seen) = _levelFields.TryGetValue(key, out var known) ? known : (new InputState(), now);
		if (!c.Focused(state))
		{
			if (state.Text != now)
				state.SetText(now);
			seen = now;
			if (_settingsEdited == key)
				_settingsEdited = "";
		}
		c.MarkRect("settings." + key, r);
		var (text, _) = c.Input(state, r, state.Text, hint);
		var use = read(text);
		if (c.Focused(state) && use is null)
			c.Stroke(r, 1, c.Th.Error);
		_levelFields[key] = (state, text);
		if (text != seen)
			use?.Invoke();
	}

	/// <summary>Draws the zones and marks over a map while its settings are open.</summary>
	private void DrawZones(UiContext c, LevelDocument level, RectI view)
	{
		if (RightTab != LevelSettingsTab || level.GMap is not { } map)
			return;
		var origin = view.Min + new PointI(level.PanX, level.PanY);
		int Edge(int levels) => LevelDocument.Scaled(levels * LevelDocument.MemberSize * 16, level.Scale);
		for (var index = 0; index < map.Zones.Count; index++)
		{
			var zone = map.Zones[index];
			var chosen = _settingsOwner == (SettingsOwner.Zone, index);
			var place = RectI.From(origin.X + Edge(zone.Left - 1), origin.Y + Edge(zone.Top - 1), origin.X + Edge(zone.Right), origin.Y + Edge(zone.Bottom));
			c.MarkRect("zone:" + zone.Name, place);
			c.Fill(place, (chosen ? c.Th.Accent : Warning).WithAlpha(0x22));
			c.Stroke(place, chosen ? 3 : 2, chosen ? c.Th.Accent : Warning);
			c.TextMid(RectI.From(place.Min.X + c.Dp(8), place.Min.Y + c.Dp(4), place.Max.X, place.Min.Y + c.Dp(24)), zone.Name, c.Metrics.BodySize, chosen ? c.Th.Accent : Warning, TextAlign.Start);
		}
		DrawMapMarks(c, level, map, origin);
	}
}

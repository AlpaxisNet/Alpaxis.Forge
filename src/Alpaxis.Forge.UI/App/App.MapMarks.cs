using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MarkIcon = 24;

	/// <summary>Adds a mark in the middle of what is shown of the map.</summary>
	private void NewMapMark(LevelDocument level)
	{
		var (x, y, _) = level.SelectedTileCoords(CanvasRect.Dx / 2, CanvasRect.Dy / 2);
		var member = level.Members.Find(cell => cell.Level is not null && cell.X == x / LevelDocument.MemberSize && cell.Y == y / LevelDocument.MemberSize) ?? level.Members.Find(cell => cell.Level is not null);
		if (member is null)
			return;
		(x, y) = member.X == x / LevelDocument.MemberSize && member.Y == y / LevelDocument.MemberSize ? (x % LevelDocument.MemberSize, y % LevelDocument.MemberSize) : (LevelDocument.MemberSize / 2, LevelDocument.MemberSize / 2);
		ChangeSettings(level, "mark+", () => level.GMap!.Marks.Add(new MapMark("New Mark", member.File(), x, y, "")));
		_settingsOwner = (SettingsOwner.Mark, level.GMap!.Marks.Count - 1);
	}

	/// <summary>Draws the fields of a mark in the settings of the map.</summary>
	private void DrawMapMarkRows(UiContext c, LevelDocument level, GMap map, int index, Func<int, RectI> nextRow)
	{
		DrawButtons(c, nextRow(24), ("settings.deleteMark", "Delete Mark", "", () => ChangeSettings(level, "mark-", () =>
		{
			level.GMap!.Marks.RemoveAt(index);
			_settingsOwner = (SettingsOwner.Map, 0);
		})));
		if (_settingsOwner != (SettingsOwner.Mark, index))
			return;
		var mark = map.Marks[index];
		void Change(string key, MapMark to)
		{
			if (to != mark)
				ChangeSettings(level, key, () => level.GMap!.Marks[index] = to);
		}
		RectI Field(string label)
		{
			var row = nextRow(24);
			c.TextMid(row, label, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
			return RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y);
		}
		void Place(string label, string key, double now, Func<double, MapMark> with) => LevelField(c, key, Field(label), GoNumber.FormatCoordinate(now), "", text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= 0 && number < LevelDocument.MemberSize ? () => Change(key, with(number)) : null);
		LevelField(c, "mark.name", Field("Name"), mark.Name, "", text => () => Change("mark.name", mark with { Name = text }));
		var levels = level.Members.Select(member => member.File()).ToList();
		var at = levels.FindIndex(name => name.Equals(mark.Level, StringComparison.OrdinalIgnoreCase));
		var place = Field("Level");
		DropdownButton(c, "settings.mark.level", place, mark.Level, levels, at, chosen => Change("mark.level", mark with { Level = levels[chosen] }));
		if (at < 0)
			c.Stroke(place, 1, c.Th.Error);
		Place("X", "mark.x", mark.X, number => mark with { X = number });
		Place("Y", "mark.y", mark.Y, number => mark with { Y = number });
		LevelField(c, "mark.icon", Field("Icon"), mark.Icon, "usual pin", text => () => Change("mark.icon", mark with { Icon = text.Trim() }));
	}

	/// <summary>Draws the marks over the map; they can be dragged to another place.</summary>
	private void DrawMapMarks(UiContext c, LevelDocument level, GMap map, PointI origin)
	{
		for (var index = 0; index < map.Marks.Count; index++)
		{
			var mark = map.Marks[index];
			if (level.Members.Find(cell => cell.Level is not null && cell.File().Equals(mark.Level, StringComparison.OrdinalIgnoreCase)) is not { } member)
				continue;
			var size = c.Dp(MarkIcon);
			var point = origin + new PointI((int)((member.X * LevelDocument.MemberSize + mark.X) * 16 * level.Scale), (int)((member.Y * LevelDocument.MemberSize + mark.Y) * 16 * level.Scale));
			var place = RectI.From(point.X - size / 2, point.Y - size / 2, point.X + size / 2, point.Y + size / 2);
			var chosen = _settingsOwner == (SettingsOwner.Mark, index);
			var color = chosen ? c.Th.Accent : Warning;
			c.MarkRect("mapMark:" + index.ToString(CultureInfo.InvariantCulture), place);
			if ((mark.Icon == "" ? null : Assets.Image("images/" + mark.Icon) ?? Assets.Image(mark.Icon)) is { } picture)
				c.DrawImage(picture, place, true);
			else if (Icon("map-pin", color) is { } pin)
				c.DrawImage(pin, place, true);
			if (chosen)
				c.Stroke(place.Inset(-c.Dp(2)), 1, color);
			c.TextMid(RectI.From(place.Max.X + c.Dp(4), place.Min.Y, place.Max.X + c.Dp(240), place.Max.Y), mark.Name, c.Metrics.BodySize, color, TextAlign.Start);
			var click = Area("mapMark:" + index.ToString(CultureInfo.InvariantCulture)).Update(c.Frame, place, PointerCursor.Pointer);
			if (click.Started)
				(_settingsOwner, _settingsEdited) = ((SettingsOwner.Mark, index), "");
			if (click.Dragging)
				DragMapMark(level, index, place.Min + click.Position - origin);
		}
	}

	private void DragMapMark(LevelDocument level, int index, PointI to)
	{
		double Snap(int pixels) => Math.Round(pixels / (16 * level.Scale) * 2) / 2;
		var (x, y) = (Snap(to.X), Snap(to.Y));
		var (column, row) = ((int)(x / LevelDocument.MemberSize), (int)(y / LevelDocument.MemberSize));
		if (x < 0 || y < 0 || level.Members.Find(cell => cell.Level is not null && cell.X == column && cell.Y == row) is not { } member)
			return;
		var mark = level.GMap!.Marks[index];
		var moved = mark with { Level = member.File(), X = x - column * LevelDocument.MemberSize, Y = y - row * LevelDocument.MemberSize };
		if (moved != mark)
			ChangeSettings(level, "mark.drag", () => level.GMap!.Marks[index] = moved);
	}
}

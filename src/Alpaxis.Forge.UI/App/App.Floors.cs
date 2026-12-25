using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Formats;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MostFloors = 99;

	private static string FloorName(int floor) => floor switch { 0 => "Ground floor", < 0 => "Basement " + (-floor).ToString(CultureInfo.InvariantCulture), _ => "Floor " + floor.ToString(CultureInfo.InvariantCulture) };

	/// <summary>Shows another floor of a map.</summary>
	/// <param name="level">The map.</param>
	/// <param name="floor">The number of the floor.</param>
	public void ShowMapFloor(LevelDocument level, int floor)
	{
		ResetLevelSelection();
		if (level.ShowFloor(floor))
			LeaveFloor(FloorName(floor));
	}

	private void LeaveFloor(string status)
	{
		McpClearSelection();
		(_settingsOwner, _settingsEdited, _status) = ((SettingsOwner.Map, 0), "", status);
		Host.RequestFrame();
	}

	/// <summary>Draws the size of a level that is not part of a map.</summary>
	private void DrawLevelSize(UiContext c, LevelDocument level, Func<int, RectI> nextRow)
	{
		var row = nextRow(24);
		c.TextMid(row, "Size", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		c.TextMid(RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), string.Create(CultureInfo.InvariantCulture, $"{level.Level.Width} x {level.Level.Height} tiles"), c.Metrics.BodySize, c.Th.TextDim, TextAlign.Start);
		DrawButtons(c, RectI.From(row.Max.X - c.Dp(78), row.Min.Y, row.Max.X, row.Max.Y), ("settings.resize", "Change...", "Make the level larger or smaller on the right and at the bottom", () => AskLevelSize(level)));
	}

	private void AskLevelSize(LevelDocument level) => AskText("Level size in tiles", "Change", [("Width", level.Level.Width.ToString(CultureInfo.InvariantCulture)), ("Height", level.Level.Height.ToString(CultureInfo.InvariantCulture))], texts =>
	{
		var sizes = texts.Select(text => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= Level.LargestSize ? number : 0).ToList();
		if (sizes.Contains(0))
			return string.Create(CultureInfo.InvariantCulture, $"Give numbers from 1 to {Level.LargestSize}.");
		if ((sizes[0], sizes[1]) == (level.Level.Width, level.Level.Height))
			return "";
		ResetLevelSelection();
		McpClearSelection();
		level.Snapshot();
		var gone = level.Resize(sizes[0], sizes[1]);
		_status = string.Create(CultureInfo.InvariantCulture, $"The level is {sizes[0]} x {sizes[1]} tiles") + (gone == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"; {gone} object{(gone == 1 ? "" : "s")} outside of it {(gone == 1 ? "is" : "are")} gone, undo brings them back"));
		return "";
	});

	/// <summary>Draws the floors of a map: which one is shown, and the levels of one above or below the ground.</summary>
	private void DrawFloorRows(UiContext c, LevelDocument level, GMap map, Func<int, RectI> nextRow)
	{
		var floors = level.Floors();
		var row = nextRow(24);
		c.TextMid(row, "Floor", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		DropdownButton(c, "settings.floor", RectI.From(row.Min.X + c.Dp(70), row.Min.Y, row.Max.X, row.Max.Y), FloorName(level.Floor), [.. floors.Select(FloorName)], floors.IndexOf(level.Floor), at => ShowMapFloor(level, floors[at]));
		void Add(int floor)
		{
			ResetLevelSelection();
			if (Math.Abs(floor) <= MostFloors && level.AddFloor(floor))
				LeaveFloor(FloorName(floor) + ": click a place of the plan to put a level there");
		}
		DrawButtons(c, nextRow(24), ("settings.floorAbove", "Add Floor", "A new floor above the highest one", () => Add(floors[^1] + 1)), ("settings.floorBelow", "Add Basement", "A new floor below the lowest one", () => Add(floors[0] - 1)));
		if (level.Floor == 0)
			return;
		DrawButtons(c, nextRow(24), ("settings.deleteFloor", "Delete " + FloorName(level.Floor), "", () => AskConfirm("Take " + FloorName(level.Floor) + " out of the map? The files of its levels stay. This cannot be undone.", false, () =>
		{
			ResetLevelSelection();
			var name = FloorName(level.Floor);
			if (level.RemoveFloor(level.Floor))
				LeaveFloor(name + " is taken out of the map");
		})));
		DrawFloorPlan(c, level, map, nextRow);
	}

	private void DrawFloorPlan(UiContext c, LevelDocument level, GMap map, Func<int, RectI> nextRow)
	{
		var wide = nextRow(0);
		var cell = Math.Clamp(wide.Dx / Math.Max(1, map.Width), c.Dp(4), c.Dp(28));
		var plan = nextRow((int)Math.Ceiling(cell * map.Height / (double)c.Dp(100) * 100));
		var ground = map.Grid();
		for (var line = 0; line < map.Height; line++)
		{
			for (var column = 0; column < map.Width; column++)
			{
				var place = RectI.From(plan.Min.X + column * cell, plan.Min.Y + line * cell, plan.Min.X + (column + 1) * cell - 1, plan.Min.Y + (line + 1) * cell - 1);
				var key = string.Create(CultureInfo.InvariantCulture, $"floor.cell:{column},{line}");
				var member = level.Members.Find(item => item.X == column && item.Y == line);
				c.MarkRect(key, place);
				var (at, to) = (column, line);
				var click = Area(key).Update(c.Frame, place, PointerCursor.Pointer);
				var under = line < ground.Count && column < ground[line].Count && ground[line][column] != "";
				c.Fill(place, member is not null ? c.Th.Accent : under ? c.Th.SelectionBg : c.Th.InputBg);
				c.Stroke(place, 1, click.Hover ? c.Th.BorderHover : c.Th.Border);
				if (click.Hover)
					_status = member is null ? "Click: new level on " + FloorName(level.Floor) : member.File() + " - click: show it, right click: take it off the floor";
				if (click.Clicked && member is null && level.AddToFloor(at, to) is { } name)
					LeaveFloor("Added " + name);
				else if (click.Clicked && member is not null)
					CenterMember(level, member);
				else if (click.RightClick && member is not null)
					AskConfirm("Take " + member.File() + " off " + FloorName(level.Floor) + "? Its file stays. This cannot be undone.", false, () =>
					{
						ResetLevelSelection();
						if (level.RemoveFromFloor(at, to))
							LeaveFloor(member.File() + " is off the floor");
					});
			}
		}
	}

	private void CenterMember(LevelDocument level, GMapCell member)
	{
		int Middle(int cell, int view) => view / 2 - (int)((cell + 0.5) * LevelDocument.MemberSize * Level.TileWidth * level.Scale);
		(level.PanX, level.PanY) = (Middle(member.X, CanvasRect.Dx), Middle(member.Y, CanvasRect.Dy));
		Host.RequestFrame();
	}

	/// <summary>Draws the buttons that go up and down between the floors of a map.</summary>
	private void DrawFloorButtons(UiContext c, LevelDocument level, int x, int y, int size)
	{
		var floors = level.Floors();
		if (floors.Count < 2)
			return;
		var at = floors.IndexOf(level.Floor);
		foreach (var (id, icon, tip, to) in new[] { ("floorUp", "chevron-up", "Next floor up", at + 1), ("floorDown", "chevron-down", "Next floor down", at - 1) })
		{
			var place = RectI.From(x, y, x + size, y + size);
			c.MarkRect("canvas." + id, place);
			var there = to >= 0 && to < floors.Count;
			if (c.Button(Bs("canvas." + id), place, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted(icon, 32, IconWhite), IconSize = 16, Tooltip = there ? tip + ": " + FloorName(floors[to]) : "", Disabled = !there }) && there)
				ShowMapFloor(level, floors[to]);
			x += size + 4;
		}
		var name = FloorName(level.Floor);
		var label = RectI.From(x, y, x + c.Measure(name, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X + c.Dp(16), y + size);
		c.MarkRect("canvas.floor", label);
		c.Fill(label, c.Th.PanelDark.WithAlpha(0xcc));
		c.TextMid(label, name, c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
	}
}

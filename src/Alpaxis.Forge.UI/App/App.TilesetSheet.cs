using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static readonly double[] SheetZooms = [0.5, 1, 1.5, 2, 3, 4, 6];
	private static readonly (TilesetTool Tool, string Icon, string Tip)[] SheetTools =
	[
		(TilesetTool.Brush, "pencil", "Brush - paint tile by tile"), (TilesetTool.Rectangle, "object-group", "Rectangle"), (TilesetTool.Fill, "fill", "Fill - all tiles of the same type that touch"),
		(TilesetTool.Pipette, "eye-dropper", "Pipette - take the type of a tile (right click)"), (TilesetTool.Outside, "map-pin", "Outside Tile - what is shown where there is no level"),
	];

	private readonly SliderState _strengthSlider = new();

	/// <summary>The tileset of the active tab, or null.</summary>
	public TilesetTab? ActiveTileset() => Active >= 0 && Active < Docs.Count ? Docs[Active].Tileset : null;

	private void DrawTileset(UiContext c, RectI r, TilesetTab tab)
	{
		var bar = c.Dp(52);
		var tabs = c.Dp(32);
		DrawMainToolbar(c, RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + bar));
		DrawDocTabs(c, RectI.From(r.Min.X, r.Min.Y + bar, r.Max.X, r.Min.Y + bar + tabs));
		var area = RectI.From(r.Min.X, r.Min.Y + bar + tabs, r.Max.X, r.Max.Y);
		var panel = RectI.From(Math.Max(area.Min.X, area.Max.X - c.Dp(290)), area.Min.Y, area.Max.X, area.Max.Y);
		var tools = RectI.From(area.Min.X, area.Min.Y, panel.Min.X, area.Min.Y + c.Dp(42));
		var status = RectI.From(area.Min.X, area.Max.Y - c.Dp(24), panel.Min.X, area.Max.Y);
		DrawSheet(c, RectI.From(area.Min.X, tools.Max.Y, panel.Min.X, status.Min.Y), tab);
		DrawSheetTools(c, tools, tab);
		c.Fill(status, c.Th.PanelHeader);
		OneLine(c, RectI.From(status.Min.X + c.Dp(8), status.Min.Y, status.Max.X - c.Dp(8), status.Max.Y), SheetStatus(tab), c.Metrics.SmallSize, c.Th.Text);
		DrawTilesetSide(c, panel, tab);
	}

	private static string SheetStatus(TilesetTab tab)
	{
		if (tab.Part == TilesetPart.Moving && tab.Over is null)
			return "Drag over the tiles of the first step. Then drag the second step to its place.";
		if (tab.AsksLeft)
			return "Now click the upper left tile of what is left of it.";
		if (tab.Part == TilesetPart.Breaking && tab.Over is null)
			return "Drag over a thing that can break, then click what is left of it.";
		if (tab.Over is not { } tile)
			return tab.Rules.Image;
		var name = tab.Rules.TypeName(tile);
		return string.Create(CultureInfo.InvariantCulture, $"{tile.X},{tile.Y}   tile {TilesetRules.FileNumber(tile)}   {tab.Rules.TypeAt(tile)} {name}{(tab.Rules.Outside == tile ? "   shown outside levels" : "")}");
	}

	private void DrawSheetTools(UiContext c, RectI r, TilesetTab tab)
	{
		c.Fill(r, c.Th.PanelHeader);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), c.Th.Border);
		var size = c.Dp(28);
		var x = r.Min.X + c.Dp(8);
		var y = r.Min.Y + (r.Dy - size) / 2;
		bool Tool(string id, string icon, string tip, bool active, bool disabled = false)
		{
			var place = RectI.From(x, y, x + size, y + size);
			c.MarkRect("sheet." + id, place);
			x = place.Max.X + c.Dp(4);
			return c.Button(Bs("sheet." + id), place, "", new ButtonOptions { Kind = ButtonKind.Toolbar, Icon = Assets.IconTinted(icon, 32, IconWhite), IconSize = 14, Active = active, Tooltip = tip, Disabled = disabled });
		}
		foreach (var (tool, icon, tip) in SheetTools)
			if (Tool(tool.ToString(), icon, tip, tab.Part == TilesetPart.Types && tab.Tool == tool, tab.Part != TilesetPart.Types))
				tab.Tool = tool;
		x += c.Dp(8);
		if (Tool("undo", "undo", "Undo (Ctrl+Z)", false))
			UndoTileset(tab, true);
		if (Tool("redo", "redo", "Redo (Ctrl+Y)", false))
			UndoTileset(tab, false);
		if (Tool("grid", "grid", "Grid", tab.Grid))
			tab.Grid = !tab.Grid;
		if (Tool("smaller", "search-minus", "Smaller (Ctrl+Wheel)", false))
			ZoomSheet(tab, -1, default);
		if (Tool("larger", "search-plus", "Larger (Ctrl+Wheel)", false))
			ZoomSheet(tab, 1, default);
		x += c.Dp(8);
		if (r.Max.X - x < c.Dp(150))
			return;
		c.TextMid(RectI.From(x, r.Min.Y, x + c.Dp(46), r.Max.Y), "Colors", c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
		var slider = RectI.From(x + c.Dp(50), r.Min.Y + (r.Dy - c.Dp(8)) / 2, x + c.Dp(140), r.Min.Y + (r.Dy + c.Dp(8)) / 2);
		c.MarkRect("sheet.strength", slider);
		tab.Strength = c.Slider(_strengthSlider, slider, tab.Strength, 0, 1);
	}

	private static void ZoomSheet(TilesetTab tab, int steps, PointI at)
	{
		var before = SheetCell(tab);
		var nearest = Array.FindIndex(SheetZooms, zoom => zoom >= tab.Zoom);
		tab.Zoom = SheetZooms[Clamp(nearest + Math.Sign(steps), 0, SheetZooms.Length - 1)];
		var after = SheetCell(tab);
		(tab.ScrollX, tab.ScrollY) = ((tab.ScrollX + at.X) * after / before - at.X, (tab.ScrollY + at.Y) * after / before - at.Y);
	}

	private static int SheetCell(TilesetTab tab) => Math.Max(4, (int)(16 * tab.Zoom));

	private void DrawSheet(UiContext c, RectI r, TilesetTab tab)
	{
		c.Fill(r, c.Th.InputBg);
		var view = RectI.From(r.Min.X, r.Min.Y, r.Max.X - c.BarWidth, r.Max.Y - c.BarWidth);
		c.MarkRect("sheet.view", view);
		var info = Area("sheet.view").Update(c.Frame, view, PointerCursor.Crosshair);
		if (info.ScrollSteps != 0 && info.Ctrl)
			ZoomSheet(tab, -info.ScrollSteps, info.ScrollAt);
		else if (info.Shift)
			tab.ScrollX += info.Scroll.X + info.Scroll.Y;
		else
			(tab.ScrollX, tab.ScrollY) = (tab.ScrollX + info.Scroll.X, tab.ScrollY + info.Scroll.Y);
		if (info.Panning)
			(tab.ScrollX, tab.ScrollY) = (tab.ScrollX - info.DragDelta.X, tab.ScrollY - info.DragDelta.Y);
		var cell = SheetCell(tab);
		var (width, height) = (TilesetRules.Columns * cell, TilesetRules.Rows * cell);
		(tab.ScrollX, tab.ScrollY) = (Clamp(tab.ScrollX, 0, Math.Max(0, width - view.Dx)), Clamp(tab.ScrollY, 0, Math.Max(0, height - view.Dy)));
		PointI Tile(PointI local) => new((local.X + tab.ScrollX) / cell, (local.Y + tab.ScrollY) / cell);
		tab.Over = (info.Hover || info.Dragging) && Tile(info.Position) is var over && TilesetRules.Has(over) ? over : null;
		var origin = new PointI(view.Min.X - tab.ScrollX, view.Min.Y - tab.ScrollY);
		SheetInput(tab, info, Tile(info.Origin), Tile(info.Position));
		RectI Place(RectI tiles) => RectI.From(origin.X + tiles.Min.X * cell, origin.Y + tiles.Min.Y * cell, origin.X + tiles.Max.X * cell, origin.Y + tiles.Max.Y * cell);
		var picture = Assets.TilesetPicture(tab.Rules.Image);
		c.WithClip(view, () =>
		{
			var sheet = RectI.From(origin.X, origin.Y, origin.X + width, origin.Y + height);
			c.Fill(sheet, new Rgba(0x20, 0x20, 0x20));
			if (picture is not null)
				c.DrawImage(picture, RectI.From(origin.X, origin.Y, origin.X + picture.Width * cell / 16, origin.Y + picture.Height * cell / 16), true);
			c.DrawImage(SheetColors(tab), sheet, true);
			if (tab.Grid && cell >= 8)
				DrawSheetGrid(c, view, origin, cell);
			void Mark(RectI tiles, Rgba color, int line = 2)
			{
				c.Stroke(Place(tiles), line, color);
				c.Stroke(Place(tiles).Inset(line), 1, new Rgba(0, 0, 0, 160));
			}
			if (tab.Part == TilesetPart.Types)
				Mark(One(tab.Rules.Outside), new Rgba(255, 255, 255, 200));
			DrawSheetSteps(c, tab, Mark, Place);
			if (tab.From is { } from && tab.Over is { } to && (tab.Part != TilesetPart.Types || tab.Tool == TilesetTool.Rectangle) && tab.Step == 0)
				Mark(Around(from, to), new Rgba(255, 255, 255));
			else if (tab.Over is { } tile)
				c.Stroke(Place(One(tile)), 1, new Rgba(255, 255, 255, 180));
		});
		if (picture is null)
			c.TextMid(view, tab.Rules.Image == "" ? "No picture is chosen" : tab.Rules.Image + " was not found", c.Metrics.BodySize, c.Th.Error, TextAlign.Center);
		tab.ScrollY = c.Scrollbar(Bs("sheet.vertical"), RectI.From(view.Max.X, r.Min.Y, r.Max.X, view.Max.Y), tab.ScrollY, height, view.Dy);
		tab.ScrollX = c.ScrollbarH(Bs("sheet.horizontal"), RectI.From(r.Min.X, view.Max.Y, view.Max.X, r.Max.Y), tab.ScrollX, width, view.Dx);
	}

	private static void DrawSheetGrid(UiContext c, RectI view, PointI origin, int cell)
	{
		var lines = new List<RectI>();
		for (var column = 0; column <= TilesetRules.Columns; column++)
			if (origin.X + column * cell is var x && x >= view.Min.X && x < view.Max.X)
				lines.Add(RectI.From(x, Math.Max(view.Min.Y, origin.Y), x + 1, Math.Min(view.Max.Y, origin.Y + TilesetRules.Rows * cell)));
		for (var row = 0; row <= TilesetRules.Rows; row++)
			if (origin.Y + row * cell is var y && y >= view.Min.Y && y < view.Max.Y)
				lines.Add(RectI.From(Math.Max(view.Min.X, origin.X), y, Math.Min(view.Max.X, origin.X + TilesetRules.Columns * cell), y + 1));
		c.Painter.FillAll(lines.ToArray(), new Rgba(0, 0, 0, 70));
	}

	/// <summary>Outlines the moving tiles and the things that break.</summary>
	private static void DrawSheetSteps(UiContext c, TilesetTab tab, Action<RectI, Rgba, int> mark, Func<RectI, RectI> place)
	{
		var (first, later, left) = (new Rgba(0x4a, 0xd0, 0xff), new Rgba(0x4a, 0xd0, 0xff, 130), new Rgba(0xff, 0xb0, 0x40));
		if (tab.Part == TilesetPart.Moving)
			for (var index = 0; index < tab.Rules.Animations.Count; index++)
			{
				var animation = tab.Rules.Animations[index];
				if (index != tab.Animation)
				{
					mark(animation.Area, later, 1);
					continue;
				}
				for (var step = animation.Steps - 1; step >= 0; step--)
				{
					mark(animation.At(step), step == 0 ? first : later, 2);
					var corner = place(animation.At(step));
					foreach (var (shift, color) in new[] { (1, new Rgba(0, 0, 0)), (0, new Rgba(255, 255, 255)) })
						c.TextMid(RectI.From(corner.Min.X + 4 + shift, corner.Min.Y + 2 + shift, corner.Min.X + 40 + shift, corner.Min.Y + 20 + shift), (step + 1).ToString(CultureInfo.InvariantCulture), c.Metrics.SmallSize, color, TextAlign.Start);
				}
			}
		if (tab.Part == TilesetPart.Breaking)
			for (var index = 0; index < tab.Rules.Things.Count; index++)
			{
				var thing = tab.Rules.Things[index];
				mark(thing.Area, index == tab.Thing ? first : later, index == tab.Thing ? 2 : 1);
				if (index == tab.Thing && !tab.AsksLeft)
					mark(LeftOf(thing), left, 2);
			}
	}

	private static RectI LeftOf(BreakableThing thing) => thing.Area.Add(new PointI(thing.Left.X - thing.Area.Min.X, thing.Left.Y - thing.Area.Min.Y));

	private static RectI One(PointI tile) => RectI.From(tile.X, tile.Y, tile.X + 1, tile.Y + 1);

	private static RectI Around(PointI a, PointI b) => RectI.From(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);

	/// <summary>The color a type is shown with.</summary>
	private static Rgba TypeColor(TilesetRules rules, string name)
	{
		var own = rules.OwnType(name);
		if (own?.Color is { } color)
			return color;
		var number = own?.Like ?? Math.Max(0, TilesetRules.BuiltInNumber(name));
		var shade = number switch { 9 => 0xff9a60u, 10 => 0x8080c0u, _ => PlayTileColors.GetValueOrDefault(number, 0xa0a0a0u) };
		return new Rgba((byte)(shade >> 16), (byte)(shade >> 8), (byte)shade);
	}

	/// <summary>The colors of all types over the sheet, a pixel for each tile.</summary>
	private static PixelImage SheetColors(TilesetTab tab)
	{
		if (tab.Colors is { } made && made.Revision == tab.Revision && made.Strength.Equals(tab.Strength))
			return made.Picture;
		var picture = new PixelImage(TilesetRules.Columns, TilesetRules.Rows, new byte[TilesetRules.Columns * TilesetRules.Rows * 4], true);
		var alpha = (byte)Math.Round(tab.Strength * 255);
		var colors = new Dictionary<string, Rgba>();
		for (var y = 0; y < TilesetRules.Rows; y++)
			for (var x = 0; x < TilesetRules.Columns; x++)
			{
				var name = tab.Rules.TypeName(new PointI(x, y));
				if (name == TilesetRules.BuiltIn[0])
					continue;
				if (!colors.TryGetValue(name, out var color))
					colors[name] = color = PixelImage.Premultiply(TypeColor(tab.Rules, name) with { A = alpha });
				picture.Set(x, y, color);
			}
		tab.Colors = (tab.Revision, tab.Strength, picture);
		return picture;
	}

	private void SheetInput(TilesetTab tab, ClickInfo info, PointI from, PointI at)
	{
		at = new PointI(Clamp(at.X, 0, TilesetRules.Columns - 1), Clamp(at.Y, 0, TilesetRules.Rows - 1));
		if (info.RightClick && tab.Part == TilesetPart.Types)
			tab.Type = tab.Rules.TypeName(at);
		if (info.Started && TilesetRules.Has(from))
		{
			tab.From = from;
			SheetStart(tab, from);
		}
		if (tab.From is not { } start)
			return;
		if (info.Dragging || info.Released)
			SheetDrag(tab, start, at);
		if (!info.Released)
			return;
		var held = tab.Step;
		(tab.From, tab.Step) = (null, 0);
		if (tab.Part == TilesetPart.Types && tab.Tool == TilesetTool.Rectangle)
			ChangeTileset(tab, rules => rules.Paint(Around(start, at), tab.Type));
		else if (tab.Part == TilesetPart.Moving && held == 0)
			AddMovingTiles(tab, Around(start, at));
		else if (tab.Part == TilesetPart.Breaking)
			AddBreakable(tab, Around(start, at));
	}

	private void SheetStart(TilesetTab tab, PointI tile)
	{
		tab.Begin();
		switch (tab.Part)
		{
			case TilesetPart.Moving:
				if (tab.Animation >= 0 && tab.Rules.Animations[tab.Animation] is var chosen && Enumerable.Range(1, chosen.Steps - 1).FirstOrDefault(step => tile.In(chosen.At(step))) is > 0 and var held)
					tab.Step = held;
				else if (tab.Rules.Animations.FindIndex(animation => tile.In(animation.Area)) is >= 0 and var other)
					(tab.Animation, tab.From) = (other, null);
				return;
			case TilesetPart.Breaking when tab.AsksLeft:
				ChangeThing(tab, "", thing => TilesetRules.Has(LeftOf(thing with { Left = tile })) ? thing with { Left = tile } : thing);
				(tab.AsksLeft, tab.From) = (false, null);
				return;
			case TilesetPart.Breaking:
				if (tab.Rules.Things.FindIndex(thing => tile.In(thing.Area)) is >= 0 and var known)
					(tab.Thing, tab.From) = (known, null);
				return;
		}
		switch (tab.Tool)
		{
			case TilesetTool.Brush:
				ChangeTileset(tab, rules => rules.Paint(One(tile), tab.Type));
				break;
			case TilesetTool.Fill:
				ChangeTileset(tab, rules => FillSheet(rules, tile, tab.Type));
				break;
			case TilesetTool.Pipette:
				(tab.Type, tab.Tool) = (tab.Rules.TypeName(tile), TilesetTool.Brush);
				tab.From = null;
				break;
			case TilesetTool.Outside:
				ChangeTileset(tab, rules =>
				{
					var before = rules.Outside;
					rules.Outside = tile;
					return before != tile;
				});
				break;
		}
	}

	private void SheetDrag(TilesetTab tab, PointI start, PointI at)
	{
		if (tab.Part == TilesetPart.Moving && tab.Step > 0 && tab.Animation >= 0)
		{
			var animation = tab.Rules.Animations[tab.Animation];
			var moved = animation with { Step = new PointI(animation.Step.X + Rounded(at.X - start.X, tab.Step), animation.Step.Y + Rounded(at.Y - start.Y, tab.Step)) };
			if (moved == animation || !moved.Fits)
				return;
			tab.From = new PointI(start.X + (moved.Step.X - animation.Step.X) * tab.Step, start.Y + (moved.Step.Y - animation.Step.Y) * tab.Step);
			ChangeTileset(tab, rules =>
			{
				rules.Animations[tab.Animation] = moved;
				return true;
			});
		}
		else if (tab.Part == TilesetPart.Types && tab.Tool == TilesetTool.Brush)
		{
			var (steps, type) = (Math.Max(Math.Abs(at.X - start.X), Math.Abs(at.Y - start.Y)), tab.Type);
			ChangeTileset(tab, rules => Enumerable.Range(0, steps + 1).Count(step => rules.Paint(One(new PointI(start.X + Rounded((at.X - start.X) * step, Math.Max(1, steps)), start.Y + Rounded((at.Y - start.Y) * step, Math.Max(1, steps)))), type)) > 0);
			tab.From = at;
		}
	}

	private static int Rounded(int value, int by) => (int)Math.Round(value / (double)by, MidpointRounding.AwayFromZero);

	/// <summary>Gives all tiles of the same type that touch each other another one.</summary>
	private static bool FillSheet(TilesetRules rules, PointI from, string type)
	{
		var before = rules.TypeName(from);
		if (before == type)
			return false;
		var open = new Stack<PointI>([from]);
		while (open.TryPop(out var tile))
		{
			if (!TilesetRules.Has(tile) || rules.TypeName(tile) != before)
				continue;
			rules.Paint(One(tile), type);
			foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
				open.Push(new PointI(tile.X + x, tile.Y + y));
		}
		return true;
	}
}

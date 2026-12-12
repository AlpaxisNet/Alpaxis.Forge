using System;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

/// <summary>The values of the map generator dialog.</summary>
public sealed class GmapGenTool
{
	/// <summary>The width in levels.</summary>
	public string W { get; set; } = "2";

	/// <summary>The height in levels.</summary>
	public string H { get; set; } = "2";

	/// <summary>The x position of the centre level.</summary>
	public string CX { get; set; } = "1";

	/// <summary>The y position of the centre level.</summary>
	public string CY { get; set; } = "1";

	/// <summary>The terrain seed.</summary>
	public string Seed { get; set; } = "1";

	/// <summary>The prefix of the level names.</summary>
	public string Name { get; set; } = "";

	/// <summary>The tileset.</summary>
	public string Tileset { get; set; } = "picso.png";

	/// <summary>The height of the terrain over the map.</summary>
	public string Height { get; set; } = "4";

	/// <summary>The roughness of the terrain over the map.</summary>
	public string Chaos { get; set; } = "0.6";

	/// <summary>The height of the terrain over a level.</summary>
	public string LevH { get; set; } = "0";

	/// <summary>The roughness of the terrain over a level.</summary>
	public string LevChaos { get; set; } = "0.6";

	/// <summary>Whether links join the levels.</summary>
	public bool Links { get; set; }

	/// <summary>Whether the map has terrain.</summary>
	public bool Terrain { get; set; }

	/// <summary>Whether level names are numbered rather than lettered.</summary>
	public bool Numbered { get; set; } = true;

	/// <summary>The text of the template level.</summary>
	public string Template { get; set; } = "";

	/// <summary>The file name of the template level.</summary>
	public string TemplateName { get; set; } = "";

	/// <summary>What the last generation said.</summary>
	public string Status { get; set; } = "";

	/// <summary>Whether the generated map is opened in the editor.</summary>
	public bool OpenAfter { get; set; }

	/// <summary>Whether the last generation failed.</summary>
	public bool Failed { get; set; }

	/// <summary>How far the dialog was dragged from the centre.</summary>
	public PointI Offset { get; set; }

	/// <summary>Where in the dialog the drag started.</summary>
	public PointI Grab { get; set; }
}

public sealed partial class ForgeEditor
{
	/// <summary>The values of the map generator.</summary>
	public GmapGenTool GmapGen { get; } = new();

	/// <summary>Lets the user choose the template level of the map generator.</summary>
	partial void ChooseGmapTemplate();

	/// <summary>Generates the map from the values of the dialog.</summary>
	partial void GenerateGmap(GmapGenTool generator);

	private void DrawGmapDialog(UiContext c, RectI window)
	{
		var g = GmapGen;
		var h = 366;
		if (g.Terrain)
			h += 106;
		var r = Centered(window, 420, h).Add(g.Offset);
		c.MarkRect("gmap.dialog", r);
		c.Fill(r, new Rgba(0x25, 0x25, 0x25));
		c.Stroke(r, 1, new Rgba(0x3a, 0x3a, 0x3a));
		var title = RectI.From(r.Min.X + 1, r.Min.Y + 1, r.Max.X - 1, r.Min.Y + 35);
		c.MarkRect("gmap.title", title);
		c.Fill(title, new Rgba(0x2a, 0x2a, 0x2a));
		c.Fill(RectI.From(title.Min.X, title.Max.Y - 1, title.Max.X, title.Max.Y), new Rgba(0x11, 0x11, 0x11));
		if (Assets.Image("icons/gmapgen.png") is { } icon)
			c.DrawImage(icon, RectI.From(title.Min.X + 15, title.Min.Y + 8, title.Min.X + 31, title.Min.Y + 24), true);
		c.TextMid(RectI.From(title.Min.X + 39, title.Min.Y, title.Max.X - 50, title.Max.Y), "Gmap Generator", 13, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Start);
		var drag = Area("gmTitle").Update(c.Frame, title, PointerCursor.Move);
		var at = drag.Position + title.Min;
		if (drag.Started)
		{
			g.Grab = at - g.Offset;
		}
		else if (drag.Dragging)
		{
			g.Offset = at - g.Grab;
			c.Invalidate();
		}
		var closeBox = RectI.From(title.Max.X - 40, title.Min.Y + 6, title.Max.X - 12, title.Min.Y + 27);
		if (Area("gmX").Update(c.Frame, closeBox, PointerCursor.Pointer).Clicked)
		{
			ShowGmap = false;
		}
		else
		{
			c.Fill(closeBox, new Rgba(0x3a, 0x3a, 0x3a));
			c.DrawIcon(Icon("times", new Rgba(0xdd, 0xdd, 0xdd)), RectI.From(title.Max.X - 35, title.Min.Y + 10, title.Max.X - 23, title.Min.Y + 22));
		}
		var bx = r.Min.X + 15;
		var by = r.Min.Y + 49;
		var dim = new Rgba(0xaa, 0xaa, 0xaa);
		var field = new Rgba(0x1a, 0x1a, 0x1a);
		var line = new Rgba(0x3a, 0x3a, 0x3a);
		var blue = new Rgba(0x00, 0x75, 0xff);
		void Label(int x, int y, string text) => c.Text(RectI.From(x, y, x + 200, y + 18), text, 12, dim, TextAlign.Start);
		string InputBox(string id, RectI rect, string value, string hint)
		{
			c.MarkRect(id, rect);
			c.Fill(rect, field);
			c.Stroke(rect, 1, line);
			return c.Input(Input(id), RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 1, rect.Max.Y - 1), value, hint).Text;
		}
		bool Check(string id, RectI rect, string text, bool value)
		{
			c.MarkRect(id, rect);
			var top = rect.Min.Y + (rect.Dy - 13) / 2;
			var box = RectI.From(rect.Min.X, top, rect.Min.X + 13, top + 13);
			if (value)
			{
				c.Fill(box, blue);
				c.CheckMark(box, IconWhite);
			}
			else
			{
				c.Fill(box, field);
				c.Stroke(box, 1, new Rgba(0x55, 0x55, 0x55));
			}
			c.TextMid(RectI.From(box.Max.X + 6, rect.Min.Y, rect.Max.X, rect.Max.Y), text, 12, dim, TextAlign.Start);
			return Area(id).Update(c.Frame, rect, PointerCursor.Pointer).Clicked ? !value : value;
		}
		bool Radio(string id, RectI rect, string text, bool value)
		{
			c.MarkRect(id, rect);
			var top = rect.Min.Y + (rect.Dy - 13) / 2;
			var box = RectI.From(rect.Min.X, top, rect.Min.X + 13, top + 13);
			c.FillRounded(box, 7, value ? blue : new Rgba(0x76, 0x76, 0x76));
			c.FillRounded(box.Inset(1), 6, IconWhite);
			if (value)
				c.FillRounded(box.Inset(3), 4, blue);
			c.TextMid(RectI.From(box.Max.X + 6, rect.Min.Y, rect.Max.X, rect.Max.Y), text, 12, dim, TextAlign.Start);
			return Area(id).Update(c.Frame, rect, PointerCursor.Pointer).Clicked || value;
		}
		string NumberField(string id, RectI rect, string value, double step, double low)
		{
			c.MarkRect(id, rect);
			c.Fill(rect, field);
			c.Stroke(rect, 1, line);
			var typed = c.Input(Input(id), RectI.From(rect.Min.X + 1, rect.Min.Y + 1, rect.Max.X - 18, rect.Max.Y - 1), value, "").Text;
			if (typed != value)
				value = typed;
			string Spin(double delta)
			{
				double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number);
				return (Math.Round(Math.Max(low, number + delta) * 1000, MidpointRounding.AwayFromZero) / 1000).ToString("0.###", CultureInfo.InvariantCulture);
			}
			var up = Area(id + "Up").Update(c.Frame, RectI.From(rect.Max.X - 16, rect.Min.Y + 1, rect.Max.X - 1, rect.Min.Y + rect.Dy / 2), PointerCursor.Pointer);
			var down = Area(id + "Down").Update(c.Frame, RectI.From(rect.Max.X - 16, rect.Min.Y + rect.Dy / 2, rect.Max.X - 1, rect.Max.Y - 1), PointerCursor.Pointer);
			c.TextMid(RectI.From(rect.Max.X - 17, rect.Min.Y, rect.Max.X - 2, rect.Min.Y + rect.Dy / 2), "▲", 9, new Rgba(0xcc, 0xcc, 0xcc), TextAlign.Center);
			c.TextMid(RectI.From(rect.Max.X - 17, rect.Min.Y + rect.Dy / 2, rect.Max.X - 2, rect.Max.Y), "▼", 9, new Rgba(0xcc, 0xcc, 0xcc), TextAlign.Center);
			if (up.Clicked)
				value = Spin(step);
			if (down.Clicked)
				value = Spin(-step);
			return value;
		}
		Label(bx, by, "Prefix");
		Label(bx + 264, by, "Tileset");
		g.Name = InputBox("gmPrefix", RectI.From(bx, by + 21, bx + 252, by + 43), g.Name, "mymap");
		g.Tileset = InputBox("gmTileset", RectI.From(bx + 264, by + 21, bx + 264 + 120, by + 43), g.Tileset, "picso.png");
		var row2 = by + 53;
		const int CellW = 88;
		const int Gap = 12;
		var x = bx;
		Label(x, row2, "Width");
		g.W = NumberField("gmW", RectI.From(x, row2 + 21, x + 80, row2 + 43), g.W, 1, 1);
		x = bx + (CellW + Gap);
		Label(x, row2, "Height");
		g.H = NumberField("gmH", RectI.From(x, row2 + 21, x + 80, row2 + 43), g.H, 1, 1);
		x = bx + 2 * (CellW + Gap);
		Label(x, row2, "Center X");
		g.CX = NumberField("gmCX", RectI.From(x, row2 + 21, x + 80, row2 + 43), g.CX, 1, 1);
		x = bx + 3 * (CellW + Gap);
		Label(x, row2, "Center Y");
		g.CY = NumberField("gmCY", RectI.From(x, row2 + 21, x + 80, row2 + 43), g.CY, 1, 1);
		var row3 = row2 + 53;
		g.Links = Check("gmLinks", RectI.From(bx, row3, bx + 160, row3 + 18), "Add level links", g.Links);
		g.Terrain = Check("gmTerrain", RectI.From(bx + 120, row3, bx + 300, row3 + 18), "Terrain", g.Terrain);
		if (g.Terrain)
		{
			string Terrain(int column, int row, string text, string id, string value, double step)
			{
				var fx = bx + column * 132;
				var fy = row3 + 28 + row * 53;
				Label(fx, fy, text);
				return NumberField(id, RectI.From(fx, fy + 21, fx + 90, fy + 43), value, step, -1e12);
			}
			g.Seed = Terrain(0, 0, "Seed", "gmSeed", g.Seed, 1);
			g.Height = Terrain(1, 0, "Map height", "gmHeight", g.Height, 0.1);
			g.Chaos = Terrain(2, 0, "Chaos", "gmChaos", g.Chaos, 0.05);
			g.LevH = Terrain(0, 1, "Level height", "gmLevHeight", g.LevH, 0.1);
			g.LevChaos = Terrain(1, 1, "Level chaos", "gmLevChaos", g.LevChaos, 0.05);
			row3 += 106;
		}
		var row4 = row3 + 28;
		g.Numbered = Radio("gmNumbered", RectI.From(bx, row4, bx + 150, row4 + 18), "Numbered (00-01)", g.Numbered);
		var lettered = Radio("gmLettered", RectI.From(bx + 164, row4, bx + 330, row4 + 18), "Lettered (aa-aa)", !g.Numbered);
		if (lettered)
			g.Numbered = false;
		var row5 = row4 + 28;
		Label(bx, row5, "Template .nw (optional)");
		var templateR = RectI.From(bx, row5 + 21, bx + 242, row5 + 43);
		c.MarkRect("gmTemplate", templateR);
		c.Fill(templateR, field);
		c.Stroke(templateR, 1, line);
		c.TextMid(templateR.Inset(6), g.TemplateName == "" ? "no template" : g.TemplateName, 12, new Rgba(0x66, 0x66, 0x66), TextAlign.Start);
		bool Button(string id, RectI rect, string text)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var fill = info.Hover ? new Rgba(0x4a, 0x4a, 0x4a) : new Rgba(0x3a, 0x3a, 0x3a);
			c.Bevel(rect, fill, fill, info.Pressed && info.Hover);
			c.TextMid(rect, text, 12, new Rgba(0xdd, 0xdd, 0xdd), TextAlign.Center);
			return info.Clicked;
		}
		if (Button("gmBrowse", RectI.From(bx + 248, row5 + 21, bx + 322, row5 + 43), "Browse"))
			ChooseGmapTemplate();
		if (Button("gmClear", RectI.From(bx + 328, row5 + 21, bx + 390, row5 + 43), "Clear"))
		{
			g.Template = "";
			g.TemplateName = "";
		}
		var row6 = row5 + 57;
		g.OpenAfter = Check("gmOpenAfter", RectI.From(bx, row6, bx + 300, row6 + 18), "Open in editor after generating", g.OpenAfter);
		var statusColor = new Rgba(0x66, 0xcc, 0x66);
		if (g.Failed)
			statusColor = new Rgba(0xff, 0x66, 0x66);
		else if (g.Status == "Generating...")
			statusColor = dim;
		c.Text(RectI.From(bx, row6 + 28, r.Max.X - 15, row6 + 46), g.Status, 12, statusColor, TextAlign.Start);
		var footerY = row6 + 61;
		c.Fill(RectI.From(bx, footerY - 10, r.Max.X - 15, footerY - 9), new Rgba(0x2a, 0x2a, 0x2a));
		if (Button("gmGenerate", RectI.From(bx + 237, footerY, bx + 320, footerY + 22), "Generate"))
			GenerateGmap(g);
		if (Button("gmCancel", RectI.From(bx + 328, footerY, bx + 390, footerY + 22), "Close"))
			ShowGmap = false;
	}
}

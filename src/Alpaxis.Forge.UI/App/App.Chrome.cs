using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private static Rgba IconWhite { get; set; } = new(0xff, 0xff, 0xff);

	/// <summary>A button of the title bar.</summary>
	/// <param name="Id">The id.</param>
	/// <param name="Icon">The icon.</param>
	/// <param name="Tip">The hint.</param>
	/// <param name="Size">The icon size.</param>
	/// <param name="Smooth">Whether the icon is drawn with interpolation.</param>
	/// <param name="Act">What it does.</param>
	private sealed record UtilityButton(string Id, PixelImage? Icon, string Tip, int Size, bool Smooth, Action Act);

	private void DrawTitleBar(UiContext c, RectI r)
	{
		c.Fill(r, _theme.TitleBar);
		c.Fill(RectI.From(r.Min.X, r.Max.Y - 1, r.Max.X, r.Max.Y), _theme.TitleBorder);
		var width = c.Dp(_metrics.WinButtonWidth);
		var x = r.Max.X;
		var closeRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var maxRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var minRect = RectI.From(x - width, r.Min.Y, x, r.Max.Y);
		x -= width;
		var titleInk = new Rgba(0x9a, 0x9a, 0x9e);
		var titleHover = new Rgba(0x3a, 0x3a, 0x3e);
		var hoverInk = new Rgba(0xe0, 0xe0, 0xe0);
		var white = new Rgba(0xff, 0xff, 0xff);
		bool Control(string id, RectI rect, Rgba hover, Rgba over, Action<(double X, double Y), Rgba> glyph)
		{
			c.MarkRect(id, rect);
			var info = Area(id).Update(c.Frame, rect, PointerCursor.Pointer);
			var ink = titleInk;
			if (info.Hover)
			{
				c.Fill(rect, hover);
				ink = over;
			}
			glyph((rect.Min.X + (rect.Dx - 12) / 2, rect.Min.Y + (rect.Dy - 12) / 2), ink);
			return info.Clicked;
		}
		void Strokes((double X, double Y) origin, Rgba ink, double lineWidth, params (double X, double Y)[][] lines)
		{
			foreach (var line in lines)
			{
				var points = new (double X, double Y)[line.Length];
				for (var index = 0; index < line.Length; index++)
					points[index] = (line[index].X * 1.2 + origin.X, line[index].Y * 1.2 + origin.Y);
				c.Painter.StrokePolyline(points, lineWidth, c.Map(ink));
			}
		}
		if (Control("winClose", closeRect, new Rgba(0xc4, 0x2b, 0x1c), white, (p, ink) => Strokes(p, ink, 1.44, [(1, 1), (9, 9)], [(9, 1), (1, 9)])))
		{
			if (_view is not null)
				CloseView(_view);
			else if (!HideInstead())
				CloseProgram();
		}
		if (Control("winMax", maxRect, titleHover, hoverInk, (p, ink) => Strokes(p, ink, 1.2, [(0.5, 0.5), (9.5, 0.5), (9.5, 9.5), (0.5, 9.5), (0.5, 0.5), (9.5, 0.5)])))
			ToggleMaximize();
		if (Control("winMin", minRect, titleHover, hoverInk, (p, ink) => Strokes(p, ink, 1.2, [(0, 5), (10, 5)])))
		{
			if (_view is null)
				Host.Minimize();
			else
				_view.Window?.Minimize();
		}
		List<UtilityButton> tools = _view is null ? UtilityButtons() : [];
		if (_view is null)
			tools.Add(new UtilityButton("tbAbout", Icon("circle-question", titleInk), "About Forge", 16, true, ToggleAbout));
		var begin = r.Min.X;
		var lists = _view is null && Compact;
		if (lists)
			tools.Add(new UtilityButton("tbLists", Icon("layer-group", IconWhite), "Lists; right click shows or hides the explorer", 14, true, () => _listsAsked = true));
		for (var index = tools.Count - 1; index >= 0; index--)
		{
			var tool = tools[index];
			var leads = tool.Id == "tbLists";
			var buttonWidth = tool.Id switch
			{
				"tbAbout" => 41,
				_ => 39,
			};
			buttonWidth = c.Dp(buttonWidth);
			var rect = leads ? RectI.From(begin, r.Min.Y, begin + buttonWidth, r.Max.Y - 1) : RectI.From(x - buttonWidth, r.Min.Y, x, r.Max.Y - 1);
			(begin, x) = leads ? (rect.Max.X, x) : (begin, rect.Min.X);
			c.MarkRect("titlebar:" + tool.Id, rect);
			var area = Area("title:" + tool.Id);
			var info = area.Update(c.Frame, rect, PointerCursor.Pointer);
			var icon = tool.Icon;
			if (info.Hover || (tool.Id == "tbTools" && Menu == "tools"))
			{
				c.Fill(rect, titleHover);
				if (info.Hover && !info.Pressed && !info.Clicked && Menu != "tools")
					c.Tooltip(tool.Tip, area.LastPos);
				if (tool.Id == "tbAbout")
					icon = Icon("circle-question", hoverInk);
			}
			c.Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), new Rgba(0x2a, 0x2a, 0x2a));
			var size = tool.Id switch
			{
				"tbTools" => 15,
				"tbAbout" => 16,
				_ => 14,
			};
			var pixels = c.Dp(size);
			var iconRect = RectI.From(0, 0, pixels, pixels).Add(new PointI(rect.Min.X + (rect.Dx - pixels) / 2, rect.Min.Y + (rect.Dy - pixels) / 2));
			if (tool.Smooth)
				c.DrawIconSmooth(icon, iconRect);
			else
				c.DrawIcon(icon, iconRect);
			if (tool.Id == "tbTools")
			{
				_menuTrig.Add(rect);
				_toolsAt = new PointI(rect.Min.X, rect.Max.Y + 1);
			}
			if (tool.Id == "tbLists")
				_listsAt = new PointI(rect.Min.X, rect.Max.Y + 1);
			if (info.Clicked)
				tool.Act();
			else if (leads && info.RightClick)
				ToggleExplorer();
		}
		if (_listsAsked)
			ShowLists(c);
		var title = _shownTitle;
		var titleSize = c.Measure(title, _metrics.TitleSize, _metrics.FontName, 1 << 20, TextAlign.Start);
		const int TitleIcon = 24;
		const int TitleGap = 6;
		var groupWidth = TitleIcon + TitleGap + titleSize.X;
		var start = Math.Max(begin, Math.Min(r.Min.X + (r.Dx - groupWidth) / 2, x - TitleGap - groupWidth));
		var iconY = r.Min.Y + (r.Dy - TitleIcon) / 2;
		c.DrawImage(Assets.Favicon(), RectI.From(start, iconY, start + TitleIcon, iconY + TitleIcon), true);
		var textY = r.Min.Y + (r.Dy - titleSize.Y) / 2 + 1;
		var place = Active >= 0 && Active < Docs.Count ? PlaceOf(Docs[Active]) : "";
		var name = place != "" && title.EndsWith(place, StringComparison.Ordinal) ? title[..^place.Length] : title;
		var text = RectI.From(start + TitleIcon + TitleGap, textY, start + TitleIcon + TitleGap + titleSize.X + 2, textY + titleSize.Y + 2);
		c.MarkRect("titlebar.name", text);
		c.Text(text, name, _metrics.TitleSize, _theme.TitleText, TextAlign.Start);
		if (name != title)
			c.Text(RectI.From(text.Max.X - 2 - c.Measure(place.TrimStart(), _metrics.TitleSize, _metrics.FontName, 1 << 20, TextAlign.Start).X, text.Min.Y, text.Max.X, text.Max.Y), place.TrimStart(), _metrics.TitleSize, titleInk, TextAlign.Start);
		var drag = RectI.From(begin, r.Min.Y, x, r.Max.Y);
		var dragInfo = Area("titleDrag").Update(c.Frame, drag);
		if (dragInfo.Double)
			ToggleMaximize();
		else if (dragInfo.Started)
		{
			if (_view is null)
				Host.BeginMove();
			else
				_view.Window?.BeginMove();
		}
	}

	private PointI _toolsAt;

	private List<UtilityButton> UtilityButtons()
	{
		if (Compact)
			return [new("tbSettings", Icon("gear", IconWhite), "Settings", 14, true, ToggleSettings)];
		return [new("tbTools", Icon("screwdriver-wrench", IconWhite), "Tools", 15, true, ToggleTools)];
	}

	/// <summary>The tools of the menu in the title bar.</summary>
	private List<(string Label, PixelImage? Icon, Action Open)> Tools()
	{
		PixelImage? Bitmap(string name) => Assets.Image("icons/" + name + ".png") ?? Icon(name, _theme.MenuText);
		return
		[
			("Particle Emulator", Bitmap("particleemu"), () => OpenUtility(DocKind.Particle, "Particle Emulator")),
			("Level Generator", Bitmap("levelgen"), () => OpenUtility(DocKind.LevelGen, "Level Generator")),
			("Map Gen", Bitmap("mapgen"), () =>
			{
				CloseModals();
				ShowMapGen = true;
			}),
			("Setshape2 Editor", Bitmap("setshape"), () => OpenUtility(DocKind.Setshape, "Setshape2")),
			("Update Packages", Icon("box", _theme.MenuText), OpenPackageTool),
			("Code Beautify", Icon("code", _theme.MenuText), () => OpenUtility(DocKind.Beautify, "Code Beautify")),
			("GameScript Reference", Icon("book-outline", _theme.MenuText), () => OpenReference()),
		];
	}

	private void ToggleTools()
	{
		var was = Menu == "tools";
		CloseModals();
		Menu = was ? "" : "tools";
		var left = Math.Max(0, Math.Min(_toolsAt.X, _winW - 204));
		MenuRect = RectI.From(left, _toolsAt.Y, left + 200, _toolsAt.Y + 1);
	}

	private void ToggleSettings()
	{
		var was = ShowSettings;
		CloseModals();
		(ShowSettings, SettingsTab) = (!was, 0);
	}

	private void ToggleAbout()
	{
		var was = ShowAbout;
		CloseModals();
		ShowAbout = !was;
	}

	private void ToggleMaximize()
	{
		if (_view is null)
			Host.ToggleMaximize();
		else
			_view.Window?.ToggleMaximize();
		_maximized = !_maximized;
	}

	/// <summary>Opens a utility document, or switches to it when it is open.</summary>
	public void OpenUtility(DocKind kind, string title)
	{
		for (var index = 0; index < Docs.Count; index++)
		{
			if (Docs[index].Kind == kind)
			{
				Active = index;
				return;
			}
		}
		Docs.Add(new Doc { Kind = kind, Title = title });
		Active = Docs.Count - 1;
	}

	private void DrawUtility(UiContext c, RectI r, Doc doc)
	{
		c.Fill(r, _theme.WindowBg);
		switch (doc.Kind)
		{
			case DocKind.Particle:
				DrawParticle(c, r);
				break;
			case DocKind.LevelGen:
				DrawLevelGen(c, r);
				break;
			case DocKind.MapGen:
				DrawMapGen(c, r);
				break;
			case DocKind.Setshape:
				DrawSetshape(c, r);
				break;
			case DocKind.Beautify:
				DrawBeautify(c, r);
				break;
			case DocKind.Motion:
				DrawMotion(c, r);
				break;
			case DocKind.Convert:
				DrawConvert(c, r);
				break;
			case DocKind.Panel when PanelOf(doc) is { } panel:
				DrawPanel(c, r, panel);
				break;
			case DocKind.Package when doc.Package is { } package:
				DrawPackage(c, r, package);
				break;
			default:
				c.Text(RectI.From(r.Min.X, r.Min.Y + 40, r.Max.X, r.Min.Y + 80), doc.Title, 16, c.Th.Text, TextAlign.Center);
				break;
		}
	}

	private void DrawDocTabs(UiContext c, RectI r)
	{
		c.MarkRect("tabs", r);
		(_tabsBottom, _docTabs) = (r.Max.Y, r);
		GatherGroups();
		_tabBar.Hints = Menu == "";
		var shown = TabbedDocs();
		var items = new List<TabItem>(shown.Count);
		foreach (var index in shown)
			items.Add(new TabItem(TabTitle(Docs[index]), DocIcon(Docs[index]), true, Docs[index].Group));
		var action = -1;
		var place = Compact ? RectI.From(r.Min.X, r.Min.Y, DrawCompactTools(c, r), r.Max.Y) : r;
		c.WithClip(place, () => action = c.TabBar(_tabBar, place, items, shown.IndexOf(Active), Icon("times", c.Th.TextDim)));
		if (_tabBar.Asked >= 0)
			OpenTabMenu(c, Docs[shown[_tabBar.Asked]], _tabBar.AskedAt);
		if (_tabBar.Dropped >= 0 && Docs[shown[_tabBar.Dropped]] is { } dropped)
		{
			DropTab(c, dropped);
			return;
		}
		if (UseGroupLabels(c, shown))
			return;
		if (_tabBar.Moved is { } moved)
		{
			Docs[shown[moved.From]].Group = moved.Group;
			MoveDoc(shown[moved.From], shown[moved.To]);
			return;
		}
		if (action == -1)
			return;
		if (action >= 0)
		{
			Active = shown[action];
			_status = "";
		}
		else
		{
			var index = -2 - action;
			if (index < shown.Count)
				CloseDocs([Docs[shown[index]]]);
		}
	}

	/// <summary>The title of a document, with its server when a document of the same name is open from another one.</summary>
	private string TabTitle(Doc doc) => doc.Kind == DocKind.Convert ? ConvertTitle(doc) : PanelOf(doc) is { } panel ? panel.Title() : ServerNameOf(doc) is { Length: > 0 } server && Docs.Exists(other => NameOf(other) == NameOf(doc) && ServerNameOf(other) is { Length: > 0 } place && place != server) ? doc.Title + " (" + server + ")" : doc.Title;

	private PixelImage? DocIcon(Doc doc)
	{
		switch (doc.Kind)
		{
			case DocKind.Level:
				return Assets.Image("icons/rcfiles_nw.png");
			case DocKind.Gani:
				return Assets.Image("icons/animation.png");
			case DocKind.MapGen:
				return Assets.Image("icons/mapgen.png");
			case DocKind.Setshape:
				return Assets.Image("icons/setshape.png");
			case DocKind.LevelGen:
				return Assets.Image("icons/levelgen.png");
			case DocKind.Particle:
				return Assets.Image("icons/particleemu.png");
			case DocKind.Motion:
				return Assets.Image("icons/motion.png");
			case DocKind.Picture:
				return Assets.IconTinted("eye", 32, _theme.Text);
			case DocKind.Tileset:
				return Assets.IconTinted("th", 32, new Rgba(0x8c, 0xd0, 0x70));
			case DocKind.Package:
				return Assets.IconTinted("box", 32, _theme.Text);
			case DocKind.Beautify or DocKind.Script:
				return Assets.IconTinted("code", 32, _theme.Text);
			case DocKind.Panel when PanelOf(doc) is { } panel:
				return Assets.IconTinted(panel.Icon, 32, _theme.Text);
			case DocKind.Convert:
				return Assets.IconTinted("exchange-alt", 32, _theme.Text);
		}
		return null;
	}
}

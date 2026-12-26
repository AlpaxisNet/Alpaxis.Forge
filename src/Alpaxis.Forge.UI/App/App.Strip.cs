using System;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly ScrollState _stripScroll = new();
	private int _stripWidth = 46;
	private int _columnLeast = 130;
	private bool _flyoutOpen;
	private Doc? _flyoutDoc;

	/// <summary>Whether the explorer is so narrow that it is only a strip of icons; a tutorial shows all of it.</summary>
	private bool IsStrip => ExplorerWidth < _columnLeast * 4 / 5 && !TutorialShown;

	/// <summary>Draws the explorer as icons: the servers, the working folder and the groups of the server that is shown.</summary>
	private void DrawStrip(UiContext c, RectI r)
	{
		RefreshExplorerRoots();
		c.Fill(r, c.Th.PanelHeader);
		c.MarkRect("strip", r);
		if (_dropAt is { } over && over.In(r))
			OpenFlyout();
		var foot = _work is null ? 0 : c.Dp(8);
		var view = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Max.Y - foot);
		var (size, gap) = (c.Dp(32), c.Dp(6));
		var top = view.Min.Y + gap - _stripScroll.Offset;
		var y = top;
		ClickInfo Item(string id, string hint, bool active, PixelImage? icon, string letters = "", PixelImage? own = null)
		{
			var place = RectI.From(r.Min.X + (r.Dx - size) / 2, y, r.Min.X + (r.Dx - size) / 2 + size, y + size);
			y += size + gap;
			var info = Area(id).Update(c.Frame, place.Intersect(view), PointerCursor.Pointer);
			c.MarkRect(id, place);
			if (info.Clicked)
				(_beside, _stripItem) = (place, id);
			c.Fill(place, info.Hover ? c.Th.PanelRaised : letters != "" ? c.Th.Panel : c.Th.PanelHeader);
			if (active)
				c.Fill(RectI.From(r.Min.X, place.Min.Y + c.Dp(4), r.Min.X + c.Dp(3), place.Max.Y - c.Dp(4)), c.Th.Accent);
			if (own is not null)
				DrawServerIcon(c, own, place.Inset(c.Dp(2)));
			else if (letters != "")
				c.TextMid(place, letters, c.Metrics.BodySize, active ? c.Th.TabActiveText : c.Th.TabText, TextAlign.Center);
			else
				c.DrawIconSmooth(icon, place.Inset((size - c.Dp(18)) / 2));
			if (info.Hover && _columnDrag is null)
				c.Tooltip(hint, info.Position + place.Min);
			return info;
		}
		void Line()
		{
			c.Fill(RectI.From(r.Min.X + c.Dp(10), y, r.Max.X - c.Dp(10), y + 1), c.Th.Border);
			y += gap + 1;
		}
		void Show(bool active)
		{
			if (Host.CanOpenWindows)
			{
				OpenColumn();
				return;
			}
			_columnShowsObjects = false;
			if (active && _flyoutOpen)
				_flyoutOpen = false;
			else
				OpenFlyout();
		}
		c.WithClip(view, () =>
		{
			foreach (var tab in _servers.ToList())
			{
				var (server, corner) = (tab.Connection, new PointI(r.Min.X + (r.Dx - size) / 2, y));
				var active = tab == _tab && !_columnShowsOwn;
				var news = tab.News || server.Channels.Any(channel => channel.Unread > 0);
				var info = Item("strip.server:" + tab.Name, server.IsOpen ? tab.Name : tab.Name + ": Not connected", active, null, ShortName(tab.Name), ServerIcon(tab.Info));
				var dot = c.Dp(8);
				c.Fill(RectI.From(corner.X + size - dot, corner.Y + size - dot, corner.X + size, corner.Y + size), !server.IsOpen ? c.Th.Error : server.HasScripts ? c.Th.Success : c.Th.Warning);
				if (news && !active)
					c.Fill(RectI.From(corner.X + size - dot, corner.Y, corner.X + size, corner.Y + dot), c.Th.Accent);
				if (HoldColumn(c, "strip.server:" + tab.Name, info, corner, tab) || !info.Clicked)
					continue;
				if (!active)
					ShowServer(tab);
				if (Host.CanOpenWindows)
					_columnShowsObjects = false;
				else
					Show(active);
			}
			if (Item("strip.add", _servers.Count > 0 ? "Connect to another server" : "Connect to a server", false, Icon("plus", c.Th.TextDim)).Clicked)
				ToggleSignIn();
			var ownShown = _columnShowsOwn || _servers.Count == 0;
			var at = new PointI(r.Min.X + (r.Dx - size) / 2, y);
			var own = Item("strip.own", "My Files", ownShown, Icon("folder", FolderColor));
			if (!HoldColumn(c, "strip.own", own, at) && own.Clicked)
			{
				_columnShowsOwn = _servers.Count > 0;
				Show(ownShown && !_columnShowsObjects);
			}
			if (ActiveLevel() is not null && Item("strip.objects", "Saved Objects", false, Icon("object-group", c.Th.Text)).Clicked)
			{
				_columnShowsObjects = Host.CanOpenWindows || !_flyoutOpen || !_columnShowsObjects;
				if (Host.CanOpenWindows)
					OpenColumn();
				else
					(_flyoutOpen, _flyoutDoc) = (_columnShowsObjects, _activeDoc);
			}
			if (ListedServer is null)
				return;
			Line();
			foreach (var node in Tree.Roots.ToList())
				if (Item("strip:" + node.Label, node.Note == "" ? node.Label : node.Label + " (" + node.Note + ")", false, node.Children?.Exists(child => child.Talk is { Unread: > 0 }) == true ? NodeIcon(node, c.Th) : GroupIcon(node.Label)).Clicked)
				{
					if (Host.CanOpenWindows)
					{
						OpenList(ListedServer!, node.Label);
						continue;
					}
					if (!node.Open)
						ToggleNode(node);
					_columnShowsObjects = false;
					Tree.Scroll.Offset = c.Dp(20) * RowsBefore(node);
					OpenFlyout();
				}
		});
		(_beside, _stripItem) = (null, "");
		WheelOnly(c, "strip.scroll", view, _stripScroll, y - top + gap);
		if (_work is not { } work)
			return;
		var bar = RectI.From(r.Min.X + c.Dp(6), r.Max.Y - c.Dp(6), r.Max.X - c.Dp(6), r.Max.Y - c.Dp(2));
		c.MarkRect("strip.progress", bar);
		c.Fill(bar, c.Th.InputBg);
		c.Fill(RectI.From(bar.Min.X, bar.Min.Y, bar.Min.X + (int)Math.Round(bar.Dx * work.Share), bar.Max.Y), c.Th.Accent);
		if (Area("strip.progress").Update(c.Frame, bar) is { Hover: true } onBar)
			c.Tooltip(_status, onBar.Position + bar.Min);
	}

	private static string ShortName(string name)
	{
		var words = name.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
		return (words.Length > 1 ? string.Concat(words[0][..1], words[1][..1]) : name[..Math.Min(2, name.Length)]).ToUpperInvariant();
	}

	private int RowsBefore(ExplorerNode node)
	{
		static int Rows(ExplorerNode at) => 1 + (at is { Open: true, Children: { } children } ? children.Sum(Rows) : 0);
		return Tree.Roots.TakeWhile(root => root != node).Sum(Rows);
	}

	private void OpenFlyout() => (_flyoutOpen, _flyoutDoc) = (true, _activeDoc);

	/// <summary>Draws the whole explorer beside its strip until something else is pressed or a file opens.</summary>
	private void DrawFlyout(UiContext c, RectI body)
	{
		_flyoutOpen &= ShowExplorer && IsStrip && _flyoutDoc == _activeDoc;
		if (!_flyoutOpen)
			return;
		var strip = ColumnAt(body, ExplorerRight);
		var wide = Math.Min(c.Dp(260), body.Dx - strip.Dx);
		var rest = ExplorerRight ? RectI.From(body.Min.X, body.Min.Y, strip.Min.X, body.Max.Y) : RectI.From(strip.Max.X, body.Min.Y, body.Max.X, body.Max.Y);
		var place = ExplorerRight ? RectI.From(rest.Max.X - wide, rest.Min.Y, rest.Max.X, rest.Max.Y) : RectI.From(rest.Min.X, rest.Min.Y, rest.Min.X + wide, rest.Max.Y);
		if (Area("flyout.rest").Update(c.Frame, rest) is { Started: true } pressed && !(pressed.Position + rest.Min).In(place))
		{
			_flyoutOpen = false;
			c.Invalidate();
			return;
		}
		c.DropShadow(place);
		c.MarkRect("flyout", place);
		c.WithClip(place, () => DrawColumn(c, place));
		c.Stroke(place, 1, c.Th.Border);
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>The start of the names of tabs with a private conversation, which no channel can have.</summary>
	private const string TalkTab = "PM\n";
	private RectI _outputHead;
	private FloatWindow? _pinning;
	private TalkView? _unpinning;

	/// <summary>The accounts whose private conversations are tabs of the output, by server.</summary>
	public Dictionary<string, List<string>> PinnedTalks { get; } = [];

	/// <summary>The private conversations that are tabs of the output of a server.</summary>
	private List<TalkView> PinnedOf(ServerTab tab) => !PinnedTalks.TryGetValue(tab.Name, out var accounts) ? []
		: [.. accounts.Select(account => tab.View.Talks.TryGetValue(account, out var view) ? view : tab.View.Talks[account] = new TalkView(tab.Name, tab.Connection.TalkTo(account)))];

	/// <summary>Makes the conversation of a window a tab of the output.</summary>
	private void PinTalk(UiContext? c, FloatWindow window)
	{
		if (window.Talk is not { } view || TabNamed(view.Server) is not { } tab)
			return;
		CloseFloat(c, window);
		(tab.View.Talks[view.Talk.Account], view.ReplyHeight) = (view, 0);
		if (!PinnedTalks.TryGetValue(view.Server, out var accounts))
			PinnedTalks[view.Server] = accounts = [];
		if (!accounts.Contains(view.Talk.Account, StringComparer.OrdinalIgnoreCase))
			accounts.Add(view.Talk.Account);
		SaveSettings();
		ShowTalkTab(tab, view);
	}

	private void ShowTalkTab(ServerTab tab, TalkView view)
	{
		if (tab != _tab)
			ShowServer(tab);
		(tab.View.Tab, OutputFolded, view.WantsKeys) = (TalkTab + view.Talk.Account, false, true);
		Host.RequestFrame();
	}

	/// <summary>Takes the tab of a conversation away and opens it in a window if wanted, with its title under a place.</summary>
	private void UnpinTalk(UiContext c, TalkView view, bool window, (double X, double Y)? under = null)
	{
		if (TabNamed(view.Server) is not { } tab || !PinnedTalks.TryGetValue(view.Server, out var accounts))
			return;
		accounts.RemoveAll(account => account.Equals(view.Talk.Account, StringComparison.OrdinalIgnoreCase));
		if (accounts.Count == 0)
			PinnedTalks.Remove(view.Server);
		tab.View.Talks.Remove(view.Talk.Account);
		if (tab.View.Tab == TalkTab + view.Talk.Account)
			tab.View.Tab = "";
		view.ReplyHeight = 0;
		SaveSettings();
		if (!window)
			return;
		var opened = TalkWindow(tab.Connection, view);
		if (under is var (x, y))
		{
			var size = _floatSizes.TryGetValue(opened.Kind, out var last) ? last : new PointI(c.Dp(opened.Size.X), c.Dp(opened.Size.Y));
			var corner = new PointI((int)x - size.X / 2, (int)y - c.Dp(13));
			opened.Rect = new RectI(corner, corner + size);
		}
		OpenFloat(opened);
	}

	/// <summary>Whether a window that is moved by its title was let go over the tabs of the output.</summary>
	private bool DropsOnTabs(UiContext c, FloatWindow window, ClickInfo move)
	{
		var (x, y) = c.Frame.Router.Position;
		var way = move.Position - move.Origin;
		if (move.Dragging)
			_pinning = (Server is not null || window.Talk is null) && Math.Max(Math.Abs(way.X), Math.Abs(way.Y)) > c.Dp(5) && new PointI((int)x, (int)y).In(window.Talk is null ? _docTabs : _view is null ? _outputHead : default) ? window : _pinning == window ? null : _pinning;
		if (move.Dragging || _pinning != window)
			return false;
		_pinning = null;
		return move.Released;
	}

	/// <summary>Whether the tab of a conversation was dragged away from the tabs and let go.</summary>
	private bool DragsOut(UiContext c, TalkView view, ClickInfo info)
	{
		var (x, y) = c.Frame.Router.Position;
		if (info.Dragging)
			_unpinning = !new PointI((int)x, (int)y).In(_outputHead.Inset(-c.Dp(6))) ? view : _unpinning == view ? null : _unpinning;
		if (info.Dragging || _unpinning != view)
			return false;
		_unpinning = null;
		return info.Released;
	}

	/// <summary>Shows where a conversation goes while it is dragged onto the tabs or away from them.</summary>
	private void DrawPinDrag(UiContext c)
	{
		if (_pinning is { } held && held.View != _view)
			return;
		if (_pinning is { } window && !_floats.Contains(window))
			_pinning = null;
		if (_unpinning is { } gone && _tab?.View.Talks.ContainsValue(gone) != true)
			_unpinning = null;
		if (_pinning is { } moved)
		{
			var head = moved.Talk is null ? _docTabs : _outputHead;
			c.Fill(head, c.Th.Accent.WithAlpha(70));
			c.Stroke(head, 1, c.Th.Accent);
			c.TextMid(head, moved.Talk is null ? "Drop here to make it a tab" : "Drop here to pin", c.Metrics.BodySize, c.Th.Text, TextAlign.Center);
		}
		if (_view is not null || _unpinning is not { } view)
			return;
		var (x, y) = c.Frame.Router.Position;
		var name = "PM: " + view.Talk.Name;
		var box = RectI.From((int)x + c.Dp(12), (int)y + c.Dp(10), (int)x + c.Dp(30) + c.Measure(name, c.Metrics.BodySize, c.Metrics.FontName, 1 << 20, TextAlign.Start).X, (int)y + c.Dp(34));
		c.Shadow(box);
		c.Fill(box, c.Th.DialogTitle);
		c.Stroke(box, 1, c.Th.Accent);
		c.TextMid(RectI.From(box.Min.X + c.Dp(9), box.Min.Y, box.Max.X, box.Max.Y), name, c.Metrics.BodySize, c.Th.Text, TextAlign.Start);
	}
}

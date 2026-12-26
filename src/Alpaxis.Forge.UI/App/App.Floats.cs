using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private readonly List<FloatWindow> _floats = [];
	private readonly Dictionary<string, PointI> _floatSizes = [];

	/// <summary>A window inside the studio that stays open beside the work; it can be moved and sized, and the one used last lies on top.</summary>
	private sealed class FloatWindow
	{
		/// <summary>What it shows; windows of a kind open in the size the last one had.</summary>
		public required string Kind { get; init; }

		/// <summary>Names it among all windows.</summary>
		public required string Id { get; init; }

		/// <summary>The server it belongs to; it closes with the tab of that server. Empty when it belongs to none.</summary>
		public required string Server { get; init; }

		/// <summary>Gives its title.</summary>
		public required Func<string> Title { get; init; }

		/// <summary>Draws what is in it.</summary>
		public required Action<UiContext, RectI> Draw { get; init; }

		/// <summary>The size it opens with.</summary>
		public required PointI Size { get; init; }

		/// <summary>The smallest size it can have.</summary>
		public required PointI Least { get; init; }

		/// <summary>What gets the keys when it opens or is opened again.</summary>
		public object? Field { get; init; }

		/// <summary>The document it belongs to; it closes with the tab of that document.</summary>
		public Doc? Doc { get; init; }

		/// <summary>Runs when the user closes it.</summary>
		public Action? Closed { get; init; }

		/// <summary>The picture of its tab; empty when it is always a window.</summary>
		public string Icon { get; init; } = "";

		/// <summary>Gives the picture before its title; windows that can be a tab show the one of the tab.</summary>
		public Func<PixelImage?>? Picture { get; init; }

		/// <summary>Its title without what changes.</summary>
		public string Name { get; init; } = "";

		/// <summary>The conversation it shows.</summary>
		public TalkView? Talk { get; init; }

		/// <summary>The window of the program it lies in; null for the main one.</summary>
		public EditorView? View { get; set; }

		/// <summary>The icon of the side bar that opened it, while it closes by itself when something else is used; empty once it was moved.</summary>
		public string Strip { get; set; } = "";

		/// <summary>Where on the screen its title was pressed first; null before that.</summary>
		public PointI? HeldAt { get; set; }

		public RectI Rect { get; set; }
		public RectI Grabbed { get; set; }
		public bool WantsKeys { get; set; } = true;
	}

	private FloatWindow? FloatOf(Conversation talk) => _floats.Find(window => window.Talk?.Talk == talk);

	/// <summary>Names a window; with several servers the name holds the server.</summary>
	private string WindowId(ServerConnection server, string id) => _servers.Count > 1 ? id + "@" + server.Name : id;

	/// <summary>Opens a window, or brings the one with the same name to the front.</summary>
	private void OpenFloat(FloatWindow window)
	{
		if (_stripItem != "" && _stripLeft is var (item, at) && item == _stripItem && DateTime.UtcNow - at < TimeSpan.FromMilliseconds(500))
		{
			_stripLeft = default;
			return;
		}
		var open = _floats.Find(known => known.Id == window.Id);
		if (open is null)
		{
			open = window;
			open.Strip = _stripItem;
			if (Host.CanOpenWindows)
				OpenApart(window, _drawing ? _view : _front);
			else
				window.View = HomeOf(_drawing ? _view : _front);
		}
		else if (open.View != _view)
		{
			if (open.Strip != "" && _stripItem != "")
				open.Strip = _stripItem;
			ShowWindowOf(open.View);
		}
		open.WantsKeys = true;
		Raise(open);
		Host.RequestFrame();
	}

	private void Raise(FloatWindow window)
	{
		_floats.Remove(window);
		_floats.Add(window);
	}

	private void CloseFloat(UiContext? c, FloatWindow window)
	{
		_floats.Remove(window);
		if (window.Field is { } field && c?.Frame.IsFocused(field) == true)
			c.Frame.Focus(null);
		window.Closed?.Invoke();
		Host.RequestFrame();
	}

	private void DrawFloats(UiContext c, RectI body)
	{
		CloseLeftPanels();
		if (_floats.RemoveAll(window => window.Doc is { } doc ? !Docs.Contains(doc) : window.Server != "" && TabNamed(window.Server) is null) > 0)
			Host.RequestFrame();
		var (x, y) = c.Frame.Router.Position;
		if (c.Frame.Router.PressedThisFrame && _floats.FindLast(window => window.View == _view && new PointI((int)x, (int)y).In(window.Rect)) is { } pressed)
			Raise(pressed);
		foreach (var window in _floats.Where(window => window.View == _view).ToList().Where(_floats.Contains))
			if (window == _pinning)
				c.WithOpacity(0.5, () => DrawFloat(c, body, window));
			else
				DrawFloat(c, body, window);
		DrawPinDrag(c);
	}

	private void DrawFloat(UiContext c, RectI body, FloatWindow window)
	{
		var front = window == _floats.FindLast(other => other.View == _view);
		var apart = _view?.Float == window;
		if (apart)
			window.Rect = body;
		var least = new PointI(Math.Min(c.Dp(window.Least.X), body.Dx), Math.Min(c.Dp(window.Least.Y), body.Dy));
		if (window.Rect.IsEmpty)
		{
			var size = _floatSizes.TryGetValue(window.Kind, out var last) ? last : new PointI(c.Dp(window.Size.X), c.Dp(window.Size.Y));
			var shift = c.Dp(24) * ((_floats.Count - 1) % 8);
			var corner = new PointI(body.Min.X + (body.Dx - size.X) / 2 + shift, body.Min.Y + (body.Dy - size.Y) / 3 + shift);
			window.Rect = new RectI(corner, corner + size);
		}
		var (wide, high) = (Math.Clamp(window.Rect.Dx, least.X, body.Dx), Math.Clamp(window.Rect.Dy, least.Y, body.Dy));
		var (left, top) = (Clamp(window.Rect.Min.X, body.Min.X, body.Max.X - wide), Clamp(window.Rect.Min.Y, body.Min.Y, body.Max.Y - high));
		var r = window.Rect = RectI.From(left, top, left + wide, top + high);
		Area("float:" + window.Id).Update(c.Frame, r);
		c.MarkRect("float:" + window.Id, r);
		if (!apart)
			c.DropShadow(r);
		c.Fill(r, c.Th.DialogBg);
		var bar = RectI.From(r.Min.X, r.Min.Y, r.Max.X, r.Min.Y + c.Dp(27));
		c.Fill(bar, front ? c.Th.DialogTitle : c.Th.PanelHeader);
		var move = Area("float.move:" + window.Id).Update(c.Frame, bar);
		if (move.Started)
			window.Grabbed = r;
		if (apart && move.Started)
		{
			_view!.Grab = move.Position + bar.Min;
			window.HeldAt ??= PlaceOf(_view);
			_view.Window?.BeginMove();
		}
		if (move.Dragging && !apart)
			window.Rect = window.Grabbed.Add(move.Position - move.Origin);
		var pins = window.Talk is not null || window.Icon != "";
		var dropped = pins && !apart && DropsOnTabs(c, window, move);
		var close = RectI.From(bar.Max.X - c.Dp(27), bar.Min.Y + 3, bar.Max.X - 4, bar.Max.Y - 3);
		c.MarkRect("float.title:" + window.Id, bar);
		c.MarkRect("float.close:" + window.Id, close);
		var pin = !pins ? close : RectI.From(close.Min.X - c.Dp(25), close.Min.Y, close.Min.X - 2, close.Max.Y);
		var textAt = bar.Min.X + c.Dp(10);
		if ((window.Picture?.Invoke() ?? (window.Icon != "" ? Icon(window.Icon, GroupColor) : null)) is { } picture)
		{
			var (side, middle) = (c.Dp(14), (bar.Min.Y + bar.Max.Y) / 2);
			var place = RectI.From(textAt, middle - side / 2, textAt + side, middle - side / 2 + side);
			c.MarkRect("float.icon:" + window.Id, place);
			c.DrawIconSmooth(picture, place);
			textAt = place.Max.X + c.Dp(6);
		}
		OneLine(c, RectI.From(textAt, bar.Min.Y, pin.Min.X - 4, bar.Max.Y), window.Title(), c.Metrics.BodySize, c.Th.Text);
		if (pins)
			c.MarkRect("float.pin:" + window.Id, pin);
		dropped |= pins && c.Button(Bs("float.pin:" + window.Id), pin, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("map-pin", c.Th.Text), IconSize = 12, Tooltip = window.Talk is null ? "Make it a tab" : "Pin to the tabs at the bottom" });
		var closes = c.Button(Bs("float.close:" + window.Id), close, "", new ButtonOptions { Kind = ButtonKind.Flat, Icon = Icon("times", c.Th.Text), IconSize = 11, Tooltip = "Close" });
		if (window.WantsKeys && !KeysHeld)
		{
			window.WantsKeys = false;
			if (window.Field is { } field)
				c.Frame.Focus(field);
		}
		var inside = RectI.From(r.Min.X + 1, bar.Max.Y, r.Max.X - 1, r.Max.Y - 1);
		c.WithClip(inside, () => window.Draw(c, inside));
		c.Stroke(r, 1, front ? c.Th.BorderHover : c.Th.Border);
		if (apart)
			_floatSizes[window.Kind] = new PointI(r.Dx, r.Dy);
		else
			SizeFloat(c, window, r, least);
		if (closes)
			CloseFloat(c, window);
		else if (dropped && window.Talk is null)
			DockPanel(window);
		else if (dropped)
			PinTalk(c, window);
	}

	/// <summary>Lets the edges and corners of a window be dragged.</summary>
	private void SizeFloat(UiContext c, FloatWindow window, RectI r, PointI least)
	{
		var (edge, corner) = (c.Dp(4), c.Dp(9));
		foreach (var (x, y) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0), (-1, -1), (1, -1), (-1, 1), (1, 1) })
		{
			var (wide, high) = (x == 0 ? 0 : y == 0 ? edge : corner, y == 0 ? 0 : x == 0 ? edge : corner);
			var grip = RectI.From(x > 0 ? r.Max.X - wide : r.Min.X, y > 0 ? r.Max.Y - high : r.Min.Y, x < 0 ? r.Min.X + wide : r.Max.X, y < 0 ? r.Min.Y + high : r.Max.Y);
			var name = string.Create(CultureInfo.InvariantCulture, $"float.size:{x},{y}:{window.Id}");
			c.MarkRect(name, grip);
			var info = Area(name).Update(c.Frame, grip, x == 0 ? PointerCursor.RowResize : y == 0 ? PointerCursor.ColResize : x == y ? PointerCursor.ResizeNwse : PointerCursor.ResizeNesw);
			if (info.Started)
				window.Grabbed = r;
			if (!info.Dragging)
				continue;
			var (from, way) = (window.Grabbed, info.Position - info.Origin);
			window.Rect = RectI.From(
				x < 0 ? Math.Min(from.Min.X + way.X, from.Max.X - least.X) : from.Min.X,
				y < 0 ? Math.Min(from.Min.Y + way.Y, from.Max.Y - least.Y) : from.Min.Y,
				x > 0 ? Math.Max(from.Max.X + way.X, from.Min.X + least.X) : from.Max.X,
				y > 0 ? Math.Max(from.Max.Y + way.Y, from.Min.Y + least.Y) : from.Max.Y);
			_floatSizes[window.Kind] = new PointI(window.Rect.Dx, window.Rect.Dy);
		}
	}
}

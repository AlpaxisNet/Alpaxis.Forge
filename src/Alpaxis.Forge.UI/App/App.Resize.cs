using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private const int MinWindowWidth = 900;
	private const int MinWindowHeight = 600;

	/// <summary>The least width of the small window.</summary>
	public const int MinCompactWidth = 560;

	/// <summary>The least height of the small window.</summary>
	public const int MinCompactHeight = 360;

	/// <summary>Lets the edges and corners of the window be dragged to resize it.</summary>
	private void HandleResize(UiContext c, RectI window)
	{
		if (!(_view is null ? Host.CanResize : _view.Window?.CanResize == true))
			return;
		const int edge = 4;
		const int corner = 12;
		(string Id, RectI Rect, PointerCursor Cursor, int Dw, int Dh)[] zones =
		[
			("rzL", RectI.From(window.Min.X, window.Min.Y + corner, window.Min.X + edge, window.Max.Y - corner), PointerCursor.ColResize, -1, 0),
			("rzR", RectI.From(window.Max.X - edge, window.Min.Y + corner, window.Max.X, window.Max.Y - corner), PointerCursor.ColResize, 1, 0),
			("rzT", RectI.From(window.Min.X + corner, window.Min.Y, window.Max.X - corner, window.Min.Y + edge), PointerCursor.RowResize, 0, -1),
			("rzB", RectI.From(window.Min.X + corner, window.Max.Y - edge, window.Max.X - corner, window.Max.Y), PointerCursor.RowResize, 0, 1),
			("rzTL", RectI.From(window.Min.X, window.Min.Y, window.Min.X + corner, window.Min.Y + corner), PointerCursor.ResizeNwse, -1, -1),
			("rzTR", RectI.From(window.Max.X - corner, window.Min.Y, window.Max.X, window.Min.Y + corner), PointerCursor.ResizeNesw, 1, -1),
			("rzBL", RectI.From(window.Min.X, window.Max.Y - corner, window.Min.X + corner, window.Max.Y), PointerCursor.ResizeNesw, -1, 1),
			("rzBR", RectI.From(window.Max.X - corner, window.Max.Y - corner, window.Max.X, window.Max.Y), PointerCursor.ResizeNwse, 1, 1),
		];
		foreach (var (id, rect, cursor, dw, dh) in zones)
		{
			var info = Area(id).Update(c.Frame, rect, cursor);
			var pointer = _view is null ? Host.PointerOnScreen(info.Position + rect.Min) : _view.Window!.PointerOnScreen(info.Position + rect.Min);
			if (info.Started)
			{
				var start = PlaceOf(_view);
				_resizeFrom = (new RectI(start, start + new PointI(_winW, _winH)), pointer, default);
			}
			if (!info.Dragging)
				continue;
			var (from, way) = (_resizeFrom.Place, pointer - _resizeFrom.Pointer);
			var small = Compact || _view is not null;
			var least = _view?.Float is FloatWindow apart ? new PointI(c.Dp(apart.Least.X), c.Dp(apart.Least.Y)) : new PointI(c.Dp(small ? MinCompactWidth : MinWindowWidth), c.Dp(small ? MinCompactHeight : MinWindowHeight));
			var place = RectI.From(
				dw < 0 ? Math.Min(from.Min.X + way.X, from.Max.X - least.X) : from.Min.X,
				dh < 0 ? Math.Min(from.Min.Y + way.Y, from.Max.Y - least.Y) : from.Min.Y,
				dw > 0 ? Math.Max(from.Max.X + way.X, from.Min.X + least.X) : from.Max.X,
				dh > 0 ? Math.Max(from.Max.Y + way.Y, from.Min.Y + least.Y) : from.Max.Y);
			if (place == _resizeFrom.Now)
				continue;
			_resizeFrom.Now = place;
			if (_view is null)
				Host.PlaceWindow(place);
			else
				_view.Window?.SetPlace(place);
		}
	}

	/// <summary>Where the window was on the screen when an edge was taken, where the pointer was, and where the window was put last.</summary>
	private (RectI Place, PointI Pointer, RectI Now) _resizeFrom;
}

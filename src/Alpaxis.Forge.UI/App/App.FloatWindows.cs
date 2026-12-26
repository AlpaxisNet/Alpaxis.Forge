using System;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>How many device pixels a unit of the last frame had.</summary>
	private double _unit = 1;

	/// <summary>Whether what is held over the tabs is a window, and whether it is a conversation.</summary>
	private bool _movedFloat;
	private bool _heldTalk;

	/// <summary>What was clicked to open a window, which then opens next to it.</summary>
	private RectI? _beside;

	/// <summary>The icon of the side bar that is clicked, and the one whose window closed by itself last.</summary>
	private string _stripItem = "";
	private (string Item, DateTime At) _stripLeft = ("", default);

	private PointI PlaceOf(EditorView? view) => view is null ? Host.Place : view.Window?.Place ?? default;

	private PointI SizeOf(EditorView? view) => view == _view ? new PointI(_winW, _winH) : (view?.Now ?? _mainState)?.Size ?? new PointI(_winW, _winH);

	/// <summary>Opens something in a window of its own on the screen: at the place it has in the window it comes from, or in the middle of that one.</summary>
	private void OpenApart(FloatWindow window, EditorView? from)
	{
		PointI Units(PointI size) => new((int)Math.Round(size.X * _unit), (int)Math.Round(size.Y * _unit));
		var size = !window.Rect.IsEmpty ? new PointI(window.Rect.Dx, window.Rect.Dy) : _floatSizes.TryGetValue(window.Kind, out var last) ? last : Units(window.Size);
		var around = SizeOf(from);
		var shift = (int)(24 * _unit) * (_floats.Count % 8);
		var place = PlaceOf(from) + (!window.Rect.IsEmpty ? window.Rect.Min : new PointI((around.X - size.X) / 2 + shift, (around.Y - size.Y) / 3 + shift));
		if (window.Rect.IsEmpty && _beside is { } clicked)
		{
			var (gap, room) = ((int)(6 * _unit), _room);
			var (before, after) = (clicked.Min.X - gap - size.X, clicked.Max.X + gap);
			var goesLeft = after + size.X > room.Max.X || (ExplorerRight && !clicked.IsEmpty && before >= room.Min.X);
			place = PlaceOf(from) + new PointI(Math.Max(room.Min.X, goesLeft ? before : after), Math.Max(room.Min.Y, Math.Min(clicked.Min.Y, room.Max.Y - size.Y)));
		}
		var view = new EditorView(this) { Float = window, Home = HomeOf(from) };
		window.View = view;
		_views.Add(view);
		if (!AnyModal())
			_front = view;
		view.Window = Host.OpenWindow(new WindowContent(view, place, size, () => EndView(view), paths => OpenFiles(paths), Units(window.Least), over => MoveApart(view, window, over), Left: () => LeaveFloat(window)));
	}

	/// <summary>Draws a window that shows one thing only.</summary>
	private void DrawApartWindow(UiContext c, RectI window)
	{
		HoldKeys(c);
		CloseOnEscape(c);
		if (c.Frame.Router.PressedThisFrame && !KeysHeld)
			c.Frame.Focus(null);
		DrawOverlays(c, window);
		if (_view?.Float is not Dialog)
			HandleResize(c, window);
		else if (TutorialIsHere)
			DrawTutorial(c, window);
		DrawPicture(c, window);
		c.DrawTooltip(window);
	}

	/// <summary>Closes a window of the side bar once something else is used, unless it was moved or a dialog waits for an answer.</summary>
	private void LeaveFloat(FloatWindow window)
	{
		if (window.Strip == "" || !_floats.Contains(window) || AnyModal())
			return;
		if (window.HeldAt is { } held && PlaceOf(window.View) - held is var way && Math.Max(Math.Abs(way.X), Math.Abs(way.Y)) > 4)
		{
			window.Strip = "";
			return;
		}
		_stripLeft = (window.Strip, DateTime.UtcNow);
		CloseFloat(null, window);
		window.View?.Window?.Close();
	}

	/// <summary>Follows a window that is moved: over tabs it can become one of them.</summary>
	private void MoveApart(EditorView view, FloatWindow window, bool ended)
	{
		window.Strip = "";
		if (view.Grab is not { } grab || _drawing || !_floats.Contains(window) || (window.Talk is null && window.Icon == ""))
			return;
		var at = PlaceOf(view) + grab;
		(EditorView? View, bool Is) over = window.Talk is not null ? (null, Server is not null && !_outputHead.IsEmpty && (at - Host.Place).In(_outputHead)) : Holds(Keep(), Host.Place, at) ? (null, true) : TabsAt(at);
		if (!ended)
		{
			if ((over, true) != (_heldOver, _movedFloat))
				Host.RequestFrame();
			(_heldOver, _movedFloat, _heldTalk) = (over, true, window.Talk is not null);
			return;
		}
		(_heldOver, _movedFloat, _heldTalk, view.Grab) = (default, false, false, null);
		if (over.Is && window.Talk is not null)
		{
			PinTalk(null, window);
			ShowWindowOf(null);
		}
		else if (over.Is)
		{
			DockPanel(window);
			GiveTab(Docs[^1], over.View);
			ShowWindowOf(over.View);
		}
		Host.RequestFrame();
	}
}

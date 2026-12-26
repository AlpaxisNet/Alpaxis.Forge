using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>A window beside the main one that exists only in memory.</summary>
internal sealed class TestWindow : IForgeWindow
{
	private readonly Window _window;
	private readonly ForgeSurface _surface;
	private readonly Action _closed;
	private readonly Action<bool> _moved;
	private readonly Action? _left;
	private bool _over;

	public TestWindow(WindowContent content)
	{
		(Place, _closed, _moved, _left) = (content.Place, content.Closed, content.Moved, content.Left);
		_surface = new ForgeSurface { Screen = content.Screen };
		_window = new Window { Width = content.Size.X, Height = content.Size.Y, Content = _surface };
		Dispatcher.UIThread.Post(_window.Show);
	}

	public PointI Place { get; private set; }

	public bool CanResize => true;

	public string Title { get; private set; } = "";

	public int Raised { get; private set; }

	public Window Window => _window;

	public IReadOnlyDictionary<string, RectI> Rects => _surface.LastContext!.DebugRects;

	public void MoveTo(PointI place) => Place = place;

	public RectI Placed { get; private set; }

	public void SetPlace(RectI place)
	{
		(Placed, Place) = (place, place.Min);
		(_window.Width, _window.Height) = (place.Dx, place.Dy);
	}

	public void SetTitle(string title) => Title = title;

	public void Activate() => Raised++;

	public void BeginMove() => _surface.RequestFrame();

	public void Minimize() => _surface.RequestFrame();

	public void ToggleMaximize() => _surface.RequestFrame();

	public void Close() => Dispatcher.UIThread.Post(() =>
	{
		if (_over)
			return;
		_over = true;
		_window.Close();
		_closed();
	});

	public void RequestFrame() => _surface.RequestFrame();

	/// <summary>Double-clicks a place.</summary>
	public void Open(string rect)
	{
		Click(rect);
		var at = Rects[rect].Min + new PointI(Math.Min(40, Rects[rect].Dx / 2), Rects[rect].Dy / 2);
		_window.MouseDown(new Point(at.X, at.Y), MouseButton.Left);
		if (!_over)
			_window.MouseUp(new Point(at.X, at.Y), MouseButton.Left);
		Draw();
	}

	/// <summary>Moves it as the user does, by its title, until the title is at a place of the screen.</summary>
	public void MoveTitle(string title, PointI to, bool letGo = true)
	{
		Click(title);
		Place = to - new PointI(40, 13);
		_moved(false);
		if (letGo)
			_moved(true);
	}

	/// <summary>Another window is used instead.</summary>
	public void Leave() => _left?.Invoke();

	/// <summary>Repaints until a new frame was drawn.</summary>
	public void Draw()
	{
		for (var frame = 0; frame < 3; frame++)
		{
			var before = _surface.LastContext;
			for (var tries = 0; !_over && (tries == 0 || (tries < 50 && ReferenceEquals(before, _surface.LastContext))); tries++)
			{
				_surface.InvalidateVisual();
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
	}

	public void Click(string rect, MouseButton button = MouseButton.Left)
	{
		Draw();
		Assert.True(Rects.TryGetValue(rect, out var place), rect + " is not shown: " + string.Join(", ", Rects.Keys));
		Click(new Point(place.Min.X + Math.Min(40, place.Dx / 2), place.Min.Y + place.Dy / 2), button);
	}

	public void Click(Point at, MouseButton button = MouseButton.Left)
	{
		_window.MouseMove(at);
		Draw();
		_window.MouseDown(at, button);
		_window.MouseUp(at, button);
		Draw();
	}

	public void Drag(Point from, Point to)
	{
		Draw();
		_window.MouseMove(from);
		_window.MouseDown(from, MouseButton.Left);
		Draw();
		_window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
		Draw();
		_window.MouseMove(to);
		Draw();
		_window.MouseUp(to, MouseButton.Left);
		Draw();
	}
}

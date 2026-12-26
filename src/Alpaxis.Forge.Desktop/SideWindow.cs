using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

/// <summary>A window beside the main one.</summary>
internal sealed class SideWindow : IForgeWindow
{
	private readonly Window _window;
	private readonly ForgeSurface _surface;
	private readonly Action<bool> _moved;
	private PointI _place;
	private readonly Action _show;
	private bool _moves, _away;

	public SideWindow(WindowContent content, Window main)
	{
		(_place, _moved) = (content.Place, content.Moved);
		_surface = new ForgeSurface { Screen = content.Screen };
		_window = new Window { Title = "Alpaxis Forge", SystemDecorations = SystemDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual, Position = At(content.Place), Content = _surface, Icon = main.Icon, ShowInTaskbar = !content.Dialog };
		_show = () =>
		{
			if (content.Dialog && main.IsVisible)
				_window.Show(main);
			else
				_window.Show();
		};
		OverlayWindow.Follow(_window, _surface);
		_surface.FilesDropped += (paths, _) => content.Dropped(paths);
		_window.PositionChanged += (_, _) =>
		{
			if (_moves)
				_moved(false);
		};
		_window.Deactivated += (_, _) => Dispatcher.UIThread.Post(() =>
		{
			if (!IsClosed && !_window.IsActive)
				content.Left?.Invoke();
		}, DispatcherPriority.Background);
		_window.Opened += (_, _) => WindowFrame.Round(_window);
		_window.Closed += (_, _) =>
		{
			IsClosed = true;
			content.Closed();
		};
		Dispatcher.UIThread.Post(() =>
		{
			if (IsClosed)
				return;
			var screen = _window.Screens.ScreenFromPoint(At(content.Place)) ?? _window.Screens.Primary;
			var scale = screen?.Scaling ?? 1;
			(_window.Width, _window.Height) = (content.Size.X / scale, content.Size.Y / scale);
			(_window.MinWidth, _window.MinHeight) = (content.Least.X / scale, content.Least.Y / scale);
			if (screen?.WorkingArea is { } room)
				MoveTo(new PointI(Math.Max(room.X, Math.Min(content.Place.X, room.Right - 200)), Math.Max(room.Y, Math.Min(content.Place.Y, room.Bottom - 100))));
			_show();
			_window.Activate();
		});
	}

	public bool IsClosed { get; private set; }

	/// <summary>Whether it is the window that is used now.</summary>
	public bool IsActive => _window.IsActive;

	/// <summary>The window, for the dialogs of the system.</summary>
	public Window Window => _window;

	public PointI Place => _window.IsVisible ? new PointI(_window.Position.X, _window.Position.Y) : _place;

	public bool CanResize => _window.WindowState == WindowState.Normal;

	private static PixelPoint At(PointI place) => new(place.X, place.Y);

	public void MoveTo(PointI place)
	{
		_place = place;
		_window.Position = At(place);
	}

	public void SetPlace(RectI place) => Dispatcher.UIThread.Post(() => WindowPlace.Set(_window, place));

	public PointI PointerOnScreen(PointI local) => WindowPlace.Pointer(Place + local);

	public void SetTitle(string title) => Dispatcher.UIThread.Post(() => _window.Title = title);

	public void Activate() => Dispatcher.UIThread.Post(() =>
	{
		if (IsClosed || !_window.IsVisible)
			return;
		if (_window.WindowState == WindowState.Minimized)
			_window.WindowState = WindowState.Normal;
		_window.Activate();
	});

	public void BeginMove() => Dispatcher.UIThread.Post(() =>
	{
		if (IsClosed || _surface.LastPointerPressed is not { } pressed)
			return;
		_moves = OperatingSystem.IsWindows();
		_window.BeginMoveDrag(pressed);
		if (!_moves)
			return;
		_moves = false;
		_moved(true);
	}, DispatcherPriority.Input);

	public void Minimize() => Dispatcher.UIThread.Post(() => _window.WindowState = WindowState.Minimized);

	public void ToggleMaximize() => Dispatcher.UIThread.Post(() => _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);

	public void Close() => Dispatcher.UIThread.Post(() =>
	{
		if (!IsClosed)
			_window.Close();
	});

	/// <summary>Takes it off the screen with the main window.</summary>
	public void Hide()
	{
		if (IsClosed || !_window.IsVisible)
			return;
		(_place, _away) = (Place, true);
		_window.Hide();
	}

	/// <summary>Brings it back with the main window.</summary>
	public void ShowAgain()
	{
		if (_away && !IsClosed)
			_show();
		_away = false;
	}

	/// <summary>Closes it at once, when the main window is gone.</summary>
	public void End()
	{
		if (!IsClosed)
			_window.Close();
	}

	public void RequestFrame() => _surface.RequestFrame();
}

/// <summary>The picture of a dragged tab, above all windows; the pointer goes through it.</summary>
internal sealed class DragWindow
{
	private Window? _window;
	private ForgeSurface? _surface;
	private (IForgeScreen? Screen, PointI Place, PointI Size) _wanted;
	private bool _queued;

	/// <summary>Shows, moves or takes away the picture after the frame that asks for it.</summary>
	public void Show(IForgeScreen? screen, PointI place, PointI size)
	{
		_wanted = (screen, place, size);
		if (_queued)
			return;
		_queued = true;
		Dispatcher.UIThread.Post(Follow);
	}

	private void Follow()
	{
		_queued = false;
		var (screen, place, size) = _wanted;
		if (screen is null)
		{
			_window?.Close();
			(_window, _surface) = (null, null);
			return;
		}
		if (_window is null)
		{
			_surface = new ForgeSurface { IsHitTestVisible = false };
			_window = new Window
			{
				SystemDecorations = SystemDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Topmost = true, CanResize = false, IsHitTestVisible = false,
				Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Content = _surface,
			};
		}
		_surface!.Screen = screen;
		_window.Position = new PixelPoint(place.X, place.Y);
		var scale = _window.Screens.ScreenFromPoint(_window.Position)?.Scaling ?? 1;
		(_window.Width, _window.Height) = (size.X / scale, size.Y / scale);
		if (!_window.IsVisible)
			_window.Show();
		_surface.RequestFrame();
	}
}

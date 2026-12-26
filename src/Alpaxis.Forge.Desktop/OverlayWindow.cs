using System;
using System.Runtime.InteropServices;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

/// <summary>The borderless window that shows an open menu where it reaches beyond its own window; it never takes the keyboard.</summary>
internal sealed class OverlayWindow
{
	private readonly Window _owner;
	private readonly ForgeSurface _source;
	private Window? _window;
	private OverlaySurface? _surface;
	private Overlay? _wanted;
	private bool _queued;

	private OverlayWindow(Window owner, ForgeSurface source)
	{
		(_owner, _source) = (owner, source);
		source.Room = Room;
		source.OverlayShown = Show;
		owner.Closed += (_, _) => Show(null);
		owner.Activated += (_, _) => source.RequestFrame();
		owner.Deactivated += (_, _) => Dispatcher.UIThread.Post(() =>
		{
			if (IsUsed)
				return;
			source.DismissOverlays();
			Follow();
		}, DispatcherPriority.Background);
	}

	/// <summary>Lets the menus of a window reach beyond it.</summary>
	public static void Follow(Window owner, ForgeSurface source) => _ = new OverlayWindow(owner, source);

	private bool IsUsed => _owner.IsActive || _window?.IsActive == true;

	private RectI Room()
	{
		var at = _owner.Position;
		return (_owner.Screens.ScreenFromWindow(_owner) ?? _owner.Screens.Primary)?.WorkingArea is { } area ? RectI.From(area.X - at.X, area.Y - at.Y, area.Right - at.X, area.Bottom - at.Y) : default;
	}

	private void Show(Overlay? overlay)
	{
		if (overlay is null && _wanted is null)
			return;
		_wanted = overlay;
		if (_queued)
			return;
		_queued = true;
		Dispatcher.UIThread.Post(() =>
		{
			_queued = false;
			Follow();
		});
	}

	private void Follow()
	{
		if (_wanted is not { } shown || !_owner.IsVisible || !IsUsed)
		{
			_window?.Close();
			(_window, _surface) = (null, null);
			return;
		}
		var opens = _window is null;
		_surface ??= new OverlaySurface(_source);
		_window ??= new Window
		{
			SystemDecorations = SystemDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Topmost = true, CanResize = false, Focusable = false,
			Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Content = _surface,
		};
		_surface.Shown = shown;
		var scale = _owner.RenderScaling;
		_window.Position = new PixelPoint(_owner.Position.X + shown.Place.Min.X, _owner.Position.Y + shown.Place.Min.Y);
		(_window.Width, _window.Height) = (shown.Place.Dx / scale, shown.Place.Dy / scale);
		if (!opens)
			return;
		LeaveKeyboard(_window);
		_window.Show(_owner);
		LeaveKeyboard(_window);
	}

	private static void LeaveKeyboard(Window window)
	{
		const int extended = -20;
		if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
			_ = SetWindowLongPtr(handle, extended, GetWindowLongPtr(handle, extended) | 0x08000080);
	}

#pragma warning disable SYSLIB1054
	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint window, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern nint SetWindowLongPtr(nint window, int index, nint value);
#pragma warning restore SYSLIB1054
}

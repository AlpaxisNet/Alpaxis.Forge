using System;
using System.Runtime.InteropServices;
using Alpaxis.Forge.Geometry;
using Avalonia;
using Avalonia.Controls;

namespace Alpaxis.Forge.Desktop;

/// <summary>Moves and sizes windows in one step, so that the edges that are not dragged stay where they are.</summary>
internal static class WindowPlace
{
	/// <summary>Puts a window at a place of the screen, in device pixels.</summary>
	public static void Set(Window window, RectI place)
	{
		if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
		{
			_ = SetWindowPos(handle, 0, place.Min.X, place.Min.Y, place.Dx, place.Dy, 0x0014);
			return;
		}
		window.Position = new PixelPoint(place.Min.X, place.Min.Y);
		(window.Width, window.Height) = (place.Dx / window.RenderScaling, place.Dy / window.RenderScaling);
	}

	/// <summary>Where the pointer is on the screen now; systems that do not tell use the place given.</summary>
	public static PointI Pointer(PointI known) => OperatingSystem.IsWindows() && GetCursorPos(out var at) ? new PointI(at.X, at.Y) : known;

	[StructLayout(LayoutKind.Sequential)]
	private struct ScreenPoint
	{
		public int X, Y;
	}

#pragma warning disable SYSLIB1054
	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out ScreenPoint point);
#pragma warning restore SYSLIB1054
}

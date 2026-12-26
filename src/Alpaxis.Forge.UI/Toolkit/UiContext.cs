using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Everything a view needs to draw one frame: the frame, the palette, the metrics, and the drawing and text helpers.</summary>
public sealed partial class UiContext
{
	private readonly Dictionary<MeasureKey, PointI> _measured = [];
	private string _tooltipText = "";
	private PointI _tooltipAt;

	/// <summary>Makes a context for one frame.</summary>
	public UiContext(Frame frame, Palette palette, Metrics metrics, ColorRemap remap)
	{
		Frame = frame;
		Th = palette;
		Metrics = metrics;
		Remap = remap;
	}

	/// <summary>The frame being drawn.</summary>
	public Frame Frame { get; }

	/// <summary>The palette.</summary>
	public Palette Th { get; }

	/// <summary>The sizes of the chrome.</summary>
	public Metrics Metrics { get; }

	/// <summary>The translation of stock colours to the colour scheme.</summary>
	public ColorRemap Remap { get; }

	/// <summary>The painter of the frame.</summary>
	public IPainter Painter => Frame.Painter;

	/// <summary>Asks for another frame.</summary>
	public void Invalidate() => Frame.InvalidateRequested = true;

	/// <summary>Asks for another frame after a while; the shortest wait asked for counts.</summary>
	/// <param name="wait">How long after this frame.</param>
	public void InvalidateIn(TimeSpan wait) => Frame.NextDue = Frame.NextDue is { } due && due < wait ? due : wait;

	/// <summary>The rectangles of named controls drawn so far, for automation.</summary>
	public Dictionary<string, RectI> DebugRects { get; } = [];

	/// <summary>Records the rectangle of a named control.</summary>
	public void MarkRect(string name, RectI rect)
	{
		if (name != "")
			DebugRects[name] = rect;
	}

	/// <summary>Translates a stock colour to the active scheme.</summary>
	public Rgba Map(Rgba color) => Remap.Map(color);

	/// <summary>Converts a size in device-independent pixels to device pixels.</summary>
	public int Dp(double value) => Frame.Dp(value);

	/// <summary>Converts a font size to device pixels.</summary>
	public int Sp(double value) => Frame.Dp(value);

	/// <summary>Paints a rectangle.</summary>
	public void Fill(RectI rect, Rgba color)
	{
		if (rect.IsEmpty || color.A == 0)
			return;
		Painter.Fill(rect, Map(color));
	}

	/// <summary>Paints a rectangle given by floating-point bounds.</summary>
	public void FillF(double x, double y, double width, double height, Rgba color) => Fill(RectI.From((int)x, (int)y, (int)(x + width + 0.5), (int)(y + height + 0.5)), color);

	/// <summary>Paints a rectangular border inside a rectangle.</summary>
	public void Stroke(RectI rect, int width, Rgba color)
	{
		if (rect.IsEmpty || width <= 0 || color.A == 0)
			return;
		if (width * 2 >= rect.Dx || width * 2 >= rect.Dy)
		{
			Fill(rect, color);
			return;
		}
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + width), color);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - width, rect.Max.X, rect.Max.Y), color);
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + width, rect.Max.Y), color);
		Fill(RectI.From(rect.Max.X - width, rect.Min.Y, rect.Max.X, rect.Max.Y), color);
	}

	/// <summary>Paints the classic raised control: a fill, a light top and left edge, a dark bottom and right edge.</summary>
	public void Raised(RectI rect, Rgba fill, Rgba light, Rgba dark)
	{
		Fill(rect, fill);
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 1), light);
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), light);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), dark);
		Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), dark);
	}

	/// <summary>Paints an inset control.</summary>
	public void Sunken(RectI rect, Rgba fill, Rgba light, Rgba dark)
	{
		Fill(rect, fill);
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Max.X, rect.Min.Y + 1), dark);
		Fill(RectI.From(rect.Min.X, rect.Min.Y, rect.Min.X + 1, rect.Max.Y), dark);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), light);
		Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), light);
	}

	/// <summary>Paints a button body lit from its fill and shaded from its edge colour, raised until pressed.</summary>
	public void Bevel(RectI rect, Rgba fill, Rgba edge, bool pressed)
	{
		fill = Map(fill);
		var light = fill.Mix(new Rgba(255, 255, 255), 0.2f);
		var dark = Map(edge).Mix(new Rgba(0, 0, 0, 255), 0.55f);
		if (pressed)
			Sunken(rect, fill, light, dark);
		else
			Raised(rect, fill, light, dark);
	}

	/// <summary>Paints a picture into a rectangle.</summary>
	public void DrawImage(PixelImage? image, RectI rect, bool nearest)
	{
		if (image is null || rect.IsEmpty)
			return;
		Frame.WithClip(rect, () => Painter.DrawImage(image, image.Bounds, rect, nearest));
	}

	/// <summary>Paints a source rectangle of a picture into a destination rectangle.</summary>
	public void DrawSubImage(PixelImage? image, RectI source, RectI destination, bool nearest)
	{
		if (image is null || destination.IsEmpty || source.IsEmpty)
			return;
		Frame.WithClip(destination, () => Painter.DrawImage(image, source, destination, nearest));
	}

	/// <summary>Paints a source rectangle of a picture into a destination, without clipping to it.</summary>
	public void DrawImageRect(PixelImage? image, RectI source, RectI destination, bool nearest)
	{
		if (image is null || source.IsEmpty || destination.IsEmpty)
			return;
		Frame.WithClip(destination, () => Painter.DrawImage(image, source, destination, nearest));
	}

	/// <summary>Paints a tinted icon, centred in a rectangle.</summary>
	public void DrawIcon(PixelImage? image, RectI rect) => DrawIconIn(image, rect, true);

	/// <summary>Paints a scaled icon with interpolation.</summary>
	public void DrawIconSmooth(PixelImage? image, RectI rect) => DrawIconIn(image, rect, false);

	/// <summary>Paints the checker pattern shown behind transparent pictures.</summary>
	public void Checkerboard(RectI rect, Rgba a, Rgba b, int cell)
	{
		if (cell < 2)
			cell = 8;
		Fill(rect, a);
		for (var y = rect.Min.Y; y < rect.Max.Y; y += cell)
		{
			for (var x = rect.Min.X; x < rect.Max.X; x += cell)
			{
				if (((x - rect.Min.X) / cell + (y - rect.Min.Y) / cell) % 2 == 0)
					continue;
				Fill(RectI.From(x, y, Math.Min(x + cell, rect.Max.X), Math.Min(y + cell, rect.Max.Y)), b);
			}
		}
	}

	/// <summary>Paints grid lines every step pixels.</summary>
	public void Grid(RectI rect, int step, Rgba color)
	{
		if (step < 1 || rect.IsEmpty)
			return;
		for (var x = rect.Min.X; x < rect.Max.X; x += step)
			Fill(RectI.From(x, rect.Min.Y, x + 1, rect.Max.Y), color);
		for (var y = rect.Min.Y; y < rect.Max.Y; y += step)
			Fill(RectI.From(rect.Min.X, y, rect.Max.X, y + 1), color);
		Fill(RectI.From(rect.Max.X - 1, rect.Min.Y, rect.Max.X, rect.Max.Y), color);
		Fill(RectI.From(rect.Min.X, rect.Max.Y - 1, rect.Max.X, rect.Max.Y), color);
	}

	/// <summary>Runs a drawing with a clip.</summary>
	public void WithClip(RectI rect, Action draw) => Frame.WithClip(rect, draw);

	/// <summary>Runs a drawing with the origin moved.</summary>
	public void WithOffset(int x, int y, Action draw) => Frame.WithOffset(x, y, draw);

	/// <summary>Runs a drawing scaled.</summary>
	public void WithScale(double scale, Action draw) => Frame.WithScale(scale, draw);

	/// <summary>Runs a drawing with its opacity multiplied.</summary>
	public void WithOpacity(double alpha, Action draw) => Frame.WithOpacity(alpha, draw);

	/// <summary>Paints an ellipse inscribed in a rectangle.</summary>
	public void FillEllipse(RectI rect, Rgba color)
	{
		if (rect.IsEmpty || color.A == 0)
			return;
		Painter.FillEllipse(rect, Map(color));
	}

	/// <summary>Paints a rounded rectangle.</summary>
	public void FillRounded(RectI rect, int radius, Rgba color)
	{
		if (rect.IsEmpty || color.A == 0)
			return;
		Painter.FillRounded(rect, radius, Map(color));
	}

	/// <summary>Paints a rounded border inside a rectangle over a background.</summary>
	public void StrokeRounded(RectI rect, int radius, int width, Rgba color, Rgba background)
	{
		FillRounded(rect, radius, color);
		FillRounded(RectI.From(rect.Min.X + width, rect.Min.Y + width, rect.Max.X - width, rect.Max.Y - width), Math.Max(0, radius - width), background);
	}

	/// <summary>Strokes the check mark of a checked box.</summary>
	public void CheckMark(RectI box, Rgba color)
	{
		var x = (double)box.Min.X;
		var y = (double)box.Min.Y;
		ReadOnlySpan<(double X, double Y)> points = [(x + 3, y + 6.5), (x + 5.5, y + 9), (x + 10, y + 4)];
		Painter.StrokePolyline(points, 1.6, color);
	}

	/// <summary>Paints the soft shadow of a menu, a list or a hint; it is drawn over the shadow.</summary>
	public void Shadow(RectI rect)
	{
		_over = _over.Union(rect);
		SoftShadow(rect, Dp(9), Math.Max(1, Dp(1)), Dp(3));
	}

	private RectI _over;

	/// <summary>What was drawn over the window and reaches beyond it; null when all of it lies inside.</summary>
	public Overlay? Overlay { get; private set; }

	/// <summary>Whether open menus have to close, because another program is used now.</summary>
	public bool DismissesOverlays { get; init; }

	/// <summary>Draws menus and lists that lie over the window and may reach beyond it.</summary>
	public void WithOverlay(Action draw)
	{
		if (Frame.Room == Frame.Window)
		{
			draw();
			return;
		}
		_over = default;
		var picture = new RecordingPainter(Painter);
		Frame.WithOverlay(picture, draw);
		picture.Play(Painter);
		if (!_over.IsEmpty && _over.Intersect(Frame.Window) != _over)
			Overlay = new Overlay(_over.Inset(-Dp(12)), picture);
	}

	/// <summary>Paints the wide, soft shadow of a window or dialog; it is drawn over the shadow.</summary>
	/// <param name="rect">The window.</param>
	public void DropShadow(RectI rect)
	{
		if (ShadowTaker is { } taker)
			taker(rect);
		else
			SoftShadow(rect, Dp(18), Math.Max(1, Dp(2)), Dp(6));
	}

	/// <summary>Gets the places of dialogs instead of their shadows being painted, for dialogs that have a window of their own.</summary>
	internal Action<RectI>? ShadowTaker { get; set; }

	private void SoftShadow(RectI rect, int reach, int step, int down)
	{
		for (; reach > 0; reach -= step)
			FillRounded(RectI.From(rect.Min.X - reach, rect.Min.Y - reach + down, rect.Max.X + reach, rect.Max.Y + reach + down), reach, new Rgba(0, 0, 0, 20));
	}

	private void DrawIconIn(PixelImage? image, RectI rect, bool nearest)
	{
		if (image is null)
			return;
		var size = Math.Min(rect.Dx, rect.Dy);
		var x = rect.Min.X + (rect.Dx - size) / 2;
		var y = rect.Min.Y + (rect.Dy - size) / 2;
		DrawImage(image, RectI.From(x, y, x + size, y + size), nearest);
	}

	private readonly record struct MeasureKey(string Text, int Pixels, string Face, int MaxWidth, TextAlign Align);
}

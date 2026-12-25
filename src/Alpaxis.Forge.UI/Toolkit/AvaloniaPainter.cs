using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Draws a frame onto an Avalonia drawing context; one pixel of the frame is one device pixel.</summary>
public sealed class AvaloniaPainter : IPainter
{
	private readonly DrawingContext _context;
	private readonly PaintCache _cache;
	private readonly Stack<IDisposable> _pushed = new();

	/// <summary>Makes a painter over a context.</summary>
	public AvaloniaPainter(DrawingContext context, PaintCache cache)
	{
		_context = context;
		_cache = cache;
	}

	/// <inheritdoc/>
	public void Fill(RectI rect, Rgba color) => _context.DrawRectangle(_cache.Brush(color), null, ToRect(rect));

	/// <inheritdoc/>
	public void FillRounded(RectI rect, int radius, Rgba color) => _context.DrawRectangle(_cache.Brush(color), null, ToRect(rect), radius, radius);

	/// <inheritdoc/>
	public void FillAll(ReadOnlySpan<RectI> rects, Rgba color)
	{
		if (rects.IsEmpty)
			return;
		var geometry = new StreamGeometry();
		using (var stream = geometry.Open())
		{
			stream.SetFillRule(FillRule.NonZero);
			foreach (var rect in rects)
			{
				stream.BeginFigure(new Point(rect.Min.X, rect.Min.Y), true);
				stream.LineTo(new Point(rect.Max.X, rect.Min.Y));
				stream.LineTo(new Point(rect.Max.X, rect.Max.Y));
				stream.LineTo(new Point(rect.Min.X, rect.Max.Y));
				stream.EndFigure(true);
			}
		}
		_context.DrawGeometry(_cache.Brush(color), null, geometry);
	}

	/// <inheritdoc/>
	public double CapOffset(FontSpec font) => _cache.CapOffset(font);

	/// <inheritdoc/>
	public void FillEllipse(RectI rect, Rgba color) => _context.DrawEllipse(_cache.Brush(color), null, ToRect(rect));

	/// <inheritdoc/>
	public void FillPolygon(ReadOnlySpan<(double X, double Y)> points, Rgba color)
	{
		if (points.Length < 3)
			return;
		var geometry = new StreamGeometry();
		using (var stream = geometry.Open())
		{
			stream.BeginFigure(new Point(points[0].X, points[0].Y), true);
			for (var index = 1; index < points.Length; index++)
				stream.LineTo(new Point(points[index].X, points[index].Y));
			stream.EndFigure(true);
		}
		_context.DrawGeometry(_cache.Brush(color), null, geometry);
	}

	/// <inheritdoc/>
	public void StrokePolyline(ReadOnlySpan<(double X, double Y)> points, double width, Rgba color)
	{
		if (points.Length < 2)
			return;
		var geometry = new StreamGeometry();
		using (var stream = geometry.Open())
		{
			stream.BeginFigure(new Point(points[0].X, points[0].Y), false);
			for (var index = 1; index < points.Length; index++)
				stream.LineTo(new Point(points[index].X, points[index].Y));
			stream.EndFigure(false);
		}
		_context.DrawGeometry(null, new Pen(_cache.Brush(color), width), geometry);
	}

	/// <inheritdoc/>
	public void DrawImage(PixelImage image, RectI source, RectI destination, bool nearest)
	{
		if (source.IsEmpty || destination.IsEmpty)
			return;
		var bitmap = _cache.Bitmap(image);
		using (_context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = nearest ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
			_context.DrawImage(bitmap, ToRect(source), ToRect(destination));
	}

	/// <inheritdoc/>
	public void PushClip(RectI rect) => _pushed.Push(_context.PushClip(ToRect(rect)));

	/// <inheritdoc/>
	public void PushOffset(int x, int y) => _pushed.Push(_context.PushTransform(Matrix.CreateTranslation(x, y)));

	/// <inheritdoc/>
	public void PushScale(double scale) => _pushed.Push(_context.PushTransform(Matrix.CreateScale(scale, scale)));

	/// <inheritdoc/>
	public void PushRotation(double centerX, double centerY, double radians) => _pushed.Push(_context.PushTransform(Matrix.CreateTranslation(-centerX, -centerY) * Matrix.CreateRotation(radians) * Matrix.CreateTranslation(centerX, centerY)));

	/// <inheritdoc/>
	public void PushShear(double factor) => _pushed.Push(_context.PushTransform(new Matrix(1, 0, factor, 1, 0, 0)));

	/// <inheritdoc/>
	public void PushOpacity(double opacity) => _pushed.Push(_context.PushOpacity(opacity));

	/// <inheritdoc/>
	public void Pop() => _pushed.Pop().Dispose();

	/// <inheritdoc/>
	public PointI DrawText(string text, FontSpec font, Rgba color, int maxWidth, TextAlign align)
	{
		var layout = _cache.Layout(text, font, color, maxWidth, align);
		layout.Draw(_context, new Point(0, layout.TextLines.Count == 1 ? Math.Min(0, Math.Round(_cache.LineOf(font).Baseline - layout.Baseline)) : 0));
		return Size(layout, font);
	}

	/// <inheritdoc/>
	public PointI MeasureText(string text, FontSpec font, int maxWidth, TextAlign align) => Size(_cache.Layout(text, font, new Rgba(0, 0, 0), maxWidth, align), font);

	/// <inheritdoc/>
	public double Advance(int codePoint, FontSpec font) => _cache.Advance(codePoint, font);

	/// <summary>The size of a text; a single line keeps the height of its font when some letters come from another one.</summary>
	private PointI Size(TextLayout layout, FontSpec font) => new(Math.Max(1, (int)Math.Ceiling(layout.WidthIncludingTrailingWhitespace)), Math.Max(0, (int)Math.Ceiling(layout.TextLines.Count == 1 ? Math.Min(layout.Height, _cache.LineOf(font).Height) : layout.Height)));

	private static Rect ToRect(RectI rect) => new(rect.Min.X, rect.Min.Y, rect.Dx, rect.Dy);
}

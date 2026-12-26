using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>What lies over a window and may reach beyond it, such as an open menu.</summary>
/// <param name="Place">Its place in the window, in device pixels.</param>
/// <param name="Picture">What was drawn, at the places of the window.</param>
public sealed record Overlay(RectI Place, RecordingPainter Picture);

/// <summary>Keeps what is drawn so that it can be drawn on several surfaces.</summary>
/// <param name="measure">The painter that measures.</param>
public sealed class RecordingPainter(IPainter measure) : IPainter
{
	private readonly List<Action<IPainter>> _steps = [];

	/// <summary>Draws everything again on another painter.</summary>
	public void Play(IPainter painter) => _steps.ForEach(step => step(painter));

	/// <inheritdoc/>
	public void Fill(RectI rect, Rgba color) => _steps.Add(painter => painter.Fill(rect, color));

	/// <inheritdoc/>
	public void FillRounded(RectI rect, int radius, Rgba color) => _steps.Add(painter => painter.FillRounded(rect, radius, color));

	/// <inheritdoc/>
	public void FillAll(ReadOnlySpan<RectI> rects, Rgba color)
	{
		var kept = rects.ToArray();
		_steps.Add(painter => painter.FillAll(kept, color));
	}

	/// <inheritdoc/>
	public void FillEllipse(RectI rect, Rgba color) => _steps.Add(painter => painter.FillEllipse(rect, color));

	/// <inheritdoc/>
	public double CapOffset(FontSpec font) => measure.CapOffset(font);

	/// <inheritdoc/>
	public void FillPolygon(ReadOnlySpan<(double X, double Y)> points, Rgba color)
	{
		var kept = points.ToArray();
		_steps.Add(painter => painter.FillPolygon(kept, color));
	}

	/// <inheritdoc/>
	public void StrokePolyline(ReadOnlySpan<(double X, double Y)> points, double width, Rgba color)
	{
		var kept = points.ToArray();
		_steps.Add(painter => painter.StrokePolyline(kept, width, color));
	}

	/// <inheritdoc/>
	public void DrawImage(PixelImage image, RectI source, RectI destination, bool nearest) => _steps.Add(painter => painter.DrawImage(image, source, destination, nearest));

	/// <inheritdoc/>
	public void PushClip(RectI rect) => _steps.Add(painter => painter.PushClip(rect));

	/// <inheritdoc/>
	public void PushOffset(int x, int y) => _steps.Add(painter => painter.PushOffset(x, y));

	/// <inheritdoc/>
	public void PushScale(double scale) => _steps.Add(painter => painter.PushScale(scale));

	/// <inheritdoc/>
	public void PushRotation(double centerX, double centerY, double radians) => _steps.Add(painter => painter.PushRotation(centerX, centerY, radians));

	/// <inheritdoc/>
	public void PushShear(double factor) => _steps.Add(painter => painter.PushShear(factor));

	/// <inheritdoc/>
	public void PushOpacity(double opacity) => _steps.Add(painter => painter.PushOpacity(opacity));

	/// <inheritdoc/>
	public void Pop() => _steps.Add(painter => painter.Pop());

	/// <inheritdoc/>
	public PointI DrawText(string text, FontSpec font, Rgba color, int maxWidth, TextAlign align)
	{
		_steps.Add(painter => painter.DrawText(text, font, color, maxWidth, align));
		return measure.MeasureText(text, font, maxWidth, align);
	}

	/// <inheritdoc/>
	public PointI MeasureText(string text, FontSpec font, int maxWidth, TextAlign align) => measure.MeasureText(text, font, maxWidth, align);

	/// <inheritdoc/>
	public double Advance(int codePoint, FontSpec font) => measure.Advance(codePoint, font);
}

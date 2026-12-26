using System;
using Alpaxis.Forge.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>Shows a menu that reaches beyond its window; the pointer on it works as if it were on that window.</summary>
/// <param name="source">The surface the menu belongs to.</param>
public sealed class OverlaySurface(ForgeSurface source) : Control
{
	private readonly PaintCache _cache = new();
	private Overlay? _shown;

	/// <summary>What it shows.</summary>
	public Overlay? Shown
	{
		get => _shown;
		set
		{
			_shown = value;
			Cursor = source.Cursor;
			InvalidateVisual();
		}
	}

	/// <inheritdoc/>
	public override void Render(DrawingContext context)
	{
		base.Render(context);
		if (_shown is not { } shown)
			return;
		var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
		context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
		using (context.PushClip(new Rect(Bounds.Size)))
		using (context.PushTransform(Matrix.CreateTranslation(-shown.Place.Min.X, -shown.Place.Min.Y) * Matrix.CreateScale(1 / scale, 1 / scale)))
			shown.Picture.Play(new AvaloniaPainter(context, _cache));
		_cache.EndFrame();
	}

	private void Post(PointerKinds kind, PointerEventArgs e, PointerButtons pressed = PointerButtons.None, Vector wheel = default) => source.Post(kind, e, pressed, -wheel.X * 100, -wheel.Y * 100, this, _shown?.Place.Min ?? default);

	/// <inheritdoc/>
	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		Post(PointerKinds.Move, e);
	}

	/// <inheritdoc/>
	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		e.Pointer.Capture(this);
		Post(PointerKinds.Press, e, ForgeSurface.ButtonOf(e.GetCurrentPoint(this)));
	}

	/// <inheritdoc/>
	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		Post(PointerKinds.Release, e);
	}

	/// <inheritdoc/>
	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		Post(PointerKinds.Leave, e);
	}

	/// <inheritdoc/>
	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		Post(PointerKinds.Scroll, e, PointerButtons.None, e.Delta);
	}
}

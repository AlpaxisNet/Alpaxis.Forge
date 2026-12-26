using System;
using System.Collections.Generic;
using Avalonia.Platform.Storage;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The control that runs an immediate-mode screen: every frame it reads the queued input and draws.</summary>
public class ForgeSurface : Control
{
	private readonly InputRouter _router = new();
	private readonly KeyInput _keys = new();
	private readonly PaintCache _cache = new();
	private bool _redrawQueued;
	private IDisposable? _animationTimer;
	private DateTime _animationDue;
	private DateTime _lastInput = DateTime.UtcNow;
	private DateTime _frameStarted;
	private static readonly TimeSpan AnimationPace = TimeSpan.FromSeconds(1.0 / 60);

	/// <summary>Raised with the local paths of files dropped on the surface.</summary>
	public event Action<IReadOnlyList<string>, PointI>? FilesDropped;

	/// <summary>Raised while files are dragged over the control, with the place; null when they left it.</summary>
	public event Action<PointI?>? FilesOver;

	/// <summary>The latest press of a pointer button, for moving the window.</summary>
	public PointerPressedEventArgs? LastPointerPressed { get; private set; }

	/// <summary>The screen drawn each frame.</summary>
	public IForgeScreen? Screen { get; set; }

	/// <summary>The palette in force.</summary>
	public Palette Palette { get; set; } = Palette.Default;

	/// <summary>The sizes of the chrome.</summary>
	public Metrics Metrics { get; set; } = Metrics.Default;

	/// <summary>The translation of stock colours to the colour scheme.</summary>
	public ColorRemap Remap { get; set; } = ColorRemap.None;

	/// <summary>The context of the latest frame, for automation.</summary>
	public UiContext? LastContext { get; private set; }

	/// <summary>Gives the part of the screen that menus can use, in device pixels from the corner of the surface; null keeps them inside.</summary>
	public Func<RectI>? Room { get; set; }

	/// <summary>Gets what reaches beyond the surface after each frame, or null.</summary>
	public Action<Overlay?>? OverlayShown { get; set; }

	private bool _dismisses;

	/// <summary>Closes open menus with the next frame.</summary>
	public void DismissOverlays()
	{
		_dismisses = true;
		RequestFrame();
	}

	/// <summary>Asks for a frame.</summary>
	public void RequestFrame()
	{
		if (_redrawQueued)
			return;
		_redrawQueued = true;
		Dispatcher.UIThread.Post(() =>
		{
			_redrawQueued = false;
			InvalidateVisual();
		}, DispatcherPriority.Render);
	}

	/// <summary>Asks for the next frame of an animation, a while after the last frame began.</summary>
	private void RequestAnimationFrame(TimeSpan after)
	{
		var due = _frameStarted + after;
		var wait = due - DateTime.UtcNow;
		if (wait <= TimeSpan.Zero)
		{
			RequestFrame();
			return;
		}
		if (_animationTimer is not null && _animationDue <= due)
			return;
		_animationTimer?.Dispose();
		_animationDue = due;
		_animationTimer = DispatcherTimer.RunOnce(() =>
		{
			_animationTimer = null;
			RequestFrame();
		}, wait, DispatcherPriority.Render);
	}

	/// <inheritdoc/>
	public override void Render(DrawingContext context)
	{
		base.Render(context);
		_frameStarted = DateTime.UtcNow;
		var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
		var window = RectI.From(0, 0, (int)Math.Ceiling(Bounds.Width * scale), (int)Math.Ceiling(Bounds.Height * scale));
		using (context.PushClip(new Rect(Bounds.Size)))
		using (context.PushTransform(Matrix.CreateScale(1 / scale, 1 / scale)))
		{
			_router.BeginFrame();
			_keys.BeginFrame();
			var painter = new AvaloniaPainter(context, _cache);
			var room = Room?.Invoke() ?? default;
			var frame = new Frame(painter, _router, _keys, DateTime.UtcNow, scale, window) { LastInput = _lastInput, Room = room.IsEmpty ? window : room };
			if (Screen is IThemedScreen themed)
				(Palette, Metrics, Remap) = (themed.Theme, themed.Metrics, themed.Remap);
			var ui = new UiContext(frame, Palette, Metrics, Remap) { DismissesOverlays = _dismisses };
			_dismisses = false;
			Screen?.Draw(ui);
			LastContext = ui;
			Cursor = _router.Cursor == PointerCursor.Grabbing ? HandCursor.At(scale) : new Cursor(Map(_router.Cursor));
			OverlayShown?.Invoke(ui.Overlay);
			_cache.EndFrame();
			if (_keys.ClipboardOut is { } outgoing)
				{
				var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
				if (clipboard is not null)
					_ = Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, outgoing);
			}
			if (_keys.PasteWanted)
				_ = PasteAsync();
			if (_router.HasPending || _keys.HasPending)
				RequestFrame();
			else if (frame.InvalidateRequested)
				RequestAnimationFrame(AnimationPace);
			else if (frame.NextDue is { } due)
				RequestAnimationFrame(due > AnimationPace ? due : AnimationPace);
		}
	}

	/// <summary>Makes the control take the keyboard.</summary>
	public ForgeSurface()
	{
		Focusable = true;
		DragDrop.SetAllowDrop(this, true);
		AddHandler(DragDrop.DragOverEvent, (_, e) =>
		{
			e.DragEffects = DragDropEffects.Copy;
			FilesOver?.Invoke(PlaceOf(e));
		});
		AddHandler(DragDrop.DragLeaveEvent, (_, _) => FilesOver?.Invoke(null));
		AddHandler(DragDrop.DropEvent, (_, e) =>
		{
			var paths = new List<string>();
			foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
			{
				if (item.TryGetLocalPath() is { } path)
					paths.Add(path);
			}
			if (paths.Count > 0)
				FilesDropped?.Invoke(paths, PlaceOf(e));
			else
				FilesOver?.Invoke(null);
		});
	}

	private PointI PlaceOf(DragEventArgs e)
	{
		var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
		var place = e.GetPosition(this);
		return new PointI((int)(place.X * scale), (int)(place.Y * scale));
	}

	/// <inheritdoc/>
	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		_lastInput = DateTime.UtcNow;
		var modifiers = Convert(e.KeyModifiers);
		if ((modifiers & KeyModifiers.Ctrl) != 0 && e.Key == Key.V)
		{
			_keys.PostKey(new KeyEventData("V", true, modifiers));
			_ = PasteAsync();
			RequestFrame();
			e.Handled = true;
			return;
		}
		if (KeyMap.Name(e.Key) is { } name)
		{
			_keys.PostKey(new KeyEventData(name, true, modifiers));
			RequestFrame();
			e.Handled = (modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0 || !(name.Length == 1 || name == KeyNames.Space);
		}
	}

	/// <inheritdoc/>
	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		if (KeyMap.Name(e.Key) is { } name)
		{
			_keys.PostKey(new KeyEventData(name, false, Convert(e.KeyModifiers)));
			RequestFrame();
		}
	}

	/// <inheritdoc/>
	protected override void OnTextInput(TextInputEventArgs e)
	{
		base.OnTextInput(e);
		if (!string.IsNullOrEmpty(e.Text))
		{
			_keys.PostText(e.Text);
			RequestFrame();
			e.Handled = true;
		}
	}

	private static KeyModifiers Convert(Avalonia.Input.KeyModifiers modifiers)
	{
		var result = KeyModifiers.None;
		if ((modifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Meta)) != 0)
			result |= KeyModifiers.Ctrl;
		if ((modifiers & Avalonia.Input.KeyModifiers.Shift) != 0)
			result |= KeyModifiers.Shift;
		if ((modifiers & Avalonia.Input.KeyModifiers.Alt) != 0)
			result |= KeyModifiers.Alt;
		return result;
	}

	private async System.Threading.Tasks.Task PasteAsync()
	{
		var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
		if (clipboard is null)
			return;
		var text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard).ConfigureAwait(true);
		if (!string.IsNullOrEmpty(text))
		{
			_keys.PostPaste(text);
			RequestFrame();
		}
	}

	/// <inheritdoc/>
	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		Post(PointerKinds.Move, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		LastPointerPressed = e;
		e.Pointer.Capture(this);
		Focus();
		Post(PointerKinds.Press, e, ButtonOf(e.GetCurrentPoint(this)), 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		Post(PointerKinds.Release, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		Post(PointerKinds.Leave, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		Post(PointerKinds.Scroll, e, PointerButtons.None, -e.Delta.X * 100, -e.Delta.Y * 100);
	}

	private static StandardCursorType Map(PointerCursor cursor) => cursor switch
	{
		PointerCursor.Pointer => StandardCursorType.Hand,
		PointerCursor.Text => StandardCursorType.Ibeam,
		PointerCursor.ColResize => StandardCursorType.SizeWestEast,
		PointerCursor.RowResize => StandardCursorType.SizeNorthSouth,
		PointerCursor.Crosshair => StandardCursorType.Cross,
		PointerCursor.Move => StandardCursorType.SizeAll,
		PointerCursor.Grab => StandardCursorType.Hand,
		PointerCursor.ResizeNwse => StandardCursorType.TopLeftCorner,
		PointerCursor.ResizeNesw => StandardCursorType.TopRightCorner,
		_ => StandardCursorType.Arrow,
	};

	/// <summary>The button that was pressed.</summary>
	internal static PointerButtons ButtonOf(PointerPoint point) => point.Properties.PointerUpdateKind switch
	{
		PointerUpdateKind.RightButtonPressed => PointerButtons.Secondary,
		PointerUpdateKind.MiddleButtonPressed => PointerButtons.Tertiary,
		_ => PointerButtons.Primary,
	};

	/// <summary>Queues what the pointer did, on this control or on one that shows a part of it.</summary>
	internal void Post(PointerKinds kind, PointerEventArgs e, PointerButtons pressed, double scrollX, double scrollY, Control? part = null, PointI shift = default)
	{
		var on = part ?? this;
		if (kind != PointerKinds.Leave)
			_lastInput = DateTime.UtcNow;
		var scale = TopLevel.GetTopLevel(on)?.RenderScaling ?? 1.0;
		var point = e.GetPosition(on);
		var modifiers = KeyModifiers.None;
		if ((e.KeyModifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Meta)) != 0)
			modifiers |= KeyModifiers.Ctrl;
		if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0)
			modifiers |= KeyModifiers.Shift;
		if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) != 0)
			modifiers |= KeyModifiers.Alt;
		var held = pressed;
		if (held == PointerButtons.None)
		{
			var properties = e.GetCurrentPoint(on).Properties;
			if (properties.IsLeftButtonPressed)
				held |= PointerButtons.Primary;
			if (properties.IsRightButtonPressed)
				held |= PointerButtons.Secondary;
			if (properties.IsMiddleButtonPressed)
				held |= PointerButtons.Tertiary;
		}
		_router.Post(new PointerEventData(kind, point.X * scale + shift.X, point.Y * scale + shift.Y, held, modifiers, scrollX, scrollY));
		RequestFrame();
	}
}

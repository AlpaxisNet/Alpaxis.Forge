using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

namespace Alpaxis.Forge.UI.Tests;

/// <summary>The editor in a window that exists only in memory, used through its pointer and keyboard.</summary>
internal sealed class Studio : IDisposable
{
	private static readonly string? Pictures = Environment.GetEnvironmentVariable("FORGE_TEST_PICTURES");
	private readonly Window _window;
	private readonly ForgeSurface _surface = new();
	private readonly MemoryStorage _memory = new();

	public Studio(IForgeStorage? storage = null, string settings = "{\"tutorials\":[\"forge\",\"explorer\",\"server\",\"sync\",\"players\",\"tileset\",\"apx\",\"apm\",\"apa\",\"editor\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\",\"package\"]}", byte[]? session = null)
	{
		Host = new TestHost(_surface);
		Host.Stored["settings.json"] = System.Text.Encoding.UTF8.GetBytes(settings);
		if (session is not null)
			Host.Stored["session.json"] = session;
		Assets = new AssetCatalog(new EmbeddedAssets());
		Editor = new ForgeEditor(Host, storage ?? _memory, Assets);
		_surface.Screen = Editor;
		_window = new Window { Width = 1500, Height = 900, Content = _surface };
		_window.Show();
		for (var end = DateTime.UtcNow.AddSeconds(10); _surface.LastContext is null && DateTime.UtcNow < end; Thread.Sleep(1))
			Draw();
	}

	public TestHost Host { get; }

	/// <summary>The files of the machine as the editor sees them.</summary>
	public Dictionary<string, byte[]> Files => _memory.Files;

	/// <summary>A real folder that the editor sees besides <see cref="Files"/>.</summary>
	public string RealFolder { get => _memory.Real; set => _memory.Real = value; }

	public AssetCatalog Assets { get; }

	public ForgeEditor Editor { get; }

	public IReadOnlyDictionary<string, RectI> Rects => _surface.LastContext!.DebugRects;

	public Frame LastFrame => _surface.LastContext!.Frame;

	/// <summary>Repaints three times; on a busy computer a repaint can be left out, so it is asked for until it was done.</summary>
	public void Draw()
	{
		for (var frame = 0; frame < 3; frame++)
		{
			var before = _surface.LastContext;
			for (var tries = 0; tries == 0 || (tries < 50 && ReferenceEquals(before, _surface.LastContext)); tries++)
			{
				_surface.InvalidateVisual();
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
	}

	/// <summary>The surface of the main window.</summary>
	public ForgeSurface Surface => _surface;

	public void Resize(int width, int height)
	{
		(_window.Width, _window.Height) = (width, height);
		Draw();
	}

	public async Task WaitAsync(Func<bool> until, string what)
	{
		var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
		while (!until())
		{
			Assert.True(DateTime.UtcNow < end, "Waited for " + what + "; the status is: " + Editor.Status);
			await Task.Delay(15);
			Draw();
		}
		Draw();
	}

	public Task ShownAsync(string rect) => WaitAsync(() => Rects.ContainsKey(rect), rect);

	public void Click(string rect, MouseButton button = MouseButton.Left)
	{
		Draw();
		Assert.True(Rects.TryGetValue(rect, out var place), rect + " is not shown: " + string.Join(", ", Rects.Keys));
		var at = new Point(place.Min.X + Math.Min(40, place.Dx / 2), place.Min.Y + place.Dy / 2);
		_window.MouseMove(at);
		Draw();
		_window.MouseDown(at, button);
		_window.MouseUp(at, button);
		Draw();
	}

	public void Click(Point at)
	{
		_window.MouseMove(at);
		Draw();
		_window.MouseDown(at, MouseButton.Left);
		_window.MouseUp(at, MouseButton.Left);
		Draw();
	}

	/// <summary>Clicks a place while keys are held.</summary>
	public void ClickWith(string rect, RawInputModifiers keys)
	{
		var at = Middle(rect);
		_window.MouseMove(at, keys);
		Draw();
		_window.MouseDown(at, MouseButton.Left, keys);
		_window.MouseUp(at, MouseButton.Left, keys);
		Draw();
	}

	/// <summary>Presses on a place and moves to another one with a frame after each step; the button stays down.</summary>
	public void Carry(string from, string to)
	{
		var (start, end) = (Middle(from), Middle(to));
		_window.MouseMove(start);
		Draw();
		_window.MouseDown(start, MouseButton.Left);
		Draw();
		for (var step = 1; step <= 4; step++)
		{
			_window.MouseMove(start + (end - start) * step / 4.0);
			Draw();
		}
	}

	/// <summary>Moves the pointer to a place; a button that is down stays down.</summary>
	public void MoveTo(string rect)
	{
		_window.MouseMove(Middle(rect));
		Draw();
	}

	/// <summary>Moves the pointer to a point.</summary>
	public void HoverAt(Point at)
	{
		_window.MouseMove(at);
		Draw();
	}

	/// <summary>Lets the button go over a place.</summary>
	public void LetGo(string over)
	{
		_window.MouseUp(Middle(over), MouseButton.Left);
		Draw();
	}

	private Point Middle(string rect)
	{
		Draw();
		Assert.True(Rects.TryGetValue(rect, out var place), rect + " is not shown: " + string.Join(", ", Rects.Keys));
		return new Point(place.Min.X + Math.Min(60, place.Dx / 2), place.Min.Y + place.Dy / 2);
	}

	/// <summary>Clicks an entry of the menu that is open.</summary>
	public void ClickMenu(int index, int count)
	{
		Draw();
		var place = Rects["popupMenu.menu"];
		var at = new Point(place.Min.X + 40, place.Min.Y + place.Dy * (index + 0.5) / count);
		_window.MouseMove(at);
		Draw();
		_window.MouseDown(at, MouseButton.Left);
		_window.MouseUp(at, MouseButton.Left);
		Draw();
	}

	/// <summary>Drags from one point of the window to another.</summary>
	public void Drag(Point from, Point to, MouseButton button = MouseButton.Left)
	{
		Draw();
		_window.MouseMove(from);
		_window.MouseDown(from, button);
		Draw();
		_window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
		Draw();
		_window.MouseMove(to);
		Draw();
		_window.MouseUp(to, button);
		Draw();
	}

	/// <summary>Drags from the middle of a place in several moves that all arrive before the next frame.</summary>
	public void Drag(string rect, int fromTop, int down)
	{
		Draw();
		var place = Rects[rect];
		var at = new Point(place.Min.X + place.Dx / 2, place.Min.Y + fromTop);
		_window.MouseMove(at);
		Draw();
		_window.MouseDown(at, MouseButton.Left);
		Draw();
		for (var step = 1; step <= 10; step++)
			_window.MouseMove(at + new Point(0, down * step / 10.0));
		Draw();
		_window.MouseUp(at + new Point(0, down), MouseButton.Left);
		Draw();
	}

	public void Wheel(string rect, int steps, RawInputModifiers held = RawInputModifiers.None, int frames = 2)
	{
		var area = Rects[rect];
		var at = new Point((area.Min.X + area.Max.X) / 2, (area.Min.Y + area.Max.Y) / 2);
		_window.MouseMove(at);
		Draw();
		for (var step = 0; step < Math.Abs(steps); step++)
			_window.MouseWheel(at, new Vector(0, steps > 0 ? -1 : 1), held);
		for (var frame = 0; frame < frames; frame++)
			Draw();
	}

	public void Open(string rect)
	{
		Click(rect);
		var place = Rects[rect];
		var at = new Point(place.Min.X + Math.Min(40, place.Dx / 2), place.Min.Y + place.Dy / 2);
		_window.MouseDown(at, MouseButton.Left);
		_window.MouseUp(at, MouseButton.Left);
		Draw();
	}

	public void Type(string text)
	{
		_window.KeyTextInput(text);
		Draw();
	}

	public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
	{
		_window.KeyPressQwerty(key, modifiers);
		_window.KeyReleaseQwerty(key, modifiers);
		Draw();
	}

	/// <summary>Presses a key and keeps it down.</summary>
	public void Hold(PhysicalKey key)
	{
		_window.KeyPressQwerty(key, RawInputModifiers.None);
		Draw();
	}

	/// <summary>Types keys as a keyboard does, a key and its text for every letter; all of them before the next repaint, or each with its own.</summary>
	public void Keys(string keys, bool apart = false)
	{
		foreach (var key in keys)
		{
			var (name, modifiers) = key switch
			{
				'\u001b' => (PhysicalKey.Escape, RawInputModifiers.None),
				'\r' => (PhysicalKey.Enter, RawInputModifiers.None),
				'\b' => (PhysicalKey.Backspace, RawInputModifiers.None),
				'\u0016' => (PhysicalKey.V, RawInputModifiers.Control),
				_ when char.IsAsciiLetter(key) => (Enum.Parse<PhysicalKey>(char.ToUpperInvariant(key).ToString()), char.IsAsciiLetterUpper(key) ? RawInputModifiers.Shift : RawInputModifiers.None),
				_ when char.IsAsciiDigit(key) => (Enum.Parse<PhysicalKey>("Digit" + key), RawInputModifiers.None),
				_ => (PhysicalKey.None, RawInputModifiers.None),
			};
			if (name != PhysicalKey.None)
			{
				_window.KeyPressQwerty(name, modifiers);
				_window.KeyReleaseQwerty(name, modifiers);
			}
			if (!char.IsControl(key))
				_window.KeyTextInput(key.ToString());
			if (apart)
				Draw();
		}
		Draw();
	}

	public Task SetClipboardAsync(string text) => Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(_window.Clipboard!, text);

	public Task<string?> ClipboardAsync() => Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(_window.Clipboard!);

	/// <summary>The mean brightness of a strip of the window, from 0 to 255.</summary>
	public double Light(RectI strip)
	{
		Draw();
		using var frame = _window.CaptureRenderedFrame()!;
		using var pixels = frame.Lock();
		var (row, sum) = (new byte[strip.Dx * 4], 0.0);
		for (var y = strip.Min.Y; y < strip.Max.Y; y++)
		{
			System.Runtime.InteropServices.Marshal.Copy(pixels.Address + y * pixels.RowBytes + strip.Min.X * 4, row, 0, row.Length);
			sum += row.Where((_, index) => index % 4 != 3).Sum(value => value);
		}
		return sum / (strip.Dx * strip.Dy * 3);
	}

	public void Picture(string name)
	{
		if (string.IsNullOrEmpty(Pictures))
			return;
		Draw();
		using var frame = _window.CaptureRenderedFrame();
		frame?.Save(Path.Combine(Pictures, name + ".png"));
	}

	/// <summary>Saves what another window shows.</summary>
	public static void Picture(Window window, string name)
	{
		if (string.IsNullOrEmpty(Pictures))
			return;
		using var frame = window.CaptureRenderedFrame();
		frame?.Save(Path.Combine(Pictures, name + ".png"));
	}

	/// <summary>Moves a held button to a place and lets it go.</summary>
	public void Release(string rect)
	{
		var at = Middle(rect);
		_window.MouseMove(at);
		Draw();
		_window.MouseUp(at, MouseButton.Left);
		Draw();
	}

	public void Dispose()
	{
		Editor.Disconnect();
		_window.Close();
		Assets.UseFolders([], [], []);
	}
}

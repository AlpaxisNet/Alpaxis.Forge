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

	public Studio(IForgeStorage? storage = null, string settings = "{\"tutorials\":[\"forge\",\"level\",\"script\",\"gani\",\"mcp\",\"npc\"]}", byte[]? session = null)
	{
		Host = new TestHost(_surface);
		Host.Stored["settings.json"] = System.Text.Encoding.UTF8.GetBytes(settings);
		if (session is not null)
			Host.Stored["session.json"] = session;
		Assets = new AssetCatalog(new EmbeddedAssets());
		Editor = new ForgeEditor(Host, storage ?? new MemoryStorage(), Assets);
		_surface.Screen = Editor;
		_window = new Window { Width = 1500, Height = 900, Content = _surface };
		_window.Show();
		for (var attempt = 0; attempt < 100 && _surface.LastContext is null; attempt++)
			Draw();
	}

	public TestHost Host { get; }

	public AssetCatalog Assets { get; }

	public ForgeEditor Editor { get; }

	public IReadOnlyDictionary<string, RectI> Rects => _surface.LastContext!.DebugRects;

	public void Draw()
	{
		for (var frame = 0; frame < 3; frame++)
		{
			_surface.InvalidateVisual();
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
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

	public void Wheel(string rect, int steps)
	{
		var area = Rects[rect];
		var at = new Point((area.Min.X + area.Max.X) / 2, (area.Min.Y + area.Max.Y) / 2);
		_window.MouseMove(at);
		Draw();
		for (var step = 0; step < Math.Abs(steps); step++)
			_window.MouseWheel(at, new Vector(0, steps > 0 ? -1 : 1));
		Draw();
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

	public Task<string?> ClipboardAsync() => Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(_window.Clipboard!);

	public void Picture(string name)
	{
		if (string.IsNullOrEmpty(Pictures))
			return;
		Draw();
		using var frame = _window.CaptureRenderedFrame();
		frame?.Save(Path.Combine(Pictures, name + ".png"));
	}

	public void Dispose()
	{
		Editor.Disconnect();
		_window.Close();
	}
}

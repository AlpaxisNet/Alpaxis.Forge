using Alpaxis.Forge.Mcp;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia.Threading;

namespace Alpaxis.Forge.UI.Tests;

internal sealed class TestHost(ForgeSurface surface) : IForgeHost, IForgeMcpHost
{
	private McpServer? _mcpServer;
	public string McpFolder { get; set; } = "";
	public McpRegistry McpRegistry { get; } = new() { Guard = run => Dispatcher.UIThread.InvokeAsync(run) };
	public McpServer McpServer => _mcpServer ??= new McpServer(new McpOptions { Version = "1.0.0", Emit = McpRegistry.Emit, ConfigDir = McpFolder != "" ? McpFolder : throw new InvalidOperationException("The tests name a folder of their own.") });
	public Dictionary<string, byte[]> Stored { get; } = [];
	public bool Closed { get; private set; }
	public bool DrawsTitleBar => true;
	public string SettingsFolder => "";
	public bool CanCheckForUpdates { get; set; }

	public UpdateOffer? Offer { get; set; }

	public int Installed { get; private set; }
	public string CurrentFolder => "";
	public bool CanChooseFolder => true;
	public bool CanResize { get; set; }
	public byte[]? ReadStore(string name) => Stored.GetValueOrDefault(name);
	public bool WriteStore(string name, byte[]? content)
	{
		if (content is null)
			return Stored.Remove(name);
		Stored[name] = content;
		return true;
	}
	public PickedFile? PickedOne { get; set; }
	public Task<PickedFile?> PickFileAsync(params string[] extensions) => Task.FromResult(PickedOne);
	public List<PickedFile> Picked { get; } = [];
	public Task<IReadOnlyList<PickedFile>> PickFilesAsync() => Task.FromResult<IReadOnlyList<PickedFile>>([.. Picked]);
	public string SaveAs { get; set; } = "";
	public byte[]? Saved { get; private set; }
	public string Suggested { get; private set; } = "";
	public async Task<PickedFile?> SaveFileAsync(string suggestedName, Func<string, Task<byte[]?>> content)
	{
		Suggested = suggestedName;
		Saved = SaveAs == "" ? null : await content(SaveAs).ConfigureAwait(true);
		return Saved is null ? null : new PickedFile(SaveAs, "", Saved);
	}
	public string? Folder { get; set; }
	public string OpenedFolder { get; private set; } = "";
	public Task<string?> PickFolderAsync(Action<string>? report = null) => Task.FromResult(Folder);
	public void OpenFolder(string path) => OpenedFolder = path;
	public List<(string Path, string Command)> OpenedFiles { get; } = [];
	public Task OpenFileAsync(string path, IReadOnlyList<string> command)
	{
		OpenedFiles.Add((path, string.Join('|', command)));
		return Task.CompletedTask;
	}
	public bool HasGlobalHotkey => true;
	public TrayContent? Tray { get; private set; }
	public int Raised { get; private set; }
	public void ShowTray(TrayContent? content) => Tray = content;

	public bool HasTray { get; set; }

	/// <summary>How often the program was hidden.</summary>
	public int Hidden { get; private set; }

	public void HideToTray(bool icon = false) => Hidden++;
	public void ShowWindow() => Raised++;
	public List<string> Hotkeys { get; } = [];
	public string TakenHotkey { get; set; } = "";
	public Task<string> UseGlobalHotkeyAsync(string keys)
	{
		Hotkeys.Add(keys);
		return Task.FromResult(keys != "" && keys == TakenHotkey ? "another program uses it" : "");
	}
	public List<string> OpenedLinks { get; } = [];
	public Task OpenLinkAsync(Uri address, IReadOnlyList<string> browsers)
	{
		OpenedLinks.Add(address.AbsoluteUri);
		return Task.CompletedTask;
	}
	public Task<UpdateOffer?> CheckForUpdateAsync() => Task.FromResult(Offer);
	public Task InstallUpdateAsync()
	{
		Installed++;
		return Task.CompletedTask;
	}
	public Task<string> RegisterFileAssociationsAsync() => Task.FromResult("");
	public string Title { get; private set; } = "";
	public void SetTitle(string title)
	{
		Title = title;
		surface.RequestFrame();
	}
	public void Minimize() => surface.RequestFrame();
	public void ToggleMaximize() => surface.RequestFrame();
	public void Close() => Closed = true;
	public void RequestFrame()
	{
		surface.RequestFrame();
		foreach (var window in Windows)
			window.RequestFrame();
	}
	public bool CanOpenWindows { get; set; }
	public List<TestWindow> Windows { get; } = [];
	public IForgeScreen? Dragged { get; private set; }
	public (Geometry.PointI Place, Geometry.PointI Size) DraggedAt { get; private set; }
	public IForgeWindow OpenWindow(WindowContent content)
	{
		TestWindow? window = null;
		window = new TestWindow(content with { Closed = () =>
		{
			Windows.Remove(window!);
			content.Closed();
		} });
		Windows.Add(window);
		return window;
	}
	public void ShowDragged(IForgeScreen? screen, Geometry.PointI place, Geometry.PointI size) => (Dragged, DraggedAt) = (screen, (place, size));
	public Geometry.PointI Place { get; set; }
	public Geometry.RectI Placed { get; private set; }
	public void PlaceWindow(Geometry.RectI place) => Placed = place;
	public void FitWindow(bool small, int width, int height) => Dispatcher.UIThread.Post(() =>
	{
		if (Avalonia.Controls.TopLevel.GetTopLevel(surface) is Avalonia.Controls.Window window)
			(window.Width, window.Height) = !small ? (1500, 900) : width > 0 ? (width, height) : (760, 500);
		surface.RequestFrame();
	});
	public void BeginMove() => surface.RequestFrame();
	public void PlaySound(byte[] wav, double rate) => surface.RequestFrame();
	public Task<byte[]> FetchAsync(string url) => throw new InvalidOperationException("The tests use no web address.");
	public Task<byte[]> EncodeVideoAsync(string format, IReadOnlyList<byte[]> frames, int frameRate, IReadOnlyList<VideoSound> sounds) => throw new InvalidOperationException("The tests make no videos.");
}

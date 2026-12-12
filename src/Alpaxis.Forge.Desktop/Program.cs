using System;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Data;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Alpaxis.Forge.Desktop;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args) => AppBuilder.Configure<DesktopApp>().UsePlatformDetect().UseForgeFonts().StartWithClassicDesktopLifetime(args);
}

internal sealed class DesktopApp : ForgeApplication
{
	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			var surface = new ForgeSurface();
			var window = new Window { Title = "Alpaxis Forge", Width = 1280, Height = 800, MinWidth = 900, MinHeight = 600, Content = surface, WindowDecorations = WindowDecorations.None };
			var host = new DesktopHost(window, surface);
			var catalog = new AssetCatalog(new EmbeddedAssets());
			var editor = new ForgeEditor(host, new FileSystemStorage(), catalog);
			surface.Screen = editor;
			desktop.MainWindow = window;
		}
		base.OnFrameworkInitializationCompleted();
	}
}

internal sealed class DesktopHost(Window window, ForgeSurface surface) : IForgeHost
{
	public bool DrawsTitleBar => true;

	public bool CanCheckForUpdates => false;

	public string SettingsFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AlpaxisForge");

	public byte[]? ReadStore(string name)
	{
		var path = System.IO.Path.Combine(SettingsFolder, name);
		return System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
	}

	public bool WriteStore(string name, byte[]? content)
	{
		try
		{
			var path = System.IO.Path.Combine(SettingsFolder, name);
			if (content is null)
			{
				System.IO.File.Delete(path);
				return true;
			}
			System.IO.Directory.CreateDirectory(SettingsFolder);
			System.IO.File.WriteAllBytes(path, content);
			return true;
		}
		catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	public string CurrentFolder => Environment.CurrentDirectory;

	public async System.Threading.Tasks.Task<string?> PickFolderAsync()
	{
		var folders = await window.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false }).ConfigureAwait(true);
		return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
	}

	public async System.Threading.Tasks.Task<PickedFile?> SaveFileAsync(string suggestedName, byte[] content)
	{
		var file = await window.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { SuggestedFileName = suggestedName }).ConfigureAwait(true);
		if (file is null)
			return null;
		await using (var stream = await file.OpenWriteAsync().ConfigureAwait(true))
		{
			stream.SetLength(0);
			await stream.WriteAsync(content).ConfigureAwait(true);
		}
		return new PickedFile(file.Name, file.TryGetLocalPath() ?? "", content);
	}

	public async System.Threading.Tasks.Task<PickedFile?> PickFileAsync(params string[] extensions)
	{
		var options = new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Files") { Patterns = [.. System.Linq.Enumerable.Select(extensions, extension => "*" + extension)] }] };
		var files = await window.StorageProvider.OpenFilePickerAsync(options).ConfigureAwait(true);
		if (files.Count == 0)
			return null;
		await using var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
		using var memory = new System.IO.MemoryStream();
		await stream.CopyToAsync(memory).ConfigureAwait(true);
		return new PickedFile(files[0].Name, files[0].TryGetLocalPath() ?? "", memory.ToArray());
	}

	public void SetTitle(string title) => window.Title = title;

	public void Minimize() => window.WindowState = WindowState.Minimized;

	public void ToggleMaximize() => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

	public void Close() => window.Close();

	public bool CanResize => window.WindowState == WindowState.Normal;

	public void ResizeWindow(int width, int height)
	{
		var scale = window.RenderScaling;
		window.Width = width / scale;
		window.Height = height / scale;
	}

	public void BeginMove() => window.BeginMoveDrag(surface.LastPointerPressed!);

	public void PlaySound(string name)
	{
	}

	public void RequestFrame() => Dispatcher.UIThread.Post(surface.RequestFrame);
}

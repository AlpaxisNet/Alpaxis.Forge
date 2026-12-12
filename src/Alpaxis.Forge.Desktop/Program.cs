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
			var editor = new ForgeEditor(host, new FolderStorage(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), catalog);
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

	public void SetTitle(string title) => window.Title = title;

	public void Minimize() => window.WindowState = WindowState.Minimized;

	public void ToggleMaximize() => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

	public void Close() => window.Close();

	public void BeginMove() => window.BeginMoveDrag(surface.LastPointerPressed!);

	public void RequestFrame() => Dispatcher.UIThread.Post(surface.RequestFrame);
}

using System;
using Alpaxis.Forge.Storage;
using Alpaxis.Forge.UI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Alpaxis.Forge.Desktop;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args) => AppBuilder.Configure<DesktopApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

internal sealed class DesktopApp : ForgeApp
{
	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
			desktop.MainWindow = new Window { Title = "Alpaxis Forge", Width = 1280, Height = 800, Content = new ForgeView(new FolderStorage(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))) };
		base.OnFrameworkInitializationCompleted();
	}
}

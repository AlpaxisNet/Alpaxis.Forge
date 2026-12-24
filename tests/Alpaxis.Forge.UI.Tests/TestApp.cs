using Alpaxis.Forge.UI;
using Alpaxis.Forge.UI.Tests;
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Alpaxis.Forge.UI.Tests;

public sealed class TestApp : Application
{
	public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseForgeFonts();
}

using Alpaxis.Forge.Protocol.Testing;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task An_extension_adds_buttons_to_scripts_and_writes_to_its_tab()
	{
		var place = FakeExtension.Write(Path.Combine(_folder, "extensions"));
		await OpenWeaponAsync("-Shop", "function onCreated() {\n}\n");
		OpenSettings("Script");
		_studio.Wheel("settings.panel", 60);
		_studio.Picture("290-extension-settings");
		_studio.Click("settings.button:extensions");
		Assert.False(_studio.Editor.ShowSettings);
		_studio.Click("extensions.on");
		await _studio.ShownAsync("extension.on:helper");
		Assert.DoesNotContain("extension.press:helper/format", _studio.Rects.Keys);
		_studio.Click("extension.on:helper");
		await _studio.WaitAsync(() => _studio.Editor.Extensions[0].Lines.Count == 2, "the greeting");
		_studio.Picture("291-extensions");
		_studio.Click("extension:helper", MouseButton.Right);
		_studio.Picture("292-extension-menu");
		_studio.Click("menu:Details");
		_studio.Picture("293-extension-details");
		_studio.Click("float.close:extension.details:helper");
		_studio.Click("float.close:extensions");
		_studio.Click("extension.press:helper/lint");
		await _studio.WaitAsync(() => File.Exists(Path.Combine(place, "seen")), "the button");
		await _studio.WaitAsync(() => _studio.Editor.Extensions[0].Lines.Count == 3, "the answer");
		_studio.Picture("294-extension-tab");
		Assert.Contains("\"windowId\":\"weapons:-Shop\"", File.ReadAllText(Path.Combine(place, "seen")), StringComparison.Ordinal);
		_studio.Click("output.close:Script Helper");
		Assert.False(_studio.Editor.Extensions[0].InTab);
		_studio.Click("extension.press:helper/format");
		await _studio.WaitAsync(() => _studio.Editor.Status == "Script Helper: pressed", "the answer in the status bar");
		_studio.Editor.EndExtensions();
		Assert.True(File.Exists(Path.Combine(place, "stopped")));
		Assert.Equal("helper 1 0\n", File.ReadAllText(Path.Combine(_folder, "extensions.state")));
	}
}

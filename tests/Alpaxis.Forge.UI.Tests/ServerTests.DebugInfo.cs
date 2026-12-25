using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task The_menu_of_a_server_tab_shows_the_debug_information()
	{
		await ConnectAsync();
		await _studio.WaitAsync(() => _nc.Logins.Count > 0, "the NPC server");
		_studio.Click("server.tab:Test Land", MouseButton.Right);
		_studio.Click("menu:Debug Information");
		_studio.Picture("280-debug-information");
		_studio.Click("text:debuginfo");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		var text = await _studio.ClipboardAsync();
		Assert.Contains("[Server]\nName = Test Land\nAddress = " + _game.Host + ":" + _game.Port + "\n", text, StringComparison.Ordinal);
		Assert.Contains("Account = Staff\n", text, StringComparison.Ordinal);
		Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
	}
}

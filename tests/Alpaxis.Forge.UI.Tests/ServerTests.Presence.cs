using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task Closing_the_player_list_makes_the_account_away_until_it_is_open_again()
	{
		var client = await OpenPlayersAsync();
		var server = _studio.Editor.Connections[0];
		_studio.Click("explorer.players");
		await _studio.ShownAsync("panel:players");
		_studio.Click("tab.close:" + _studio.Editor.Active);
		await client.WaitForPacketAsync(ClientPacketId.PlayerProps, packet => packet.Payload is [(byte)'U', 33]);
		Assert.Equal(1, server.Status);
		_studio.Click("explorer.players");
		await _studio.WaitAsync(() => server.Status == 0, "the account to be online");
		await server.SetStatusAsync(2);
		_studio.Click("tab.close:" + _studio.Editor.Active);
		Assert.Equal(2, server.Status);
		await server.SetStatusAsync(0);
		_studio.Click("explorer.players");
		_studio.Click("tab.close:" + _studio.Editor.Active);
		Assert.Equal(1, server.Status);
		OpenSettings("Server");
		_studio.Click("settings.option:attachaway");
		_studio.Click("settingsOK");
		await _studio.WaitAsync(() => server.Status == 0, "the account to be online");
		_studio.Click("explorer.players");
		_studio.Click("tab.close:" + _studio.Editor.Active);
		Assert.Equal(0, server.Status);
	}

	[AvaloniaFact]
	public async Task The_keys_that_show_the_window_are_recorded_in_the_settings()
	{
		await ConnectAsync();
		OpenSettings("Server");
		for (var turn = 0; turn < 20 && !_studio.Rects.ContainsKey("settings.button:globalhotkey:Record..."); turn++)
			_studio.Wheel("settings.panel", 60);
		_studio.Wheel("settings.panel", 600);
		_studio.Click("settings.button:globalhotkey:Record...");
		_studio.Press(PhysicalKey.K);
		_studio.Picture("310-hotkey-refused");
		_studio.Press(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Alt);
		_studio.Picture("311-hotkey");
		_studio.Host.TakenHotkey = "Ctrl+Alt+K";
		_studio.Click("settingsOK");
		await _studio.WaitAsync(() => _studio.Host.Hotkeys.Count == 1, "the keys to be used");
		Assert.Equal(["Ctrl+Alt+K"], _studio.Host.Hotkeys);
		_studio.Picture("312-hotkey-taken");
	}
}

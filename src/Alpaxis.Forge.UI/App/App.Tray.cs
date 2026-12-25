using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string Text, Palette? Look) _trayShown = ("", null);

	/// <summary>Keeps the icon beside the clock in step with the servers; it is there while one has a tab.</summary>
	private void UpdateTray()
	{
		if (_servers.Count == 0)
		{
			if (_trayShown.Text != "")
				Host.ShowTray(null);
			_trayShown = ("", null);
			return;
		}
		var waits = _servers.Any(tab => tab.Connection.Conversations.Any(talk => talk.Unread > 0));
		var items = new List<TrayItem> { new("Open", Host.ShowWindow) };
		if (waits)
			items.Add(new("Latest Private Message", OpenWaitingTalk));
		items.Add(new("", null));
		foreach (var name in ServerNames)
		{
			var label = name + (ServerNamed(name) is { IsOpen: true } ? "" : " (disconnected)");
			items.Add(new(label, () => FromTray(name, ShowServer)));
			items.Add(new("Disconnect from " + name, () => FromTray(name, AskToClose)));
		}
		items.Add(new("", null));
		if (Host.CanCheckForUpdates)
			items.Add(new("Check for Updates", () => FromTray(() => CheckUpdate(true, TimeSpan.Zero))));
		items.Add(new("Quit", () => FromTray(CloseProgram)));
		var hint = Server is { IsOpen: true } server ? server.Name + ": " + server.Session.Players.Count.ToString(CultureInfo.InvariantCulture) + (server.Session.Players.Count == 1 ? " player" : " players") : "Alpaxis Forge";
		var shown = (string.Join('\n', items.Select(item => item.Text).Prepend(hint)), _theme);
		if (shown == _trayShown)
			return;
		_trayShown = shown;
		Host.ShowTray(new TrayContent(hint, waits ? OpenWaitingTalk : null, items, _theme));
	}

	/// <summary>Brings the window to the front and does something there.</summary>
	private void FromTray(Action act)
	{
		Host.ShowWindow();
		act();
		Host.RequestFrame();
	}

	/// <summary>Brings the window to the front and does something with the tab of a server, unless it is gone.</summary>
	private void FromTray(string name, Action<ServerTab> act) => FromTray(() =>
	{
		if (TabNamed(name) is { } tab)
			act(tab);
	});

	/// <summary>Opens the conversation with the latest message that was not read, that of the shown server first.</summary>
	private void OpenWaitingTalk() => FromTray(() =>
	{
		foreach (var tab in _servers.OrderByDescending(tab => tab == _tab))
			if (tab.Connection.Conversations.LastOrDefault(talk => talk.Unread > 0) is { } talk)
			{
				ShowServer(tab);
				OpenTalk(tab.Connection, talk);
				break;
			}
	});
}

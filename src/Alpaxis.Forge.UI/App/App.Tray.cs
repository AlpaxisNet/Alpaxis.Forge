using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	private (string Text, Palette? Look) _trayShown = ("", null);

	/// <summary>Keeps the icon beside the clock in step with the servers; it is there from the first frame on, also without a server.</summary>
	private void UpdateTray()
	{
		var waits = _servers.Any(tab => tab.Connection.Conversations.Any(talk => talk.Unread > 0));
		var items = new List<TrayItem> { new("Open", Host.ShowWindow) };
		if (Host.HasTray)
			items.Add(new("Hide", () =>
			{
				SaveSession();
				Host.HideToTray(true);
			}));
		if (_servers.Count == 0 || Server is { HasScripts: true })
			items.Add(new("Server List", () => FromTray(() =>
			{
				CloseModals();
				OpenSignIn();
			})));
		if (_servers.Count > 0)
			items.Add(new("Sign out", () => InTray(_tab?.Name ?? "", AskToClose)));
		if (waits)
			items.Add(new("Latest Private Message", OpenWaitingTalk));
		items.Add(new("", null));
		foreach (var name in ServerNames)
		{
			var label = name + (ServerNamed(name) is { IsOpen: true } ? "" : " (disconnected)");
			items.Add(new(label, () => FromTray(name, ShowServer), name == _tab?.Name));
			items.Add(new("Sign out " + label, () => InTray(name, AskToClose)));
		}
		if (Host.CanCheckForUpdates)
			items.Add(new("Check for Updates", () => FromTray(() => CheckUpdate(true, TimeSpan.Zero))));
		if (items[^1].Text != "")
			items.Add(new("", null));
		items.Add(new("Quit", () => InTray(CloseProgram)));
		var hint = Server is { IsOpen: true } server ? server.Name + ": " + server.Session.Players.Count.ToString(CultureInfo.InvariantCulture) + (server.Session.Players.Count == 1 ? " player" : " players") : "Alpaxis Forge";
		var shown = (string.Join('\n', items.Select(item => item.Text + (item.Marked == true ? "\t" : "")).Prepend(hint)), _theme);
		if (shown == _trayShown)
			return;
		_trayShown = shown;
		Host.ShowTray(new TrayContent(hint, waits ? OpenWaitingTalk : null, items, _theme));
	}

	/// <summary>Hides the program instead of closing it when the option for being connected or for not being connected says so; true when it was hidden.</summary>
	public bool HideInstead()
	{
		if (!Host.HasTray || !Shared.On(_servers.Any(tab => tab.Connection.IsOpen) ? "closetotray" : "closetotrayalone"))
			return false;
		SaveSession();
		Host.HideToTray();
		return true;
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

	/// <summary>Does something without the window, which comes to the front only when there is a question to answer.</summary>
	private void InTray(Action act)
	{
		act();
		if (KeysHeld)
			Host.ShowWindow();
		Host.RequestFrame();
	}

	/// <summary>Does something with the tab of a server without the window, unless the tab is gone.</summary>
	private void InTray(string name, Action<ServerTab> act) => InTray(() =>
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

using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Protocol.Testing;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private void Enter(string line)
	{
		_studio.Click("output.command");
		_studio.Type(line);
		_studio.Press(PhysicalKey.Enter);
	}

	[AvaloniaFact]
	public async Task The_output_links_to_pages_files_and_scripts()
	{
		var accepted = new TaskCompletionSource<FakeConnection>();
		var welcome = _game.OnLoggedIn!;
		_game.OnLoggedIn = async connection =>
		{
			await welcome(connection);
			accepted.TrySetResult(connection);
		};
		await ConnectAsync();
		var server = await accepted.Task;
		await FakeGameServer.SendRcChatAsync(server, "Bob: the plan is on https://example.org/plan, read it before the meeting");
		await _studio.ShownAsync("link:https://example.org/plan");
		_studio.MoveTo("link:https://example.org/plan");
		_studio.Picture("300-output-link");
		_studio.Click("link:https://example.org/plan");
		Assert.Equal(["https://example.org/plan"], _studio.Host.OpenedLinks);
		_studio.Click("link:https://example.org/plan", MouseButton.Right);
		_studio.Picture("301-output-link-menu");
		_studio.Click("menu:Copy Link");
		Assert.Equal("https://example.org/plan", await _studio.ClipboardAsync());

		Enter("/find *.txt");
		await FakeGameServer.SendRcChatAsync(server, "Server: File found (*.txt): config/options.txt [config]");
		await FakeGameServer.SendRcChatAsync(server, "Server: File found (*.txt): levels/notes.txt [level]");
		await _studio.ShownAsync("link:levels/notes.txt");
		Assert.Contains("output.tab:Find Results", _studio.Rects.Keys);
		_studio.Picture("302-find-results");
		_studio.Click("link:levels/notes.txt");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "notes.txt"), "the found file");
		_studio.Click("output.clear");
		Assert.DoesNotContain("output.tab:Find Results", _studio.Rects.Keys);
		Assert.Contains(_studio.Editor.Output, line => line.Text.StartsWith("Bob: ", StringComparison.Ordinal));

		await _nc.Connections[^1].SendTextAsync(ServerPacketId.RcChat, "Script compiler output for Weapon -Shop:");
		await _nc.Connections[^1].SendTextAsync(ServerPacketId.RcChat, "error: malformed input at line 2: triggerserver(\"weapon\", this.name, \"buy\");");
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text.StartsWith("error: ", StringComparison.Ordinal)), "the error");
		_studio.Picture("303-script-error");
		_studio.Click("link:-Shop");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "-Shop"), "the script");
		Assert.Equal("  triggerserver(\"weapon\", this.name, \"buy\");", Script.Editor.Editor.SelectedText);
	}

	[AvaloniaFact]
	public async Task Commands_and_players_are_proposed_while_typing()
	{
		await ConnectAsync();
		_studio.Click("output.command");
		_studio.Type("/open");
		await _studio.ShownAsync("proposals");
		_studio.Picture("304-proposals");
		_studio.Press(PhysicalKey.ArrowUp);
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("/openrights ", _studio.Editor.CommandLine);
		await _studio.ShownAsync("proposal:Ann");
		_studio.Picture("305-proposed-players");
		_studio.Click("proposal:Ann");
		Assert.Equal("/openrights Ann ", _studio.Editor.CommandLine);
		Assert.DoesNotContain("proposals", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("", _studio.Editor.CommandLine);
		await _game.Connections[^1].WaitForPacketAsync(ClientPacketId.RcChat, packet => packet.Text == "/openrights Ann");

		_studio.Type("/clear");
		_studio.Press(PhysicalKey.Tab);
		Assert.Equal("/clear", _studio.Editor.CommandLine);
		_studio.Press(PhysicalKey.Tab);
		Assert.Equal("/clear all", _studio.Editor.CommandLine);
		_studio.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
		Assert.Equal("/clear", _studio.Editor.CommandLine);
		_studio.Press(PhysicalKey.Escape);
		Assert.DoesNotContain("proposals", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Enter);
		_studio.Draw();
		Assert.Equal("", string.Join('|', _studio.Editor.Output.Where(line => line.Source != Alpaxis.Forge.Remote.OutputSource.Files).Select(line => line.Source + ":" + line.Text)));

		Enter("/rchelp");
		Assert.Contains(_studio.Editor.Output, line => line.Text.StartsWith("/reconnect", StringComparison.Ordinal));
		Enter("/scripthelp2 guiwindow");
		Assert.Contains(_studio.Editor.Output, line => line.Text.StartsWith("GuiWindowCtrl", StringComparison.Ordinal));
		_studio.Picture("306-own-commands");
		var logins = _game.Logins.Count;
		Enter("/reconnect");
		await _studio.WaitAsync(() => _game.Logins.Count == logins + 1, "the new connection");
		await _studio.ShownAsync("explorer:Weapons");
	}
}

using Alpaxis.Forge.Editing;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task<FakeConnection> OpenPlayersAsync()
	{
		await ConnectAsync();
		var client = _game.Connections[^1];
		await client.SendTextAsync(ServerPacketId.StatusList, "online,away,dnd,rping");
		await FakeGameServer.SendAddPlayerAsync(client, 4, "Bob", "Bob the Builder", "start.nw", 1);
		_studio.Click("explorer:Players");
		await _studio.ShownAsync("explorer:Bob");
		return client;
	}

	[AvaloniaFact]
	public async Task People_on_RC_have_no_level_and_are_listed_apart_from_the_players()
	{
		var client = await OpenPlayersAsync();
		await FakeGameServer.SendAddPlayerAsync(client, 5, "Zin", "Zin", "town.nw", 1);
		await FakeGameServer.SendAddPlayerAsync(client, 6, "Zin", "Zin", "", 1);
		await _studio.ShownAsync("explorer:Zin");
		var players = _studio.Rects["explorer:Players"];
		Assert.True(_studio.Rects["explorer:Zin"].Min.Y > players.Max.Y);
		_studio.Click("explorer:Staff");
		await _studio.WaitAsync(() => _studio.Rects["explorer:Players"].Min.Y > players.Min.Y, "the staff");
		Assert.Equal(players.Min.Y + players.Dy, _studio.Rects["explorer:Players"].Min.Y);
		_studio.Picture("98-staff-and-players");
	}

	[AvaloniaFact]
	public async Task A_double_click_opens_a_conversation_that_answers_with_enter()
	{
		var client = await OpenPlayersAsync();
		_studio.Open("explorer:Ann");
		await _studio.ShownAsync("float:talk:Ann");
		_studio.Type("hello Ann");
		_studio.Press(PhysicalKey.Enter, RawInputModifiers.Control);
		_studio.Type("are you there?");
		_studio.Picture("93-conversation-reply");
		_studio.Press(PhysicalKey.Enter);
		var sent = await client.WaitForPacketAsync(ClientPacketId.PrivateMessage);
		Assert.Contains("hello Ann", sent.Text, StringComparison.Ordinal);
		Assert.Contains("are you there?", sent.Text, StringComparison.Ordinal);
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "Yes, I am here and I have been waiting for a while to tell you about the new castle in the north.");
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "come and see it");
		var server = _studio.Editor.Connections[0];
		await _studio.WaitAsync(() => server.Conversations[0].Lines.Count == 4, "the answers");
		_studio.Picture("94-conversation");
		Assert.False(_studio.Rects.ContainsKey("output.mail"));
		Assert.DoesNotContain(server.Output, line => line.Alert);
		_studio.Click("talk.history:Ann");
		await _studio.ShownAsync("text:history:Ann");
		_studio.Click("text.search:history:Ann");
		_studio.Type("castle");
		_studio.Press(PhysicalKey.Enter);
		_studio.Picture("95-message-history");
		_studio.Click("float.close:history:Ann");
		Assert.False(_studio.Rects.ContainsKey("text:history:Ann"));
		var (before, title) = (_studio.Rects["float:talk:Ann"], _studio.Rects["float.title:talk:Ann"]);
		_studio.Drag("float.title:talk:Ann", title.Dy / 2, 40);
		Assert.Equal(before.Min.Y + 40, _studio.Rects["float:talk:Ann"].Min.Y);
		_studio.Drag("float.size:0,1:talk:Ann", 1, 60);
		Assert.Equal(before.Dy + 60, _studio.Rects["float:talk:Ann"].Dy);
		_studio.Click("talk.reply:Ann");
		_studio.Press(PhysicalKey.Escape);
		Assert.False(_studio.Rects.ContainsKey("float:talk:Ann"));
	}

	[AvaloniaFact]
	public async Task Messages_wait_at_the_player_and_in_the_output_until_they_are_read()
	{
		var client = await OpenPlayersAsync();
		await FakeGameServer.SendPrivateMessageAsync(client, 4, "I need help with a level");
		await _studio.ShownAsync("output.mail");
		_studio.Picture("96-new-message");
		await FakeGameServer.SendDeletePlayerAsync(client, 4);
		var server = _studio.Editor.Connections[0];
		await _studio.WaitAsync(() => server.Players.All(player => player.Account != "Bob"), "the player who left");
		Assert.True(_studio.Rects.ContainsKey("explorer:Bob"));
		_studio.Click("output.mail");
		await _studio.ShownAsync("float:talk:Bob");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("output.mail") && !_studio.Rects.ContainsKey("explorer:Bob"), "the message that was read");
		_studio.Type("which one?");
		_studio.Press(PhysicalKey.Enter);
		_studio.Picture("97-player-left");
		Assert.Single(server.Conversations[0].Lines);
		await FakeGameServer.SendAddPlayerAsync(client, 9, "Bob", "Bob the Builder", "start.nw");
		await _studio.ShownAsync("explorer:Bob");
		_studio.Click("talk.send:Bob");
		Assert.Contains("which one?", (await client.WaitForPacketAsync(ClientPacketId.PrivateMessage)).Text, StringComparison.Ordinal);
		await _studio.WaitAsync(() => server.Conversations[0].Lines.Count == 2, "the reply");
		_game.Connections[^1].Close();
		await _studio.ShownAsync("explorer.reconnect");
		_studio.Click("explorer.reconnect");
		await _studio.WaitAsync(() => _studio.Editor.Connections[0] != server, "the new connection");
		Assert.Equal(2, _studio.Editor.Connections[0].Conversations[0].Lines.Count);
		Assert.True(_studio.Rects.ContainsKey("float:talk:Bob"));
	}

	[AvaloniaFact]
	public async Task A_conversation_is_pinned_to_the_tabs_and_stays_open_there()
	{
		var client = await OpenPlayersAsync();
		var server = _studio.Editor.Connections[0];
		_studio.Open("explorer:Ann");
		await _studio.ShownAsync("float:talk:Ann");
		_studio.Type("draft");
		_studio.Click("float.pin:talk:Ann");
		Assert.False(_studio.Rects.ContainsKey("float:talk:Ann"));
		Assert.Equal(["Ann"], Assert.Single(_studio.Editor.PinnedTalks).Value);
		_studio.Type(" more");
		_studio.Picture("190-pinned-conversation");
		_studio.Press(PhysicalKey.Enter);
		Assert.Contains("draft more", (await client.WaitForPacketAsync(ClientPacketId.PrivateMessage)).Text, StringComparison.Ordinal);
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "seen at once");
		await _studio.WaitAsync(() => server.Conversations[0].Lines.Count == 2, "the answer");
		Assert.Equal(0, server.Conversations[0].Unread);
		_studio.Click("output.tab:Output");
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "seen later");
		await _studio.WaitAsync(() => server.Conversations[0].Unread == 1, "the count");
		_studio.Picture("191-pinned-news");
		_studio.Open("explorer:Ann");
		Assert.Equal(0, server.Conversations[0].Unread);
		Assert.False(_studio.Rects.ContainsKey("float:talk:Ann"));
		Assert.True(_studio.Rects.ContainsKey("output.unpin"));
		_studio.Click("output.unpin");
		Assert.True(_studio.Rects.ContainsKey("float:talk:Ann"));
		Assert.Empty(_studio.Editor.PinnedTalks);
	}

	[AvaloniaFact]
	public async Task A_conversation_has_a_window_of_its_own_until_it_is_pinned()
	{
		await OpenPlayersAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Open("explorer:Ann");
		var window = Assert.Single(_studio.Host.Windows);
		window.Draw();
		_studio.Draw();
		Studio.Picture(window.Window, "405-pm-window");
		_studio.Picture("406-main-beside-pm");
		Assert.Contains("float:talk:Ann", window.Rects.Keys);
		Assert.DoesNotContain("float:talk:Ann", _studio.Rects.Keys);
		Assert.StartsWith("PM: Ann", window.Title, StringComparison.Ordinal);
		var tabs = _studio.Rects["output.tab:Output"];
		window.MoveTitle("float.title:talk:Ann", new Geometry.PointI(tabs.Min.X + 60, tabs.Min.Y + 8), false);
		_studio.Draw();
		Assert.Contains("tabs.over", _studio.Rects.Keys);
		_studio.Picture("407-pm-over-tabs");
		Assert.Empty(_studio.Editor.PinnedTalks);
		window.MoveTitle("float.title:talk:Ann", new Geometry.PointI(tabs.Min.X + 60, tabs.Min.Y + 8));
		_studio.Draw();
		window.Draw();
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		Assert.Contains("output.tab:PM:Ann", _studio.Rects.Keys);
		_studio.Click("output.unpin");
		_studio.Draw();
		window = Assert.Single(_studio.Host.Windows);
		window.Click("float.pin:talk:Ann");
		_studio.Draw();
		window.Draw();
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		Assert.Contains("output.tab:PM:Ann", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task The_player_list_goes_from_its_tab_to_a_window_and_back()
	{
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Click("explorer.players");
		Assert.Contains("panel:players", _studio.Rects.Keys);
		var index = _studio.Editor.Active;
		_studio.Click("tab:" + index, MouseButton.Right);
		_studio.Click("menu:Pop Out");
		var window = Assert.Single(_studio.Host.Windows);
		window.Draw();
		_studio.Draw();
		Studio.Picture(window.Window, "408-players-window");
		Assert.DoesNotContain("panel:players", _studio.Rects.Keys);
		var title = window.Rects.Keys.First(name => name.StartsWith("float.title:", StringComparison.Ordinal));
		var tabs = _studio.Rects["output"];
		window.MoveTitle(title, new Geometry.PointI(tabs.Min.X + 60, tabs.Min.Y + 60));
		Assert.Single(_studio.Host.Windows);
		_studio.Editor.AddLevelTab(new LevelDocument(_studio.Assets, _studio.Editor.Art) { Zoom = 2, CenterPending = true });
		_studio.Draw();
		tabs = _studio.Rects["tabs"];
		window.MoveTitle(title, new Geometry.PointI(tabs.Min.X + 60, tabs.Min.Y + 10));
		_studio.Draw();
		window.Draw();
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		Assert.Contains("panel:players", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_conversation_is_dragged_onto_the_tabs_and_out_again()
	{
		await OpenPlayersAsync();
		_studio.Open("explorer:Ann");
		await _studio.ShownAsync("float:talk:Ann");
		_studio.Carry("float.title:talk:Ann", "output.tab:Output");
		_studio.Picture("192-pin-by-dragging");
		Assert.Empty(_studio.Editor.PinnedTalks);
		_studio.LetGo("output.tab:Output");
		Assert.False(_studio.Rects.ContainsKey("float:talk:Ann"));
		Assert.True(_studio.Rects.ContainsKey("output.tab:PM:Ann"));
		_studio.Carry("output.tab:PM:Ann", "explorer:Bob");
		_studio.Picture("193-unpin-by-dragging");
		_studio.LetGo("explorer:Bob");
		Assert.True(_studio.Rects.ContainsKey("float:talk:Ann"));
		Assert.False(_studio.Rects.ContainsKey("output.tab:PM:Ann"));
		_studio.Click("float.pin:talk:Ann");
		_studio.Click("output.close:PM:Ann");
		Assert.False(_studio.Rects.ContainsKey("float:talk:Ann") || _studio.Rects.ContainsKey("output.tab:PM:Ann"));
		Assert.Empty(_studio.Editor.PinnedTalks);
	}
}

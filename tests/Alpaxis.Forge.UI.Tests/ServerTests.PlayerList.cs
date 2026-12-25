using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Text;
using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task The_player_list_shows_staff_players_guilds_and_other_servers()
	{
		var client = await OpenPlayersAsync();
		await FakeGameServer.SendAddPlayerAsync(client, 6, "Zin", "Zin", "", 1);
		_studio.Click("explorer.players");
		await _studio.ShownAsync("players:Zin");
		Assert.True(_studio.Rects["players:Zin"].Min.Y < _studio.Rects["players:Ann"].Min.Y);
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "pmguilds", "Builders", "Knights");
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "pmservers", "Old Town", "Far Land");
		_studio.Picture("112-player-list");
		_studio.Click("players.sort:Account");
		Assert.True(_studio.Rects["players:Bob"].Min.Y < _studio.Rects["players:Ann"].Min.Y);
		_studio.Click("players:Bob");
		_studio.ClickWith("players:Ann", RawInputModifiers.Control);
		_studio.Click("players.mass");
		_studio.Type("Meet at the tavern");
		_studio.Picture("113-mass-message");
		_studio.Click("form.send:message:Mass PM to 2 Players");
		var mass = await client.WaitForPacketAsync(ClientPacketId.PrivateMessage);
		Assert.Contains("Meet at the tavern", mass.Text, StringComparison.Ordinal);
		_studio.Click("players.tab:Guilds");
		await _studio.ShownAsync("players:Knights");
		_studio.Click("players.tab:Servers");
		await _studio.ShownAsync("players:Old Town");
		_studio.Click("players:Old Town");
		await client.WaitForPacketAsync(ClientPacketId.RequestText, packet => packet.Text.Contains("pmserverplayers", StringComparison.Ordinal) && packet.Text.Contains("Old Town", StringComparison.Ordinal));
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "pmserverplayers", "Old Town", "16001\tMara\tMara of the North\tcastle.nw");
		await _studio.ShownAsync("players:Mara");
		_studio.Picture("115-other-server");
		_studio.Open("players:Mara");
		await _studio.ShownAsync("float:talk:Mara");
	}

	[AvaloniaFact]
	public async Task The_status_is_sent_and_a_tool_of_an_agent_keeps_its_answer_out_of_the_windows()
	{
		var client = await OpenPlayersAsync();
		_studio.Click("explorer.players");
		await _studio.ShownAsync("dd:players.status");
		_studio.Click("dd:players.status");
		_studio.Picture("114-player-status");
		await _studio.Editor.Connections[0].SetStatusAsync(2);
		await client.WaitForPacketAsync(ClientPacketId.PlayerProps, packet => packet.Payload is [(byte)'U', 34]);
		using (_studio.Editor.Connections[0].Claims.Claim("rights", "Bob"))
			await client.SendAsync(ServerPacketId.PlayerRights, new PacketWriter().WriteGString("Bob").WriteGInt5(1).WriteGString("*").WriteGShortString(""));
		await client.SendAsync(ServerPacketId.PlayerComments, new PacketWriter().WriteGString("Bob").WriteText(CommaText.Tokenize("here")));
		await _studio.ShownAsync("float:comments:Bob");
	}
}

using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Text;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Remote;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task PickAsync(string player, string item)
	{
		_studio.Click("explorer:" + player, MouseButton.Right);
		await _studio.ShownAsync("menu:" + item);
		_studio.Click("menu:" + item);
	}

	[AvaloniaFact]
	public async Task The_rights_of_a_player_are_changed_in_a_window()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Edit Rights");
		Assert.Equal("Bob", (await client.WaitForPacketAsync(ClientPacketId.PlayerRightsGet)).Reader().ReadGStringOrEmpty());
		await client.SendAsync(ServerPacketId.PlayerRights, new PacketWriter().WriteGString("Bob").WriteGInt5((1 << 21) | (1 << 19) | 1).WriteGString("127.0.0.1").WriteGShortString(CommaText.Tokenize("rw levels/*\nr config/*")));
		await _studio.ShownAsync("float:rights:Bob");
		_studio.Picture("100-rights");
		_studio.Click("form:rights:Bob.right19");
		_studio.Click("form:rights:Bob.right11");
		_studio.Click("form.tab:rights:Bob:Folder Rights");
		_studio.Picture("101-folder-rights");
		_studio.Click("form.send:rights:Bob");
		var set = (await client.WaitForPacketAsync(ClientPacketId.PlayerRightsSet)).Reader();
		Assert.Equal("Bob", set.ReadGStringOrEmpty());
		Assert.True(set.TryReadGInt5(out var rights));
		Assert.Equal((1 << 21) | (1 << 11) | 1, rights);
		Assert.Equal("127.0.0.1", set.ReadGStringOrEmpty());
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("float:rights:Bob"), "the closed window");
	}

	[AvaloniaFact]
	public async Task Comments_stay_open_after_saving()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Edit Comments");
		await client.WaitForPacketAsync(ClientPacketId.PlayerCommentsGet);
		await client.SendAsync(ServerPacketId.PlayerComments, new PacketWriter().WriteGString("Bob").WriteText(CommaText.Tokenize("Builds the north.\nAsk Ann first.")));
		await _studio.ShownAsync("form:comments:Bob.text");
		_studio.Type("Good: ");
		_studio.Click("form.send:comments:Bob");
		var set = await client.WaitForPacketAsync(ClientPacketId.PlayerCommentsSet);
		Assert.Contains("Good: Builds the north.", set.Text, StringComparison.Ordinal);
		_studio.Picture("102-comments");
		Assert.True(_studio.Rects.ContainsKey("float:comments:Bob"));
	}

	[AvaloniaFact]
	public async Task The_profile_of_a_player_is_changed_in_a_window()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Profile");
		await client.WaitForPacketAsync(ClientPacketId.ProfileGet);
		var answer = new PacketWriter().WriteGString("Bob");
		foreach (var field in new[] { "Robert", "33", "male", "Norway", "", "bob@example.com", "", "The tavern", "Can we fix it?", "12 hrs 3 mins", "start.nw", "5", "2", "3", "1500", "50", "120", "2", "1" })
			answer.WriteGString(field);
		await client.SendAsync(ServerPacketId.Profile, answer);
		await _studio.ShownAsync("float:profile:Bob");
		_studio.Click("form:profile:Bob.0");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("Bobby");
		_studio.Picture("103-profile");
		_studio.Click("form.send:profile:Bob");
		var set = (await client.WaitForPacketAsync(ClientPacketId.ProfileSet)).Reader();
		Assert.Equal(["Bob", "Bobby", "33", "male", "Norway", "", "bob@example.com", "", "The tavern", "Can we fix it?", "12 hrs 3 mins"], Enumerable.Range(0, 11).Select(_ => set.ReadGStringOrEmpty()));
	}

	[AvaloniaFact]
	public async Task The_attributes_of_a_player_are_changed_in_a_window()
	{
		var client = await OpenPlayersAsync();
		var session = _studio.Editor.Connections[0].Session;
		var before = new PlayerAttributes { World = "main", Level = "start.nw", X = 30.5, Y = 20, Status = 4, Nickname = "Bob the Builder", MaxPower = 5, Hearts = 3, Rupees = 120, Bombs = 5, Arrows = 10, HeadImage = "mara_head.png", BodyImage = "body.png", Animation = "idle", Colors = [2, 0, 10, 4, 18], Kills = 4, Deaths = 2, OnlineSeconds = 3600, LastIp = "10.0.0.7" };
		before.Weapons.AddRange(["Bow", "Bomb"]);
		before.Flags.Add("quest=2");
		before.Chests.AddRange(["10:12:start.nw", "20:22:cave.nw"]);
		Assert.True(await session.SetPlayerAttributesAsync("Bob", before));
		var sent = await client.WaitForPacketAsync(ClientPacketId.PlayerPropsSetByAccount);
		await PickAsync("Bob", "Edit Attributes");
		await client.WaitForPacketAsync(ClientPacketId.PlayerPropsGetById);
		await client.SendAsync(ServerPacketId.PlayerAttributes, new PacketWriter().WriteGShort(4).WriteBytes(sent.Payload));
		await _studio.ShownAsync("float:attributes:Bob");
		_studio.Picture("104-attributes");
		_studio.Click("form.tab:attributes:Bob:Look");
		_studio.Picture("105-attributes-look");
		_studio.Click("form.tab:attributes:Bob:Basic Attributes");
		_studio.Click("form:attributes:Bob.Gralats");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type("500");
		_studio.Picture("106-attributes-basic");
		_studio.Click("form.tab:attributes:Bob:Chests");
		_studio.Picture("107-attributes-chests");
		var chest = _studio.Rects.Keys.First(name => name.StartsWith("form:attributes:Bob.chests:", StringComparison.Ordinal));
		_studio.Click(chest);
		_studio.Click("attributes.fill");
		_studio.Click("form.send:attributes:Bob");
		var changed = await client.WaitForPacketAsync(ClientPacketId.PlayerPropsSetByAccount);
		var reply = new TaskCompletionSource<PlayerAttributes>();
		session.PlayerAttributesReceived += (_, e) => reply.TrySetResult(e.Attributes);
		await client.SendAsync(ServerPacketId.PlayerAttributes, new PacketWriter().WriteGShort(4).WriteBytes(changed.Payload));
		await _studio.WaitAsync(() => reply.Task.IsCompleted, "the changed attributes");
		var after = await reply.Task;
		Assert.Equal((500, 30.5, 5, "mara_head.png", "main", 4), (after.Rupees, after.X, after.MaxPower, after.HeadImage, after.World, after.Status));
		Assert.Equal(before.Colors, after.Colors);
		Assert.Equal(before.Weapons, after.Weapons);
		Assert.Equal(before.Flags, after.Flags);
		Assert.Single(after.Chests);
	}

	[AvaloniaFact]
	public async Task A_ban_is_read_changed_and_sent()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Edit Access");
		await client.WaitForPacketAsync(ClientPacketId.SendText, packet => packet.Text.Contains("getbanbyid,4", StringComparison.Ordinal));
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "lister", "bantypes", "\"Bug abuse\",86400\nSpam,3600");
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "lister", "ban", "Bob", "77", "account=Bob,world=local,banned=1,bantype=Spam,releasetime=1800,reason=caps");
		await _studio.ShownAsync("float:access:Bob");
		_studio.Picture("108-access");
		_studio.Click("dd:form:access:Bob.ban0.type");
		_studio.Picture("109-access-types");
		_studio.Click("dd:form:access:Bob.ban0.type");
		_studio.Click("form.tab:access:Bob:Computer Ban");
		_studio.Click("form:access:Bob.ban2.banned");
		_studio.Click("form:access:Bob.ban2.reason");
		_studio.Type("again");
		_studio.Click("form.send:access:Bob");
		var ban = await client.WaitForPacketAsync(ClientPacketId.SendText, packet => packet.Text.Contains("pc:77", StringComparison.Ordinal));
		Assert.Contains("Bug abuse", ban.Text, StringComparison.Ordinal);
		Assert.Contains("86400", ban.Text, StringComparison.Ordinal);
		Assert.Contains("again", ban.Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Lists_about_a_player_open_as_text_and_a_reset_is_asked_about_first()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Ban History");
		await client.WaitForPacketAsync(ClientPacketId.SendText, packet => packet.Text.Contains("getbanhistory,Bob", StringComparison.Ordinal));
		await FakeGameServer.SendServerTextAsync(client, "\u0047raalEngine", "lister", "banhistory", "Bob", "2026-11-01 10:00:00 Ann:\nbanned for spam\n2026-11-02 10:00:00 Ann:\nunbanned");
		await _studio.ShownAsync("text:banhistory:Bob");
		_studio.Picture("110-ban-history");
		_studio.Click("float.close:banhistory:Bob");
		await PickAsync("Bob", "Reset...");
		Assert.DoesNotContain(client.Received, packet => packet.Id == (int)ClientPacketId.PlayerPropsReset);
		_studio.Click("confirm.yes");
		Assert.Equal("Bob", (await client.WaitForPacketAsync(ClientPacketId.PlayerPropsReset)).Text);
		await PickAsync("Bob", "Disconnect...");
		_studio.Type("Please log in again.");
		_studio.Click("form.send:message:Disconnect Bob");
		Assert.Contains("Please log in again.", (await client.WaitForPacketAsync(ClientPacketId.DisconnectPlayer)).Text, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Accounts_are_listed_changed_and_deleted_after_a_question()
	{
		var client = await OpenPlayersAsync();
		_studio.Click("explorer:Players", MouseButton.Right);
		_studio.Click("menu:Accounts...");
		await _studio.ShownAsync("accounts.name");
		_studio.Type("B%");
		_studio.Press(PhysicalKey.Enter);
		Assert.Contains("B%", (await client.WaitForPacketAsync(ClientPacketId.AccountListGet)).Text, StringComparison.Ordinal);
		await client.SendAsync(ServerPacketId.AccountList, new PacketWriter().WriteGString("Bea").WriteGString("Bob").WriteGString("Bruno"));
		await _studio.ShownAsync("account:Bruno");
		_studio.Open("account:Bruno");
		await client.WaitForPacketAsync(ClientPacketId.AccountGet);
		await client.SendAsync(ServerPacketId.Account, new PacketWriter().WriteGString("Bruno").WriteGString("").WriteGString("bruno@example.com").WriteGByte(0).WriteGByte(0).WriteGByte(2).WriteGString("main").WriteGString("").WriteGString("\"helps out\""));
		await _studio.ShownAsync("float:account:Bruno");
		_studio.Click("form:account:Bruno.password");
		_studio.Type("secret words");
		_studio.Picture("111-accounts");
		_studio.Click("form.send:account:Bruno");
		var set = await client.WaitForPacketAsync(ClientPacketId.AccountSet);
		Assert.Contains("secret words", set.Text, StringComparison.Ordinal);
		_studio.Click("float.close:account:Bruno");
		_studio.Click("account:Bea", MouseButton.Right);
		_studio.Click("menu:Delete...");
		Assert.DoesNotContain(client.Received, packet => packet.Id == (int)ClientPacketId.AccountDelete);
		_studio.Click("confirm.yes");
		Assert.Equal("Bea", (await client.WaitForPacketAsync(ClientPacketId.AccountDelete)).Text);
	}

	[AvaloniaFact]
	public void The_parts_of_folder_rights_are_told_apart()
	{
		const string Text = "rw levels/*\nr\n-r config/*.txt\r\nw C:/x/*\nrw ../up/*\nrw /top/*\nrw levels";
		var tokens = FolderRightsText.Tokens(Text);
		Assert.Equal(["read", "write", "mark", "wildcard"], tokens.Take(4).Select(token => token.Scope));
		Assert.Equal(["r", "w C:/x/*", "rw ../up/*", "rw /top/*", "rw levels"], tokens.Where(token => token.Scope == "wrong").Select(token => Text[token.Start..token.End]));
		Assert.Equal((2, (int?)null), (FolderRightsText.WrongLine(Text), FolderRightsText.WrongLine("rw levels/*\n\nr config/")));
	}

	[AvaloniaFact]
	public async Task The_wheel_turns_a_field_with_several_lines()
	{
		var client = await OpenPlayersAsync();
		await PickAsync("Bob", "Edit Rights");
		await client.WaitForPacketAsync(ClientPacketId.PlayerRightsGet);
		var lines = Enumerable.Range(0, 60).Select(number => $"rw levels/part{number}/*").Append("rw nothing");
		await client.SendAsync(ServerPacketId.PlayerRights, new PacketWriter().WriteGString("Bob").WriteGInt5(1).WriteGString("").WriteGShortString(CommaText.Tokenize(string.Join('\n', lines))));
		await _studio.ShownAsync("float:rights:Bob");
		_studio.Click("form.tab:rights:Bob:Folder Rights");
		_studio.Wheel("form:rights:Bob.folders", 3);
		_studio.Picture("194-folder-rights-wheel");
		_studio.Click("form:rights:Bob.folders");
		_studio.Type("#");
		_studio.Picture("197-folder-rights-typed");
		_studio.Click("form.send:rights:Bob");
		var set = (await client.WaitForPacketAsync(ClientPacketId.PlayerRightsSet)).Text;
		Assert.Matches("#[^,]*part(1[5-9]|[2-5][0-9])/", set);
	}
}

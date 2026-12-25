using System.Text;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Protocol.Testing;

namespace Alpaxis.Forge.Remote.Tests;

public sealed class ServerConnectionTests : IDisposable
{
	private readonly FakeGameServer _game = new();
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "connection-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		_game.Dispose();
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, true);
	}

	private Task<ServerConnection> ConnectAsync(SharedOptions options) =>
		ServerConnection.ConnectAsync(new ServerInfo("Test Land", "English", "", "", "", 0, _game.Host, _game.Port), "Staff", "secret", null, options, _folder);

	private static SharedOptions Options(params (string Name, string Value)[] changed)
	{
		var options = new SharedOptions();
		foreach (var (name, value) in changed)
			options[name] = value;
		return options;
	}

	private static string Text(ReceivedPacket packet) => Encoding.Latin1.GetString(packet.Payload);

	private static Task<ReceivedPacket> PropertyAsync(FakeConnection client, string payload) => client.WaitForPacketAsync(ClientPacketId.PlayerProps, packet => Text(packet) == payload);

	private static string Nickname(string name) => " " + (char)(32 + name.Length) + name;

	private static async Task WaitAsync(Func<bool> until)
	{
		var end = DateTime.UtcNow + TimeSpan.FromSeconds(5);
		while (!until())
		{
			Assert.True(DateTime.UtcNow < end, "It did not happen in time.");
			await Task.Delay(20);
		}
	}

	[Fact]
	public async Task Tells_the_server_the_nickname_and_which_messages_are_wanted()
	{
		using var server = await ConnectAsync(Options(("nickname", "Builder"), ("nomassmessages", "true"), ("globalpms", "false")));
		var client = await _game.WaitForConnectionAsync();
		await PropertyAsync(client, Nickname("Builder"));
		await PropertyAsync(client, "A!");
		await client.WaitForPacketAsync(ClientPacketId.SendText, packet => packet.Text.Contains("lister,options,globalpms=false,buddytracking=true", StringComparison.Ordinal));
		server.Use(Options(("nickname", "Painter")), _folder);
		await PropertyAsync(client, Nickname("Painter"));
		await PropertyAsync(client, "A ");
		await client.WaitForPacketAsync(ClientPacketId.SendText, packet => packet.Text.Contains("lister,options,globalpms=true", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Asks_for_the_files_the_server_misses()
	{
		using var server = await ConnectAsync(Options());
		_game.MissingFiles = ["tree.png\timage\tlevels/images/\t3\tweapon -Shop; level start.nw"];
		var notes = new List<string>();
		var file = Assert.Single(await server.FindMissingAsync(notes.Add, CancellationToken.None));
		Assert.Equal(("tree.png", "levels/images/", 3), (file.Name, file.Folder, file.Uses));
		Assert.Equal(["The server searches..."], notes);
		_game.MissingFiles = null;
		Assert.Contains("You have no right for that.", (await Assert.ThrowsAsync<IOException>(() => server.FindMissingAsync(notes.Add, CancellationToken.None))).Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Is_away_after_the_set_time_and_back_with_the_next_input()
	{
		using var server = await ConnectAsync(Options(("nickname", "Builder"), ("afkenabled", "true"), ("afktimeout", "5")));
		var client = await _game.WaitForConnectionAsync();
		await PropertyAsync(client, Nickname("Builder"));
		server.Rest(TimeSpan.FromMinutes(4));
		Assert.DoesNotContain(client.Received, packet => Text(packet).Contains("Away", StringComparison.Ordinal));
		server.Rest(TimeSpan.FromMinutes(5));
		await PropertyAsync(client, Nickname("Builder - Away"));
		await PropertyAsync(client, "U!");
		server.Rest(TimeSpan.Zero);
		await PropertyAsync(client, "U ");
		Assert.Equal(2, client.Received.Count(packet => Text(packet) == Nickname("Builder")));
	}

	[Fact]
	public async Task A_message_names_its_sender_alerts_and_goes_to_the_chat_log()
	{
		_game.OnLoggedIn = connection => FakeGameServer.SendAddPlayerAsync(connection, 3, "Ann", "Annie");
		using var server = await ConnectAsync(Options(("logrcchat", "true"), ("chatlogfile", "logs/chat.txt"), ("rctimestamps", "false")));
		var alerts = 0;
		server.Alerted += () => alerts++;
		var client = await _game.WaitForConnectionAsync();
		await WaitAsync(() => server.Players.Any(player => player.Account == "Ann"));
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "are you there?");
		await WaitAsync(() => server.Conversations.Any(talk => talk.Unread == 1));
		Assert.Contains(server.Output, line => line.Alert && line.Text.Contains("New message from Annie (Ann)", StringComparison.Ordinal));
		Assert.Equal(1, alerts);
		var file = Path.Combine(_folder, "logs", "chat.txt");
		await WaitAsync(() => File.Exists(file) && File.ReadAllText(file).Contains("New message from Annie (Ann)", StringComparison.Ordinal));
		server.Use(Options(("newpmalerts", "false"), ("notificationsounds", "false")), _folder);
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "second");
		await WaitAsync(() => server.Conversations[0].Unread == 2);
		Assert.Equal(1, alerts);
		Assert.Single(server.Output, line => line.Text.Contains("New message", StringComparison.Ordinal));
		Assert.Equal(["Annie: are you there?", "Annie: second"], server.Conversations[0].Lines.Select(line => line.Text));
	}

	[Fact]
	public async Task A_conversation_goes_on_after_the_player_or_this_account_was_away_and_is_kept_in_a_file()
	{
		_game.OnLoggedIn = connection => FakeGameServer.SendAddPlayerAsync(connection, 3, "Ann 1", "Annie");
		using var server = await ConnectAsync(new SharedOptions());
		var client = await _game.WaitForConnectionAsync();
		await WaitAsync(() => server.Players.Any(player => player.Account == "Ann 1"));
		var talk = server.TalkTo(server.Players[0]);
		await server.SendMessageAsync(talk, "hello\nhow are you?");
		await client.WaitForPacketAsync(ClientPacketId.PrivateMessage);
		server.IsWatched = known => known == talk;
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "<b>fine</b>, look:<br><img src=\"http://x/cat.png\">");
		await WaitAsync(() => talk.Lines.Count == 4);
		Assert.Equal(["Staff: hello", "how are you?", "Annie: fine, look:", "[image: cat.png]"], talk.Lines.Select(line => line.Text));
		Assert.Equal([6, 0, 6, 0], talk.Lines.Select(line => line.NameLength));
		Assert.Equal((0, OutputSource.Own, OutputSource.Talk), (talk.Unread, talk.Lines[0].Source, talk.Lines[2].Source));
		Assert.DoesNotContain(server.Output, line => line.Alert);
		await FakeGameServer.SendDeletePlayerAsync(client, 3);
		await WaitAsync(() => server.Players.Count == 0);
		await FakeGameServer.SendAddPlayerAsync(client, 3, "Bob", "Bob");
		await WaitAsync(() => server.Players.Any(player => player.Account == "Bob"));
		Assert.Contains("is not online", (await Assert.ThrowsAsync<IOException>(() => server.SendMessageAsync(talk, "still there?"))).Message, StringComparison.Ordinal);
		await FakeGameServer.SendAddPlayerAsync(client, 9, "Ann 1", "Annie B");
		await WaitAsync(() => server.Players.Count == 2);
		await server.SendMessageAsync(talk, "back?");
		Assert.Equal((9, "Annie B (Ann 1)"), (talk.PlayerId, talk.Name));
		using var again = await ConnectAsync(new SharedOptions());
		again.Continue(server);
		Assert.Same(talk, Assert.Single(again.Conversations));
		await WaitAsync(() => again.Players.Count == 1);
		Assert.Same(talk, again.TalkTo(again.Players[0]));
		var kept = await server.ReadHistoryAsync("Ann 1");
		Assert.Matches(@"^Staff \(\w{3} \w{3} \d\d \d\d:\d\d:\d\d \d{4}\):\nhello\nhow are you\?\n\nAnnie \(", kept);
		Assert.Contains("<b>fine</b>", kept, StringComparison.Ordinal);
		Assert.True(File.Exists(Path.Combine(_folder, "PMs", "Ann%0321.txt")));
		Assert.Equal("", await server.ReadHistoryAsync("Nobody"));
	}

	[Fact]
	public void Options_that_say_nothing_useful_fall_back()
	{
		var options = SharedOptions.Read(name => name switch { "afktimeout" => "99999", "scripttabwidth" => "wide", "lsp" => "TRUE", "showlinenumbers" => "false", _ => null });
		Assert.Equal((1440, false, false), (options.Number("afktimeout", 1, 1440), options.On("lsp"), options.On("showlinenumbers")));
		Assert.InRange(options.Number("scripttabwidth", 1, 16), 1, 16);
		var other = options.Copy();
		other.Set("lsp", true);
		Assert.Equal(["lsp"], other.Differences(options));
	}
}

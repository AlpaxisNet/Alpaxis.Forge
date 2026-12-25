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
		await WaitAsync(() => server.Output.Any(line => line.Text.Contains("are you there?", StringComparison.Ordinal)));
		Assert.Contains(server.Output, line => line.Alert && line.Text.Contains("New message from Annie (Ann)", StringComparison.Ordinal));
		Assert.Equal(1, alerts);
		var file = Path.Combine(_folder, "logs", "chat.txt");
		await WaitAsync(() => File.Exists(file) && File.ReadAllText(file).Contains("are you there?", StringComparison.Ordinal));
		server.Use(Options(("newpmalerts", "false"), ("notificationsounds", "false")), _folder);
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "second");
		await WaitAsync(() => server.Output.Any(line => line.Text.Contains("second", StringComparison.Ordinal)));
		Assert.Equal(1, alerts);
		Assert.DoesNotContain("second", File.ReadAllText(file), StringComparison.Ordinal);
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

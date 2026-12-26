using System.Text;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private FakeGameServer SecondLand()
	{
		var second = new FakeGameServer();
		second.Files["levels/castle.nw"] = Level();
		second.Files["levels/notes.txt"] = "second land"u8.ToArray();
		second.OnLoggedIn = connection => FakeGameServer.SendRcChatAsync(connection, "Hello from the second land.");
		_list.Servers.Add(new ServerInfo("Second Land", "English", "Another land.", "", "", 1, second.Host, second.Port));
		return second;
	}

	private async Task ConnectSecondAsync()
	{
		_studio.Click("server.add");
		_studio.Type("secret");
		_studio.Press(PhysicalKey.Enter);
		await _studio.ShownAsync("signin.server:Second Land");
		_studio.Picture("60-second-server");
		_studio.Open("signin.server:Second Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Second Land", "the second connection");
	}

	private async Task OpenServerMenuAsync()
	{
		_studio.Click("server.add");
		_studio.Type("secret");
		_studio.Press(PhysicalKey.Enter);
		await _studio.ShownAsync("signin.server:Test Land");
		_studio.Click("signin.server:Test Land", MouseButton.Right);
	}

	private async Task OpenLevelsFolderAsync()
	{
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:notes.txt");
	}

	[AvaloniaFact]
	public async Task Several_servers_stay_connected_and_each_has_its_tab()
	{
		using var second = SecondLand();
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		_studio.Open("explorer:notes.txt");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "notes.txt", "the text");
		var first = _studio.Editor.Docs[^1];
		Assert.Equal("notes.txt (Test Land)", _studio.Host.Title);
		_studio.Picture("62-title-server");
		await ConnectSecondAsync();
		Assert.Equal(["Test Land", "Second Land"], _studio.Editor.ServerNames);
		Assert.True(_game.Connections[^1].IsClosed is false);
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text.Contains("second land", StringComparison.Ordinal)), "the greeting");
		Assert.DoesNotContain(_studio.Editor.Output, line => line.Text.Contains("staff chat", StringComparison.Ordinal));
		Assert.DoesNotContain("explorer:start.nw", _studio.Rects.Keys);
		await OpenLevelsFolderAsync();
		Assert.Contains("explorer:castle.nw", _studio.Rects.Keys);
		_studio.Open("explorer:notes.txt");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1] != first && _studio.Editor.Docs[^1].Title == "notes.txt", "the other text");
		Assert.Equal("notes.txt (Second Land)", _studio.Host.Title);
		_studio.Picture("61-server-tabs");
		_studio.Editor.Active = _studio.Editor.Docs.IndexOf(first);
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("mine ");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => Encoding.ASCII.GetString(_game.Files["levels/notes.txt"]).StartsWith("mine first line", StringComparison.Ordinal), "the saved text");
		Assert.Equal("second land", Encoding.ASCII.GetString(second.Files["levels/notes.txt"]));
		Assert.Equal("Second Land", _studio.Editor.ServerName);
		_studio.Click("server.tab:Test Land");
		Assert.Contains("explorer:start.nw", _studio.Rects.Keys);
		Assert.Contains(_studio.Editor.Output, line => line.Text.Contains("staff chat", StringComparison.Ordinal));
		await FakeGameServer.SendRcChatAsync(second.Connections[^1], "Someone: are you there?");
		_studio.Click("server.close:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerNames.Count == 1, "the closed tab");
		Assert.Equal("Second Land", _studio.Editor.ServerName);
		Assert.Contains(first, _studio.Editor.Docs);
		_studio.Picture("64-one-left");
		Assert.False(second.Connections[^1].IsClosed);
	}

	[AvaloniaFact]
	public async Task A_server_is_connected_with_two_accounts()
	{
		var logins = _studio.Editor.Logins!;
		var staff = logins.Selected!.Id;
		logins.Save(0, "Builder", "other", new ListServerPlace("Local", _list.Host, _list.Port));
		logins.Select(staff);
		await ConnectAsync();
		await OpenServerMenuAsync();
		_studio.Picture("333-connect-as");
		_studio.Click("menu:Connect as Builder");
		await _studio.WaitAsync(() => _studio.Editor.ServerNames.Count == 2 && !_studio.Editor.ShowSignIn, "the second account");
		Assert.Equal(["Test Land", "Test Land (Builder)"], _studio.Editor.ServerNames);
		Assert.Equal(["Staff", "Builder"], _studio.Editor.Connections.Select(server => server.Account));
		Assert.All(_studio.Editor.Connections, server => Assert.True(server.IsOpen));
		Assert.Equal("Test Land (Builder)", _studio.Editor.ServerName);
		_studio.Picture("334-two-accounts");
		await OpenServerMenuAsync();
		_studio.Click("menu:Connect as Builder");
		Assert.False(_studio.Editor.ShowSignIn);
		Assert.Equal(2, _studio.Editor.ServerNames.Count);
		_studio.Click("server.close:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerNames.Count == 1, "the end of the first connection");
		Assert.True(Assert.Single(_studio.Editor.Connections).IsOpen);
	}

	[AvaloniaFact]
	public async Task Files_are_copied_to_another_server_by_dragging_them_over_its_tab()
	{
		using var second = SecondLand();
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		await ConnectSecondAsync();
		await OpenLevelsFolderAsync();
		_studio.Click("server.tab:Test Land");
		_studio.Carry("explorer:start.nw", "server.tab:Second Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Second Land", "the tab under the pointer");
		_studio.MoveTo("explorer:castle.nw");
		_studio.Picture("62-drag-to-server");
		_studio.LetGo("explorer:castle.nw");
		await _studio.WaitAsync(() => second.Files.ContainsKey("levels/start.nw"), "the copy");
		Assert.Equal(_game.Files["levels/start.nw"], second.Files["levels/start.nw"]);
		await _studio.ShownAsync("explorer:start.nw");
	}

	[AvaloniaFact]
	public async Task The_working_folder_has_a_tab_beside_the_servers()
	{
		var own = Path.Combine(_folder, "my world");
		Directory.CreateDirectory(own);
		await File.WriteAllTextAsync(Path.Combine(own, "mine.txt"), "mine");
		_studio.RealFolder = own;
		_studio.Assets.SetWorkspace(own);
		await _studio.ShownAsync("explorer:mine.txt");
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		Assert.DoesNotContain("explorer:my world", _studio.Rects.Keys);
		_studio.Click("column:own");
		await _studio.ShownAsync("explorer:mine.txt");
		Assert.DoesNotContain("explorer:Server Files", _studio.Rects.Keys);
		Assert.DoesNotContain("explorer.connect", _studio.Rects.Keys);
		Assert.Equal("Test Land", _studio.Editor.ServerName);
		_studio.Picture("335-my-files");
		await File.WriteAllTextAsync(Path.Combine(own, "later.txt"), "later");
		_studio.Click("explorer.refresh");
		await _studio.ShownAsync("explorer:later.txt");
		_studio.Click("server.tab:Test Land");
		_game.Files["levels/other.txt"] = "x"u8.ToArray();
		_studio.Click("explorer.refresh");
		await _studio.ShownAsync("explorer:other.txt");
		_studio.Picture("337-refresh");
		_studio.Click("column:own");
		_studio.Carry("explorer:mine.txt", "server.tab:Test Land");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.MoveTo("explorer:start.nw");
		_studio.LetGo("explorer:start.nw");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/mine.txt"), "the upload");
		await _studio.ShownAsync("explorer:mine.txt");
		_studio.Carry("explorer:start.nw", "column:own");
		await _studio.ShownAsync("explorer:my world");
		_studio.MoveTo("explorer:my world");
		_studio.LetGo("explorer:my world");
		await _studio.WaitAsync(() => File.Exists(Path.Combine(own, "start.nw")), "the download");
		_studio.Click("server.tab:Test Land");
		Assert.Contains("explorer:Server Files", _studio.Rects.Keys);
		_studio.Click("column:own");
		_studio.Editor.Disconnect();
		_studio.Draw();
		Assert.Contains("explorer.connect", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task The_status_line_shows_how_far_an_upload_is()
	{
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		var names = Enumerable.Range(0, 12).Select(number => $"w/up{number}.png").ToList();
		foreach (var name in names)
			_studio.Files[name] = new byte[400_000];
		var row = _studio.Rects["explorer:start.nw"];
		_studio.Editor.DropFiles(names, new Geometry.PointI(row.Min.X + 30, row.Min.Y + 5));
		var shown = false;
		await _studio.WaitAsync(() =>
		{
			if (!shown && _studio.Editor.Status.Contains("(5 of 12)", StringComparison.Ordinal) && _studio.Rects.ContainsKey("status.progress"))
			{
				_studio.Picture("336-upload-progress");
				shown = true;
			}
			return _studio.Editor.Status == "Uploaded 12 of 12 files";
		}, "the uploads");
		Assert.True(shown);
		_studio.Draw();
		Assert.DoesNotContain("status.progress", _studio.Rects.Keys);
		_studio.Picture("413-files-tab");
		Assert.Contains("output:RC", _studio.Rects.Keys);
		_studio.Click("output.close:Files");
		Assert.DoesNotContain("output.tab:Files", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_transfer_is_stopped_with_the_button_beside_its_bar()
	{
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		var names = Enumerable.Range(0, 12).Select(number => $"w/up{number}.png").ToList();
		foreach (var name in names)
			_studio.Files[name] = new byte[400_000];
		var row = _studio.Rects["explorer:start.nw"];
		_studio.Editor.DropFiles(names, new Geometry.PointI(row.Min.X + 30, row.Min.Y + 5));
		await _studio.WaitAsync(() => _studio.Editor.Status.Contains("(3 of 12)", StringComparison.Ordinal) && _studio.Rects.ContainsKey("status.stop"), "the third file");
		_studio.Click("status.stop");
		await _studio.WaitAsync(() => _studio.Editor.Status.StartsWith("Stopped; uploaded ", StringComparison.Ordinal), "the end");
		Assert.InRange(_game.Files.Keys.Count(name => name.StartsWith("levels/up", StringComparison.Ordinal)), 2, 11);
		_studio.Draw();
		Assert.DoesNotContain("status.stop", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_stopped_upload_leaves_the_file_of_the_server_as_it_was()
	{
		await ConnectAsync();
		var files = _studio.Editor.Connections[0].Files;
		_game.Files["levels/big.bin"] = "old"u8.ToArray();
		using var stop = new CancellationTokenSource();
		void Hears(object? sender, Protocol.Session.FileTransferProgressEventArgs e)
		{
			if (e.Upload && e.Transferred > 0)
				stop.Cancel();
		}
		files.Transferred += Hears;
		var sending = files.UploadAsync("levels/big.bin", new byte[30_000_000], stop.Token);
		await _studio.WaitAsync(() => sending.IsCompleted, "the stop");
		files.Transferred -= Hears;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
		Assert.Equal("old"u8.ToArray(), _game.Files["levels/big.bin"]);
		var next = files.UploadAsync("levels/big.bin", "new"u8.ToArray());
		await _studio.WaitAsync(() => next.IsCompleted, "the next upload");
		await next;
		Assert.Equal("new"u8.ToArray(), _game.Files["levels/big.bin"]);
	}

	[AvaloniaFact]
	public async Task Each_level_is_drawn_with_the_pictures_of_its_server()
	{
		using var second = SecondLand();
		static byte[] Tiles(int width)
		{
			var image = new PixelImage(width, 512);
			image.Pixels.AsSpan().Fill(200);
			return ImageCodec.EncodePng(image);
		}
		_game.Files["levels/" + _studio.Assets.DefaultTileset] = Tiles(2048);
		second.Files["levels/" + _studio.Assets.DefaultTileset] = Tiles(1024);
		await ConnectAsync();
		await OpenLevelsFolderAsync();
		_studio.Open("explorer:start.nw");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "start.nw" && _studio.Editor.ActiveLevel()?.Tileset is { Width: 2048 }, "the tileset");
		var first = _studio.Editor.Active;
		await ConnectSecondAsync();
		_studio.Draw();
		Assert.Equal(2048, _studio.Editor.ActiveLevel()!.Tileset!.Width);
		await OpenLevelsFolderAsync();
		_studio.Open("explorer:castle.nw");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "castle.nw" && _studio.Editor.ActiveLevel()?.Tileset is { Width: 1024 }, "the other tileset");
		_studio.Editor.Active = first;
		_studio.Draw();
		Assert.Equal(2048, _studio.Editor.ActiveLevel()!.Tileset!.Width);
	}

	[AvaloniaFact]
	public async Task A_lost_server_comes_back_in_its_tab_with_its_own_account()
	{
		using var second = SecondLand();
		await ConnectAsync();
		await ConnectSecondAsync();
		_studio.Click("server.tab:Test Land");
		_game.Connections[^1].Close();
		await _studio.ShownAsync("explorer.reconnect");
		_studio.Picture("63-lost-server");
		_studio.Click("explorer.reconnect");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Test Land", "the connection");
		Assert.Equal(["Test Land", "Second Land"], _studio.Editor.ServerNames);
		Assert.Equal(("Staff", "secret"), (_game.Logins[^1].Account, _game.Logins[^1].Password));
		Assert.False(second.Connections[^1].IsClosed);
	}

	[AvaloniaFact]
	public async Task A_server_gets_an_icon_of_its_own()
	{
		await ConnectAsync();
		var plain = _studio.Rects["server.tab:Test Land"].Dx;
		_studio.Host.PickedOne = new PickedFile("notes.png", "", [1, 2, 3]);
		_studio.Click("server.tab:Test Land", MouseButton.Right);
		Assert.DoesNotContain("menu:Remove Icon", _studio.Rects.Keys);
		_studio.Click("menu:Set Icon...");
		_studio.Draw();
		Assert.DoesNotContain(_studio.Host.Stored.Keys, name => name.StartsWith("server-icons/", StringComparison.Ordinal));
		var pixels = new byte[300 * 150 * 4];
		for (var index = 0; index < pixels.Length; index += 4)
			(pixels[index], pixels[index + 1], pixels[index + 3]) = (0xff, (byte)(index / 1200 % 2 * 0xc0), 0xff);
		_studio.Host.PickedOne = new PickedFile("logo.png", "", ImageCodec.EncodePng(new PixelImage(300, 150, pixels, false)));
		_studio.Click("server.tab:Test Land", MouseButton.Right);
		_studio.Click("menu:Set Icon...");
		await _studio.WaitAsync(() => _studio.Host.Stored.ContainsKey("server-icons/test_20_land.png"), "the icon");
		var kept = ImageCodec.Decode(_studio.Host.Stored["server-icons/test_20_land.png"])!;
		Assert.Equal((128, 64), (kept.Width, kept.Height));
		_studio.Draw();
		Assert.True(_studio.Rects["server.tab:Test Land"].Dx > plain);
		_studio.Picture("66-server-icon-tab");
		_studio.Editor.ExplorerWidth = 46;
		_studio.Picture("67-server-icon-strip");
		_studio.Click("strip.server:Test Land", MouseButton.Right);
		_studio.Picture("68-server-icon-menu");
		_studio.Click("menu:Remove Icon");
		_studio.Draw();
		Assert.DoesNotContain("server-icons/test_20_land.png", _studio.Host.Stored.Keys);
	}

	[AvaloniaFact]
	public async Task A_lost_server_is_connected_again_from_the_side_bar_and_the_output()
	{
		await ConnectAsync();
		_studio.Editor.ExplorerWidth = 46;
		_studio.Click("strip.server:Test Land", MouseButton.Right);
		Assert.DoesNotContain("menu:Reconnect", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
		foreach (var part in new[] { "menu", "output" })
		{
			var logins = _game.Logins.Count;
			_game.Connections[^1].Close();
			await _studio.ShownAsync("output.reconnect");
			if (part == "menu")
			{
				_studio.Click("strip.server:Test Land", MouseButton.Right);
				_studio.Picture("64-reconnect-menu");
				_studio.Click("menu:Reconnect");
			}
			else
			{
				_studio.Click("output.reconnect");
			}
			await _studio.WaitAsync(() => _studio.Editor.Connections[0].IsOpen, "the connection");
			_studio.Draw();
			Assert.Equal(logins + 1, _game.Logins.Count);
			Assert.DoesNotContain("output.reconnect", _studio.Rects.Keys);
		}
	}

	[AvaloniaFact]
	public async Task Agents_connect_a_second_server_and_name_the_one_they_mean()
	{
		using var second = SecondLand();
		StartAgents("mcplogin", "mcpwrite");
		_studio.Editor.Logins!.SetOption("mcpapprove", "false");
		await ConnectAsync();
		_studio.Editor.Logins.Save(1, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		await AnswerAsync(Call("rc_submit_login"));
		await AnswerAsync(Call("rc_connect_server", """{"server":"Second Land"}"""));
		Assert.Equal("Test Land", _studio.Editor.ServerName);
		var names = await AnswerAsync(Call("rc_list_connections"));
		Assert.True(names.IndexOf("Test Land", StringComparison.Ordinal) < names.IndexOf("Second Land", StringComparison.Ordinal), names);
		Assert.Contains("castle.nw", await AnswerAsync(Call("rc_list_files", """{"folder":"levels/","server":"Second Land"}""")), StringComparison.Ordinal);
		Assert.Contains("start.nw", await AnswerAsync(Call("rc_list_files", """{"folder":"levels/"}""")), StringComparison.Ordinal);
	}
}

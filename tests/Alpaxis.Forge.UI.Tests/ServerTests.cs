using System.Text;
using Alpaxis.Forge.Protocol.ListServer;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Remote;
using Alpaxis.Forge.UI.App;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests : IDisposable
{
	private readonly FakeListServer _list = new();
	private readonly FakeGameServer _game = new();
	private readonly FakeNcServer _nc = new();
	private readonly Studio _studio = new();
	private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "logins-" + Guid.NewGuid().ToString("N"));

	public ServerTests()
	{
		_nc.Weapons["-Shop"] = ("sword1.png", "function onCreated() {\n  this.price = 5;\n}\n\n//#CLIENTSIDE\nfunction onWeaponFired() {\n  triggerserver(\"weapon\", this.name, \"buy\");\n}\n");
		_nc.Weapons["-System"] = ("", "function onCreated() {\n}\n");
		_nc.Classes["npc_guard"] = "function onPlayerTouchsMe() {\n  this.chat = \"Halt!\";\n}\n";
		_game.NcAddress = _nc.Host + "," + _nc.Port;
		_game.Files["levels/start.nw"] = Level();
		_game.Files["levels/notes.txt"] = "first line\r\nsecond line\r\n"u8.ToArray();
		_game.Files["config/options.txt"] = "name=Test"u8.ToArray();
		_game.OnLoggedIn = async connection =>
		{
			await FakeGameServer.SendAddPlayerAsync(connection, 2, "(npcserver)", "Test Land (Server)");
			await FakeGameServer.SendAddPlayerAsync(connection, 3, "Ann", "Ann", "start.nw");
			await FakeGameServer.SendRcChatAsync(connection, "Welcome to the staff chat.");
		};
		_list.Servers.Add(new ServerInfo("Test Land", "English", "A quiet town by the sea where new players learn to fish, build and fight, with houses for everyone and a market in the middle.", "", "", 3, _game.Host, _game.Port));
		_list.Servers.Add(new ServerInfo("P Another Place", "Deutsch", "Knights, dragons and a long road.", "", "", 12, "127.0.0.1", 1));
		_studio.Editor.Logins = new SavedLogins(_folder);
		_studio.Editor.Logins.SavePlace("", new ListServerPlace("Local", _list.Host, _list.Port));
		_studio.Editor.Logins.Save(0, "Staff", "", new ListServerPlace("Local", _list.Host, _list.Port));
	}

	public void Dispose()
	{
		_studio.Editor.StopMcp();
		_studio.Dispose();
		_list.Dispose();
		_game.Dispose();
		_nc.Dispose();
		Directory.Delete(_folder, true);
	}

	private static byte[] Level()
	{
		var text = new StringBuilder("GLEVNW01\n");
		for (var row = 0; row < 64; row++)
			text.Append("BOARD 0 ").Append(row).Append(" 64 0 ").Append(string.Concat(Enumerable.Repeat("AA", 64))).Append('\n');
		return Encoding.ASCII.GetBytes(text.ToString());
	}

	private async Task ConnectAsync()
	{
		_studio.Click("explorer.connect");
		_studio.Type("secret");
		_studio.Picture("1-sign-in");
		_studio.Press(PhysicalKey.Enter);
		await _studio.ShownAsync("signin.list");
		_studio.Picture("2-servers");
		_studio.Open("signin.server:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Test Land", "the connection");
		await _studio.ShownAsync("explorer:Weapons");
	}

	[AvaloniaFact]
	public async Task Signs_in_and_shows_the_server()
	{
		await ConnectAsync();
		Assert.Equal(("Staff", "secret"), (_game.Logins[0].Account, _game.Logins[0].Password));
		Assert.False(_studio.Editor.ShowSignIn);
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Click("explorer:Players");
		await _studio.ShownAsync("explorer:Ann");
		Assert.Contains("output.command", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_password_is_saved_only_when_asked_and_only_encrypted()
	{
		await ConnectAsync();
		_studio.Editor.SaveSession();
		Assert.False(_studio.Editor.Logins!.Accounts[0].HasPassword);
		_studio.Click("explorer.disconnect");
		_studio.Click("explorer.connect");
		_studio.Type("secret");
		_studio.Click("signin.remember");
		_studio.Click("signin.go");
		await _studio.ShownAsync("signin.server:Test Land");
		Assert.Equal("secret", _studio.Editor.Logins.Password(_studio.Editor.Logins.Accounts[0].Id));
		Assert.DoesNotContain(_studio.Host.Stored.Values.Concat(Directory.GetFiles(_folder).Select(File.ReadAllBytes)), content => Encoding.Latin1.GetString(content).Contains("secret", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public async Task New_accounts_start_with_the_last_choice_about_the_password()
	{
		_studio.Click("explorer.connect");
		foreach (var (name, clicks) in new[] { ("Second", 1), ("Third", 0) })
		{
			_studio.Click("signin.add");
			_studio.Click("signin.account");
			_studio.Type(name);
			_studio.Click("signin.password");
			_studio.Type("other");
			for (var click = 0; click < clicks; click++)
				_studio.Click("signin.remember");
			_studio.Click("signin.go");
			await _studio.WaitAsync(() => _studio.Editor.Logins!.Accounts.Any(account => account.Name == name), "the account");
			Assert.False(_studio.Editor.Logins!.Accounts.Single(account => account.Name == name).HasPassword);
		}
		Assert.Contains("dontsavepassword=true", File.ReadAllText(Path.Combine(_folder, "control2config.txt")), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task A_saved_account_signs_in_by_itself()
	{
		_studio.Editor.Logins!.Save(1, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		_studio.Editor.Logins.Save(0, "Second", "other", _studio.Editor.Logins.Places[1]);
		_studio.Click("explorer.connect");
		await _studio.ShownAsync("signin.server:Test Land");
		Assert.Equal("Second", _list.Logins[^1].Account);
		_studio.Click("signin.account:Staff");
		await _studio.WaitAsync(() => _list.Logins[^1].Account == "Staff", "the other account");
		await _studio.ShownAsync("signin.server:Test Land");
		Assert.Equal("Staff", _studio.Editor.Logins.Selected!.Name);
		_studio.Picture("9-accounts");
		var wide = _studio.Rects["signin.edge"].Min;
		_studio.Drag(new Avalonia.Point(wide.X + 1, wide.Y + 200), new Avalonia.Point(wide.X - 170, wide.Y + 200));
		_studio.Draw();
		Assert.Equal(_studio.Rects["signin.box"].Min.X + 52, _studio.Rects["signin.edge"].Min.X);
		_studio.Picture("9-accounts-narrow");
		_studio.Click("signin.account:Second");
		await _studio.WaitAsync(() => _list.Logins[^1].Account == "Second", "the account of the badge");
		_studio.Click("signin.account:Staff", MouseButton.Right);
		_studio.Click("menu:Edit");
		Assert.DoesNotContain("signin.list", _studio.Rects.Keys);
		var edge = _studio.Rects["signin.edge"].Min;
		_studio.Drag(new Avalonia.Point(edge.X + 1, edge.Y + 200), new Avalonia.Point(edge.X + 200, edge.Y + 200));
		_studio.Draw();
		Assert.True(_studio.Rects["signin.edge"].Min.X > edge.X + 150);
	}

	[AvaloniaFact]
	public async Task The_server_window_fits_the_smallest_window()
	{
		_studio.Editor.Logins!.Save(0, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		_studio.Click("explorer.connect");
		await _studio.ShownAsync("signin.server:Test Land");
		foreach (var (width, height) in new[] { (560, 360), (640, 420), (760, 500) })
		{
			_studio.Resize(width, height);
			foreach (var rows in new[] { true, false })
			{
				if (_studio.Editor.ServerRows != rows)
					_studio.Click("signin.look");
				_studio.Picture($"418-servers-{width}-{(rows ? "rows" : "cards")}");
				var box = _studio.Rects["signin.box"];
				Assert.True(_studio.Rects["signin.search"].Dx >= 80 && _studio.Rects["signin.search"].Max.X < _studio.Rects["signin.look"].Min.X);
				foreach (var (name, place) in _studio.Rects.Where(rect => rect.Key.StartsWith("signin.", StringComparison.Ordinal)))
					Assert.True(place.Min.X >= box.Min.X && place.Max.X <= box.Max.X && place.Dx > 0, name);
			}
			_studio.Click("signin.places");
			_studio.Picture($"418-places-{width}");
			Assert.True(_studio.Rects["signin.placePort"].Dx >= 40 && _studio.Rects["signin.placePort"].Max.X <= _studio.Rects["signin.box"].Max.X);
			_studio.Click("signin.back");
		}
	}

	[AvaloniaFact]
	public async Task Servers_can_be_listed_with_and_without_being_staff()
	{
		_studio.Editor.Logins!.Save(1, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		File.WriteAllText(Path.Combine(_folder, "control2config.txt"), "nick=Someone\r\nstaffserversonly=false\r\nlast=1\r\n");
		_studio.Click("explorer.connect");
		await _studio.ShownAsync("signin.server:Test Land");
		Assert.False(_list.Logins[^1].StaffOnly);
		_studio.Click("signin.staff");
		await _studio.WaitAsync(() => _list.Logins[^1].StaffOnly, "the shorter list");
		Assert.Equal("nick=Someone\r\nstaffserversonly=true\r\nlast=1\r\n", File.ReadAllText(Path.Combine(_folder, "control2config.txt")));
	}

	[AvaloniaFact]
	public async Task Servers_can_be_filtered_by_kind()
	{
		foreach (var (name, players, about) in new[] { ("Atlantis", 3, "The classic server."), ("H Eclipse", 4, "A small hosted server"), ("U Login", 2, "The login server."), ("H Necrotic", 2, ""), ("3 Ragnarok", 27, "Fights in three dimensions."), ("Morrowfell", 0, "Old roads, new monsters and a very long story that does not fit in two lines of a card at all."), ("H A server with a name that is far too long for its card", 128, "Long") })
			_list.Servers.Add(new ServerInfo(name, "English", about, "", "", players, "127.0.0.1", 1));
		_studio.Editor.Logins!.SavePlace("", new ListServerPlace("Second List", "example.test", 1));
		_studio.Editor.Logins.Save(0, "Another", "x", _studio.Editor.Logins.Places[2]);
		_studio.Editor.Logins.Save(0, "Third", "x", _studio.Editor.Logins.Places[0]);
		_studio.Editor.Logins.Save(1, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		_studio.Click("explorer.connect");
		await _studio.ShownAsync("signin.server:Test Land");
		_studio.Picture("13-many-servers");
		var before = _studio.Rects["signin.server:Atlantis"];
		_studio.Wheel("signin.server:Atlantis", 1);
		Assert.True(_studio.Rects["signin.server:Atlantis"].Min.Y < before.Min.Y);
		_studio.Wheel("signin.server:Atlantis", -3);
		Assert.Equal(before, _studio.Rects["signin.server:Atlantis"]);
		_studio.Click("signin.kind:Hosted");
		Assert.Contains("signin.server:Eclipse", _studio.Rects.Keys);
		Assert.DoesNotContain("signin.server:Test Land", _studio.Rects.Keys);
		_studio.Click("signin.kind:All");
		Assert.Contains("signin.server:Test Land", _studio.Rects.Keys);
		int Top(string name) => _studio.Rects["signin.server:" + name].Min.Y;
		_studio.Click("signin.look");
		_studio.Picture("14-server-rows");
		_studio.MoveTo("signin.sort:Description");
		var (line, column) = (_studio.Rects["signin.server:Atlantis"], _studio.Rects["signin.sort:Description"]);
		_studio.HoverAt(new Avalonia.Point(column.Min.X + 20, line.Min.Y + 10));
		Assert.Contains("tooltip", _studio.Rects.Keys);
		_studio.Picture("14-server-hint");
		var pixels = new byte[32 * 32 * 4];
		for (var index = 0; index < pixels.Length; index += 4)
			(pixels[index], pixels[index + 1], pixels[index + 3]) = (0xff, (byte)(index / 512 * 0x60), 0xff);
		_studio.Host.PickedOne = new Alpaxis.Forge.UI.App.PickedFile("logo.png", "", Alpaxis.Forge.Imaging.ImageCodec.EncodePng(new Alpaxis.Forge.Imaging.PixelImage(32, 32, pixels, false)));
		_studio.Click("signin.server:Atlantis", MouseButton.Right);
		_studio.Click("menu:Set Icon...");
		await _studio.WaitAsync(() => _studio.Host.Stored.ContainsKey("server-icons/atlantis.png"), "the icon");
		_studio.Picture("14-server-icon-row");
		_studio.Click("signin.look");
		_studio.Picture("14-server-icon-card");
		_studio.Click("signin.look");
		_studio.Click("signin.server:Atlantis", MouseButton.Right);
		Assert.Contains("menu:Remove Icon", _studio.Rects.Keys);
		_studio.Click("menu:View Description");
		Assert.Contains("signin.aboutText", _studio.Rects.Keys);
		_studio.Picture("14-server-about");
		_studio.Click("signin.back");
		_studio.Click("signin.about");
		Assert.Contains("signin.aboutText", _studio.Rects.Keys);
		_studio.Click("signin.back");
		Assert.True(Top("Ragnarok") < Top("Eclipse") && Top("Eclipse") < Top("Atlantis"));
		_studio.Click("signin.sort:Name");
		Assert.True(Top("Atlantis") < Top("Eclipse") && Top("Eclipse") < Top("Ragnarok"));
		_studio.Click("signin.sort:Name");
		Assert.True(Top("Ragnarok") < Top("Atlantis"));
		Assert.Contains("\"serverRows\":true", Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"]).Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
		_studio.Click("signin.look");
		Assert.False(_studio.Editor.ServerRows);
	}

	[AvaloniaFact]
	public async Task Accounts_and_list_servers_can_be_added_and_removed()
	{
		_studio.Click("explorer.connect");
		_studio.Click("signin.places");
		_studio.Type("Mine");
		_studio.Press(PhysicalKey.Tab);
		_studio.Type("example.test");
		_studio.Click("signin.go");
		Assert.Equal(["Alpaxis", "Local", "Mine"], _studio.Editor.Logins!.Places.Select(place => place.Name));
		_studio.Picture("10-list-servers");
		_studio.Click("signin.placeRemove:Mine");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.yes");
		Assert.Equal(["Alpaxis", "Local"], _studio.Editor.Logins.Places.Select(place => place.Name));
		_studio.Click("signin.account:Staff");
		_studio.Click("signin.remove");
		_studio.Click("confirm.yes");
		Assert.Empty(_studio.Editor.Logins.Accounts);
		await Task.CompletedTask;
	}

	[AvaloniaFact]
	public async Task Edits_and_saves_a_weapon()
	{
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("// new\n");
		Assert.StartsWith("*", _studio.Editor.Docs[_studio.Editor.Active].Title);
		_studio.Picture("4-weapon");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.StartsWith("// new\nfunction onCreated", StringComparison.Ordinal), "the saved weapon");
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == "-Shop", "the clean title");
		Assert.Equal("sword1.png", _nc.Weapons["-Shop"].Image);
	}

	[AvaloniaFact]
	public async Task Asks_before_it_replaces_a_weapon_someone_else_changed()
	{
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("// mine\n");
		_nc.Weapons["-Shop"] = ("sword1.png", "// theirs\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		_studio.Picture("5-conflict");
		Assert.Equal("// theirs\n", _nc.Weapons["-Shop"].Script);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _nc.Weapons["-Shop"].Script.StartsWith("// mine\n", StringComparison.Ordinal), "the replaced weapon");
	}

	[AvaloniaFact]
	public async Task Saves_a_level_without_adding_anything_to_it()
	{
		await ConnectAsync();
		await OpenFileAsync("start.nw");
		var level = _studio.Editor.ActiveLevel()!;
		_studio.Picture("3-level");
		Assert.Equal("", level.TilesetName);
		Assert.Equal(_studio.Assets.DefaultTileset, level.TilesetFile);
		await level.SaveAsync(_studio.Editor.Storage);
		Assert.Equal(Encoding.ASCII.GetString(Level()).TrimEnd('\n'), Encoding.ASCII.GetString(_game.Files["levels/start.nw"]).TrimEnd('\n'));
	}

	[AvaloniaFact]
	public async Task A_right_click_converts_a_file_or_a_folder_of_the_server()
	{
		await ConnectAsync();
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.Click("explorer:start.nw", MouseButton.Right);
		_studio.Picture("28-convert-file");
		_studio.Click("menu:Convert to .apx");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/start.apx"), "the new file");
		Assert.StartsWith("APXLEVEL 1\n", Encoding.UTF8.GetString(_game.Files["levels/start.apx"]), StringComparison.Ordinal);
		Assert.Equal(Level(), _game.Files["levels/start.nw"]);
		await _studio.ShownAsync("explorer:start.apx");
		Assert.Equal("Converted start.nw to start.apx; other files still link to start.nw", _studio.Editor.Status);
		_studio.Click("explorer:levels", MouseButton.Right);
		_studio.Click("menu:Convert Files in Here...");
		Assert.True(_studio.Editor.ShowConvert);
		_studio.Click("convert.replace");
		_studio.Click("convert.go");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_studio.Editor.ConvertRuns, "the folder");
		Assert.Equal("Converted 1 of 1 files", _studio.Editor.Status);
	}

	[AvaloniaFact]
	public async Task Draws_a_level_with_the_tileset_of_the_server()
	{
		_game.FolderRights.Add("r world/images/*");
		var image = new Alpaxis.Forge.Imaging.PixelImage(2048, 512);
		_game.Files["world/images/" + _studio.Assets.DefaultTileset] = Alpaxis.Forge.Imaging.ImageCodec.EncodePng(image);
		await ConnectAsync();
		await OpenFileAsync("start.nw");
		await _studio.WaitAsync(() => _studio.Editor.ActiveLevel()!.Tileset is { Width: 2048 }, "the tileset");
		Assert.False(_studio.Editor.ActiveLevel()!.Dirty);
	}

	[AvaloniaFact]
	public async Task Text_files_keep_their_line_ends()
	{
		await ConnectAsync();
		await OpenFileAsync("notes.txt");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("new ");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _game.Files["levels/notes.txt"].Length != 25, "the saved text");
		Assert.Equal("new first line\r\nsecond line\r\n", Encoding.ASCII.GetString(_game.Files["levels/notes.txt"]));
	}

	[AvaloniaFact]
	public async Task Notices_a_change_made_while_it_was_disconnected()
	{
		await ConnectAsync();
		await OpenFileAsync("notes.txt");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("mine ");
		_game.Connections[^1].Close();
		await _studio.ShownAsync("explorer.reconnect");
		_game.Files["levels/notes.txt"] = "theirs"u8.ToArray();
		_studio.Click("explorer.reconnect");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Test Land", "the connection");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		Assert.Equal("theirs", Encoding.ASCII.GetString(_game.Files["levels/notes.txt"]));
		_studio.Click("confirm.no");
		Assert.Equal("*notes.txt", _studio.Editor.Docs[_studio.Editor.Active].Title);
	}

	[AvaloniaFact]
	public async Task Asks_before_a_level_from_an_earlier_run_replaces_the_one_on_the_server()
	{
		var level = _studio.Editor.ActiveLevel()!;
		(level.Path, level.Dirty) = ("server:/Test Land/levels/start.nw", true);
		await ConnectAsync();
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		Assert.Equal(Level(), _game.Files["levels/start.nw"]);
	}

	[AvaloniaFact]
	public async Task A_weapon_may_be_named_with_a_star()
	{
		_nc.Weapons["*Flag"] = ("", "");
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:*Flag");
		_studio.Open("explorer:*Flag");
		await _studio.ShownAsync("script.editor");
		Assert.Equal("*Flag", _studio.Editor.Docs[_studio.Editor.Active].Title);
		_studio.Click("script.editor");
		_studio.Type("x");
		Assert.Equal("**Flag", _studio.Editor.Docs[_studio.Editor.Active].Title);
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == "*Flag", "the saved weapon");
		Assert.Equal("x", _nc.Weapons["*Flag"].Script);
	}

	[AvaloniaFact]
	public async Task The_explorer_follows_a_dragged_scrollbar()
	{
		for (var index = 0; index < 400; index++)
			_nc.Weapons[string.Create(System.Globalization.CultureInfo.InvariantCulture, $"-W{index:000}")] = ("", "");
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-W000");
		var track = _studio.Rects["explorer.bar"];
		_studio.Drag("explorer.bar", 10, track.Dy / 2);
		var first = _studio.Rects.Keys.First(key => key.StartsWith("explorer:-W", StringComparison.Ordinal));
		var row = int.Parse(first["explorer:-W".Length..], System.Globalization.CultureInfo.InvariantCulture);
		Assert.InRange(row, 185, 215);
		_studio.Drag("explorer.bar", track.Dy / 2, track.Dy);
		Assert.Contains("explorer:Players", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task Every_document_has_the_same_top_bar()
	{
		await ConnectAsync();
		var bar = _studio.Rects["toolbar"];
		await OpenFileAsync("notes.txt");
		Assert.Equal(bar, _studio.Rects["toolbar"]);
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.ShownAsync("mainToolbar:scriptBeautify");
		Assert.Equal(bar, _studio.Rects["toolbar"]);
		_studio.Picture("8-script-bar");
	}

	[AvaloniaFact]
	public async Task Chat_channels_have_their_own_tabs()
	{
		var accepted = new TaskCompletionSource<FakeConnection>();
		var welcome = _game.OnLoggedIn!;
		_game.OnLoggedIn = async connection =>
		{
			await welcome(connection);
			await FakeGameServer.SendAddPlayerAsync(connection, 16001, "irc:#help", "#help (4,1)", category: 3);
			accepted.TrySetResult(connection);
		};
		await ConnectAsync();
		_studio.Click("output.join");
		_studio.Type("staff");
		_studio.Press(PhysicalKey.Enter);
		await _studio.ShownAsync("output.tab:#staff");
		Assert.DoesNotContain("output:RC", _studio.Rects.Keys);
		_studio.Click("output.command");
		_studio.Type("hello there");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _studio.Editor.Channels[0].Lines.Any(line => line.Text == "<Staff>: hello there"), "my own line");
		Assert.Contains("irc privmsg #staff hello there", _game.ChatTexts);
		_studio.Click("explorer:Channels");
		await _studio.ShownAsync("explorer:#help");
		_studio.Open("explorer:#help");
		await _studio.ShownAsync("output.tab:#help");
		_studio.Click("output.tab:Output");
		Assert.Contains("output:RC", _studio.Rects.Keys);
		var server = await accepted.Task;
		await FakeGameServer.SendRcChatAsync(server, "New RC: Bob (Level Staff)");
		await FakeGameServer.SendRcChatAsync(server, "Bob: the sign in the inn is fixed, and the door behind it opens again: walk up to it, then press A to step through, or wait until the innkeeper lets you in");
		await FakeGameServer.SendRcChatAsync(server, "#ALERT The server restarts in 5 minutes");
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Alert && line.Text == "The server restarts in 5 minutes"), "the alert");
		_studio.Picture("14-output-colors");
		await FakeGameServer.SendServerTextAsync(server, "GameEngine", "irc", "privmsg", "Bob", "#staff", "is the shop done?");
		await FakeGameServer.SendServerTextAsync(server, "GameEngine", "irc", "privmsg", "Ann", "Staff", "psst");
		await _studio.ShownAsync("output.tab:Ann");
		_studio.Picture("11-channels");
		Assert.Equal(("#staff", 1), (_studio.Editor.Channels[0].Name, _studio.Editor.Channels[0].Unread));
		foreach (var opened in new[] { "Managers", "Police", "Graphics", "Levels", "Scripts", "Events" })
			await FakeGameServer.SendServerTextAsync(server, "GameEngine", "irc", "join", opened);
		await _studio.ShownAsync("output.tab:Events");
		Assert.DoesNotContain(_studio.Editor.Output, line => line.Text.Contains("Joined Managers", StringComparison.Ordinal));
		Assert.Equal(0, _studio.Editor.Channels.Single(known => known.Name == "Managers").Unread);
		await FakeGameServer.SendServerTextAsync(server, "GameEngine", "irc", "privmsg", "Bob", "Managers", "meeting at nine");
		await _studio.WaitAsync(() => _studio.Editor.Channels.Single(known => known.Name == "Managers").Unread == 1, "the line in Managers");
		_studio.Picture("22-staff-channels");
		_studio.Click("output.tab:Managers");
		_studio.Click("output.command");
		_studio.Type("coming");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _game.ChatTexts.Contains("irc privmsg Managers coming"), "the answer in Managers");
		_studio.Click("output.tab:#staff");
		Assert.Equal(0, _studio.Editor.Channels[0].Unread);
		_studio.Editor.Clock24 = true;
		_studio.Picture("12-channel");
		_studio.Click("output.leave:#help");
		await _studio.WaitAsync(() => _game.ChatTexts.Contains("irc part #help"), "leaving");
		Assert.DoesNotContain("output.tab:#help", _studio.Rects.Keys);
		Assert.Equal(["#staff"], _studio.Editor.ChatChannels);
		_studio.Click("explorer.disconnect");
		_game.ChatTexts.Clear();
		_game.OnLoggedIn = welcome;
		await ConnectAsync();
		await _studio.ShownAsync("output.tab:#staff");
		Assert.Contains("irc join #staff", _game.ChatTexts);
	}

	[AvaloniaFact]
	public async Task The_staff_chat_and_the_whole_output_can_be_hidden()
	{
		await ConnectAsync();
		_studio.Click("output:RC");
		Assert.Contains("RC", _studio.Editor.OutputHidden);
		_studio.Picture("6-without-rc");
		_studio.Click("output.fold");
		Assert.True(_studio.Editor.OutputFolded);
		Assert.DoesNotContain("output.command", _studio.Rects.Keys);
		_studio.Picture("7-folded");
		using var next = new Studio(settings: Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"]));
		Assert.Equal((true, true), (next.Editor.OutputFolded, next.Editor.OutputHidden.Contains("RC")));
		_studio.Click("output.fold");
		_studio.Click("output:RC");
		Assert.Empty(_studio.Editor.OutputHidden);
		Assert.Contains("output.command", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task Commands_go_to_the_staff_chat_and_answers_are_shown()
	{
		await ConnectAsync();
		_studio.Click("output.command");
		_studio.Type("/help");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _game.Connections.SelectMany(connection => connection.Received).Any(packet => packet.Text.Contains("/help", StringComparison.Ordinal)), "the command");
	}

	[AvaloniaFact]
	public async Task Closing_an_unsaved_weapon_asks_first()
	{
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-System");
		_studio.Open("explorer:-System");
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("x");
		_studio.Click("explorer.disconnect");
		await _studio.ShownAsync("confirm.box");
		_studio.Click("confirm.no");
		Assert.Equal("Test Land", _studio.Editor.ServerName);
	}

	private async Task OpenFileAsync(string name)
	{
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:" + name);
		_studio.Open("explorer:" + name);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == name, name);
	}
}

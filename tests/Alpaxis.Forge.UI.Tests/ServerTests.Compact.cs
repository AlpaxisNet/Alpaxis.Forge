using System.Text;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.UI.App;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private (int Width, int Height) WindowSize => (_studio.LastFrame.Window.Dx, _studio.LastFrame.Window.Dy);

	private bool SavedCompact => Encoding.UTF8.GetString(_studio.Host.Stored["settings.json"]).Replace(" ", "", StringComparison.Ordinal).Contains("\"compact\":true", StringComparison.Ordinal);

	[AvaloniaFact]
	public async Task The_list_windows_ask_the_server_again()
	{
		_nc.Weapons["-Shop"] = ("sword1.png", "");
		_nc.Classes["door"] = "";
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.SetCompact(true);
		async Task<TestWindow> OpenAsync(string list, string holds)
		{
			_studio.Click("titlebar:tbLists");
			_studio.Click("menu:" + list);
			var window = _studio.Host.Windows[^1];
			await ShowsAsync(window, holds);
			return window;
		}
		Task ShowsAsync(TestWindow window, string name) => _studio.WaitAsync(() =>
		{
			window.Draw();
			return window.Rects.ContainsKey("explorer:" + name);
		}, name);
		var files = await OpenAsync("Server Files", "levels");
		_game.FolderRights.Add("rw uploads/*");
		files.Click("list.refresh");
		await ShowsAsync(files, "uploads");
		Studio.Picture(files.Window, "419-list-refresh");
		_game.FolderRights.Add("rw sounds/*");
		await FakeGameServer.SendRcChatAsync(_game.Connections[^1], "boss has set rights of player other");
		await FakeGameServer.SendRcChatAsync(_game.Connections[^1], "boss has set rights of player " + _studio.Editor.Connections[0].Account);
		await ShowsAsync(files, "sounds");
		var weapons = await OpenAsync("Weapons", "-Shop");
		_nc.Weapons["-Bow"] = ("bow.png", "");
		weapons.Click("list.refresh");
		await ShowsAsync(weapons, "-Bow");
		var classes = await OpenAsync("Classes", "door");
		_nc.Classes["window"] = "";
		_nc.Classes.TryRemove("door", out _);
		classes.Click("list.refresh");
		await ShowsAsync(classes, "window");
		Assert.DoesNotContain("explorer:door", classes.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task The_small_window_opens_lists_and_scripts_in_windows_beside_it()
	{
		_nc.Weapons["-Shop"] = ("sword1.png", "function onCreated() {\n}\n");
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Editor.SetCompact(true);
		_studio.Draw();
		_studio.Editor.ShowExplorer = false;
		_studio.Click("titlebar:tbLists", MouseButton.Right);
		Assert.True(_studio.Editor.ShowExplorer);
		_studio.Click("titlebar:tbLists", MouseButton.Right);
		Assert.False(_studio.Editor.ShowExplorer);
		_studio.Click("titlebar:tbLists");
		_studio.Picture("414-compact-lists");
		_studio.Click("menu:Player List");
		var players = Assert.Single(_studio.Host.Windows);
		players.Draw();
		Assert.Contains(players.Rects.Keys, name => name.StartsWith("float:players", StringComparison.Ordinal));
		_studio.Click("titlebar:tbLists");
		_studio.Click("menu:Weapons");
		var list = _studio.Host.Windows[^1];
		list.Draw();
		Studio.Picture(list.Window, "415-weapons-list");
		Assert.StartsWith("Weapons (", list.Title, StringComparison.Ordinal);
		list.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Host.Windows.Count == 3, "the window of the script");
		var script = _studio.Host.Windows[^1];
		script.Draw();
		_studio.Draw();
		Studio.Picture(script.Window, "416-script-beside");
		_studio.Picture("417-compact-stays");
		Assert.True(_studio.Editor.Compact);
		Assert.Equal(-1, _studio.Editor.Active);
		Assert.Contains("-Shop", script.Title, StringComparison.Ordinal);
		var docs = _studio.Editor.Docs.Count;
		script.Click("winClose");
		_studio.Draw();
		Assert.Equal((docs - 1, 2, -1, true), (_studio.Editor.Docs.Count, _studio.Host.Windows.Count, _studio.Editor.Active, _studio.Editor.Compact));
		Assert.DoesNotContain(_studio.Editor.Docs, doc => doc.Title.Contains("-Shop", StringComparison.Ordinal));
		list.Draw();
		list.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Host.Windows.Count == 3, "the window of the script again");
		script = _studio.Host.Windows[^1];
		script.Draw();
		var raised = script.Raised;
		list.Open("explorer:-Shop");
		_studio.Draw();
		Assert.Equal((3, -1, true), (_studio.Host.Windows.Count, _studio.Editor.Active, _studio.Editor.Compact));
		Assert.True(script.Raised > raised);
		script.Click(new Point(script.Rects["tab:0"].Max.X - 15, script.Rects["tab:0"].Min.Y + script.Rects["tab:0"].Dy / 2));
		script.Draw();
		_studio.Draw();
		_studio.Draw();
		Assert.Equal((docs - 1, 2, -1, true), (_studio.Editor.Docs.Count, _studio.Host.Windows.Count, _studio.Editor.Active, _studio.Editor.Compact));
		list.Draw();
		list.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Host.Windows.Count == 3, "the window of the script once more");
		script = _studio.Host.Windows[^1];
		script.Draw();
		_studio.Editor.Docs.Single(doc => doc.Title.Contains("-Shop", StringComparison.Ordinal)).Script!.Dirty = true;
		script.Click("winClose");
		_studio.Draw();
		Assert.True(_studio.Editor.ShowConfirm);
		Assert.Contains(_studio.Editor.Docs, doc => doc.Title.Contains("-Shop", StringComparison.Ordinal));
		var ask = _studio.Host.Windows[^1];
		ask.Draw();
		ask.Click("confirm.yes");
		script.Draw();
		_studio.Draw();
		Assert.Equal((docs - 1, 2, -1), (_studio.Editor.Docs.Count, _studio.Host.Windows.Count, _studio.Editor.Active));
		foreach (var window in _studio.Host.Windows.ToList())
			window.Close();
		_studio.Draw();
	}

	[AvaloniaFact]
	public async Task Lists_of_scripts_have_buttons_to_add_and_delete()
	{
		_nc.Weapons["-Shop"] = ("sword1.png", "function onCreated() {\n}\n");
		_nc.Weapons["-Bank"] = ("", "function onCreated() {\n}\n");
		_nc.Weapons["-Keep"] = ("", "function onCreated() {\n}\n");
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Editor.ExplorerWidth = 46;
		_studio.Draw();
		_studio.Click("strip:NPCs");
		var npcs = Assert.Single(_studio.Host.Windows);
		npcs.Draw();
		Studio.Picture(npcs.Window, "441-npcs-window");
		Assert.Contains("list.Warp", npcs.Rects.Keys);
		npcs.Close();
		_studio.Draw();
		_studio.Click("strip:Weapons");
		var list = Assert.Single(_studio.Host.Windows);
		list.Draw();
		list.Click("list.delete");
		_studio.Draw();
		Assert.Single(_studio.Host.Windows);
		list.Click("list.add");
		_studio.Draw();
		var form = _studio.Host.Windows[^1];
		Assert.NotSame(list, form);
		form.Close();
		_studio.Draw();
		list.Draw();
		list.Click("explorer:-Shop");
		list.Draw();
		Studio.Picture(list.Window, "442-weapons-buttons");
		list.Click("list.delete");
		_studio.Draw();
		var ask = _studio.Host.Windows[^1];
		Assert.NotSame(list, ask);
		ask.Draw();
		ask.Click("confirm.yes");
		await _studio.WaitAsync(() => !_nc.Weapons.ContainsKey("-Shop"), "the deleted weapon");
		Assert.True(_nc.Weapons.ContainsKey("-Bank") && _nc.Weapons.ContainsKey("-Keep"));
		foreach (var window in _studio.Host.Windows.ToList())
			window.Close();
		_studio.Draw();
	}

	[AvaloniaFact]
	public async Task Windows_of_the_side_bar_close_by_themselves_until_they_are_moved()
	{
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.ExplorerWidth = 46;
		_studio.Draw();
		TestWindow Open(string icon)
		{
			_studio.Click(icon);
			var window = _studio.Host.Windows[^1];
			window.Draw();
			return window;
		}
		Open("strip:Weapons").Leave();
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		_studio.Click("strip:Weapons");
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		Open("strip:Weapons");
		Open("strip:NPCs");
		_studio.Draw();
		Assert.StartsWith("NPCs", Assert.Single(_studio.Host.Windows).Title, StringComparison.Ordinal);
		_studio.Click("output.command");
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		var kept = Open("strip:Weapons");
		kept.MoveTitle(kept.Rects.Keys.First(name => name.StartsWith("float.title:", StringComparison.Ordinal)), new Geometry.PointI(900, 500));
		kept.Leave();
		_studio.Click("output.command");
		_studio.Draw();
		Assert.Same(kept, Assert.Single(_studio.Host.Windows));
		_studio.Click("strip:Weapons");
		Assert.Same(kept, Assert.Single(_studio.Host.Windows));
		kept.Close();
		_studio.Draw();
	}

	[AvaloniaFact]
	public async Task Icons_of_the_side_bar_open_windows_in_the_normal_view()
	{
		_nc.Weapons["-Shop"] = ("sword1.png", "function onCreated() {\n}\n");
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.ExplorerWidth = 46;
		_studio.Draw();
		Assert.False(_studio.Editor.Compact);
		Assert.NotNull(_studio.Editor.ActiveLevel());
		_studio.Click("strip.objects");
		var objects = Assert.Single(_studio.Host.Windows);
		var icon = _studio.Rects["strip.objects"];
		Assert.Equal(_studio.Host.Place + new PointI(icon.Max.X + 6, icon.Min.Y), objects.Place);
		objects.Draw();
		objects.Draw();
		Studio.Picture(objects.Window, "431-objects-window");
		Assert.DoesNotContain("explorer.search", objects.Rects.Keys);
		Assert.DoesNotContain("flyout", _studio.Rects.Keys);
		foreach (var window in _studio.Host.Windows.ToList())
			window.Close();
		_studio.Draw();
		_studio.Click("strip.server:Test Land");
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		_studio.Click("strip.server:Test Land", MouseButton.Right);
		_studio.Click("menu:Open in a Window");
		var explorer = Assert.Single(_studio.Host.Windows);
		explorer.Draw();
		Studio.Picture(explorer.Window, "432-explorer-window");
		Assert.Contains("explorer.search", explorer.Rects.Keys);
		_studio.Click("strip:Weapons");
		var list = _studio.Host.Windows[^1];
		list.Draw();
		Studio.Picture(list.Window, "433-weapons-window");
		Assert.Contains(list.Rects.Keys, name => name.StartsWith("float.icon:", StringComparison.Ordinal));
		Assert.StartsWith("Weapons (", list.Title, StringComparison.Ordinal);
		Assert.DoesNotContain("flyout", _studio.Rects.Keys);
		foreach (var window in _studio.Host.Windows.ToList())
			window.Close();
		_studio.Draw();
	}

	[AvaloniaFact]
	public async Task Dialogs_of_the_small_window_have_windows_of_their_own()
	{
		await ConnectAsync();
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.SetCompact(true);
		_studio.Draw();
		_studio.Click("titlebar:tbSettings");
		_studio.Draw();
		var settings = Assert.Single(_studio.Host.Windows);
		settings.Draw();
		Assert.Equal("Settings", settings.Title);
		Assert.DoesNotContain("settings.box", _studio.Rects.Keys);
		Assert.Equal(new Geometry.RectI(default, new Geometry.PointI((int)settings.Window.Width, (int)settings.Window.Height)), settings.Rects["settings.box"]);
		settings.Click("settings.tab:Server");
		Studio.Picture(settings.Window, "420-settings-window");
		settings.Click("settingsReset");
		settings.Draw();
		var confirm = _studio.Host.Windows[^1];
		confirm.Draw();
		Studio.Picture(confirm.Window, "421-confirm-window");
		Assert.Equal((2, "Confirm"), (_studio.Host.Windows.Count, confirm.Title));
		confirm.Click("confirm.no");
		settings.Draw();
		Assert.True(_studio.Editor.ShowSettings);
		Assert.Same(settings, Assert.Single(_studio.Host.Windows));
		settings.Click("settingsCancel");
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		_studio.Editor.ShowSignIn = true;
		_studio.Draw();
		var servers = Assert.Single(_studio.Host.Windows);
		servers.Draw();
		Studio.Picture(servers.Window, "422-servers-window");
		servers.Close();
		_studio.Draw();
		Assert.False(_studio.Editor.ShowSignIn);
		Assert.Empty(_studio.Host.Windows);
		_studio.Editor.ShowExplorer = true;
		_studio.Editor.ExplorerWidth = 46;
		_studio.Draw();
		_studio.Click("strip:Weapons");
		var list = Assert.Single(_studio.Host.Windows);
		list.Draw();
		Assert.StartsWith("Weapons", list.Title, StringComparison.Ordinal);
		_studio.Click("strip.server:Test Land");
		_studio.Draw();
		Assert.Empty(_studio.Host.Windows);
		_studio.Click("strip.own");
		var explorer = _studio.Host.Windows[^1];
		explorer.Draw();
		Studio.Picture(explorer.Window, "423-explorer-window");
		Assert.Equal((1, "Explorer"), (_studio.Host.Windows.Count, explorer.Title));
		Assert.Contains("explorer.search", explorer.Rects.Keys);
		Assert.DoesNotContain("flyout", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task A_server_is_chosen_in_a_window_of_its_own()
	{
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		_studio.Host.CanOpenWindows = true;
		_studio.Editor.Logins!.Save(0, "Staff", "secret", _studio.Editor.Logins.Places[1]);
		_studio.Click("explorer.connect");
		_studio.Draw();
		var servers = Assert.Single(_studio.Host.Windows);
		await _studio.WaitAsync(() =>
		{
			servers.Draw();
			return servers.Rects.ContainsKey("signin.server:Test Land");
		}, "the servers");
		Studio.Picture(servers.Window, "424-choose-server");
		servers.Open("signin.server:Test Land");
		await _studio.WaitAsync(() => _studio.Editor.ServerName == "Test Land", "the connection");
		await _studio.ShownAsync("explorer:Weapons");
		Assert.Empty(_studio.Host.Windows);
	}

	[AvaloniaFact]
	public async Task A_server_is_used_in_a_small_window()
	{
		await ConnectAsync();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((true, -1, (760, 500), true), (_studio.Editor.Compact, _studio.Editor.Active, WindowSize, SavedCompact));
		Assert.DoesNotContain(_studio.Rects.Keys, name => name.StartsWith("mainToolbar:", StringComparison.Ordinal) || name is "output.fold" or "titlebar:tbParticle" or "tabs");
		Assert.Equal(_studio.LastFrame.Window.Max.Y, _studio.Rects["output"].Max.Y);
		_studio.Click("output.command");
		_studio.Type("hello from the small window");
		_studio.Press(PhysicalKey.Enter);
		Assert.Equal("hello from the small window", (await _game.Connections[^1].WaitForPacketAsync(ClientPacketId.RcChat)).Text);
		_studio.Picture("350-compact-chat");
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Editor.Active >= 0, "the script");
		_studio.Picture("351-compact-script");
		Assert.Equal((true, DocKind.Script), (_studio.Editor.Compact, _studio.Editor.Docs[_studio.Editor.Active].Kind));
		Assert.Contains("mainToolbar:save", _studio.Rects.Keys);
		Assert.Contains("tab:0", _studio.Rects.Keys);
		Assert.DoesNotContain("tab:1", _studio.Rects.Keys);
		_studio.Click("mainToolbar:scriptFind");
		Assert.Contains("find", _studio.Rects.Keys);
		_studio.Click("output.fold");
		_studio.Picture("352-compact-folded");
		_studio.Click("tab:0", MouseButton.Right);
		Assert.Contains("menu:Close", _studio.Rects.Keys);
		Assert.DoesNotContain("menu:Close Others", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
		_studio.Click("tab.close:0");
		_studio.Draw();
		Assert.Equal((true, -1), (_studio.Editor.Compact, _studio.Editor.Active));
		Assert.Contains("output.command", _studio.Rects.Keys);
		_studio.Click("titlebar:tbSettings");
		_studio.Picture("353-compact-settings");
		_studio.Editor.CloseModals();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((false, 0, (1500, 900), false), (_studio.Editor.Compact, _studio.Editor.Active, WindowSize, SavedCompact));
		Assert.Contains("mainToolbar:save", _studio.Rects.Keys);
		_studio.Host.CanResize = true;
		_studio.Click("output.compact");
		_studio.Resize(620, 400);
		_studio.Draw();
		_studio.Picture("356-compact-smaller");
		_studio.Click("output.compact");
		_studio.Draw();
		_studio.Click("output.compact");
		_studio.Draw();
		Assert.Equal((true, (620, 400)), (_studio.Editor.Compact, WindowSize));
	}

	[AvaloniaFact]
	public async Task Opening_a_level_brings_the_editor_back()
	{
		await ConnectAsync();
		_studio.Click("output.compact");
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
		_studio.Open("explorer:start.nw");
		await _studio.WaitAsync(() => !_studio.Editor.Compact, "the whole editor");
		Assert.Equal("start.nw", _studio.Editor.ActiveLevel()?.Name);
	}

	[AvaloniaFact]
	public void The_small_window_comes_back_at_the_next_start()
	{
		using var next = new Studio(settings: "{\"tutorials\":[\"forge\",\"explorer\"],\"compact\":true,\"compactWidth\":700,\"compactHeight\":420}", session: Encoding.UTF8.GetBytes("{\"tabs\":[{\"kind\":" + (int)DocKind.Particle + ",\"title\":\"Particle Emulator\"}],\"active\":0}"));
		next.Draw();
		next.Draw();
		Assert.Equal((true, -1, 700, 420), (next.Editor.Compact, next.Editor.Active, next.LastFrame.Window.Dx, next.LastFrame.Window.Dy));
		next.Picture("354-compact-start");
		next.Click("compact.connect");
		next.Picture("355-compact-sign-in");
		Assert.True(next.Editor.ShowSignIn);
		next.Editor.CloseModals();
		next.Click("output.compact");
		next.Draw();
		Assert.Equal((false, DocKind.Particle), (next.Editor.Compact, next.Editor.Docs[next.Editor.Active].Kind));
	}
}

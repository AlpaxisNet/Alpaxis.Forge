using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.App;
using Alpaxis.Forge.UI.Toolkit;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Entry = Avalonia.Controls.MenuItem;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task The_icon_beside_the_clock_follows_the_servers_and_their_messages()
	{
		TrayContent Tray() => _studio.Host.Tray!;
		void Choose(string text) => Tray().Items.Single(item => item.Text == text).Chosen!();
		_studio.Draw();
		Assert.Equal(["Open", "Server List", "", "Quit"], Tray().Items.Select(item => item.Text));
		var client = await OpenPlayersAsync();
		await _studio.WaitAsync(() => _studio.Host.Tray is { Hint: var hint } && hint.StartsWith("Test Land: ", StringComparison.Ordinal), "the icon");
		Assert.Null(Tray().Waiting);
		await _studio.WaitAsync(() => Tray().Items.Any(item => item.Text == "Server List"), "the NPC server");
		Assert.Equal(["Open", "Server List", "Sign out", "", "Test Land", "Sign out Test Land", "", "Quit"], Tray().Items.Select(item => item.Text));
		Assert.Equal([("Test Land", true)], Tray().Items.Where(item => item.Marked is not null).Select(item => (item.Text, item.Marked!.Value)));
		await FakeGameServer.SendPrivateMessageAsync(client, 3, "are you there?");
		await _studio.WaitAsync(() => Tray().Waiting is not null, "the waiting message");
		Assert.Equal("Latest Private Message", Tray().Items[3].Text);
		Tray().Waiting!();
		await _studio.ShownAsync("float:talk:Ann");
		Assert.Equal(1, _studio.Host.Raised);
		await _studio.WaitAsync(() => Tray().Waiting is null, "the message to be read");
		Choose("Open");
		Assert.Equal(2, _studio.Host.Raised);
		Choose("Server List");
		await _studio.WaitAsync(() => _studio.Editor.ShowSignIn, "the server list");
		Assert.Equal(3, _studio.Host.Raised);
		Choose("Quit");
		Assert.True(_studio.Host.Closed);
		Choose("Sign out Test Land");
		await _studio.WaitAsync(() => _studio.Editor.Connections.Count == 0, "the end of the connection");
		Assert.Equal((3, "Alpaxis Forge"), (_studio.Host.Raised, Tray().Hint));
	}

	[AvaloniaFact]
	public async Task Signing_out_beside_the_clock_brings_the_window_only_for_a_question()
	{
		await ConnectAsync();
		_studio.Editor.OpenStudioFile(Alpaxis.Forge.Remote.ServerPath.Of("Test Land", "levels/notes.txt"));
		await _studio.ShownAsync("script.editor");
		_studio.Click("script.editor");
		_studio.Type("x");
		_studio.Host.Tray!.Items.Single(item => item.Text == "Sign out").Chosen!();
		_studio.Draw();
		Assert.True(_studio.Editor.ShowConfirm);
		Assert.Equal(1, _studio.Host.Raised);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _studio.Editor.Connections.Count == 0, "the end of the connection");
	}

	[AvaloniaFact]
	public async Task Closing_hides_the_program_while_a_server_is_connected()
	{
		_studio.Host.HasTray = true;
		Assert.False(_studio.Editor.HideInstead());
		await ConnectAsync();
		_studio.Click("winClose");
		Assert.Equal((1, false), (_studio.Host.Hidden, _studio.Host.Closed));
		OpenSettings("Server");
		_studio.Picture("440-settings-tray");
		_studio.Click("settings.option:closetotray");
		_studio.Click("settingsOK");
		Assert.Contains("closetotray=false", File.ReadAllText(OptionFile), StringComparison.Ordinal);
		_studio.Click("winClose");
		Assert.Equal((1, true), (_studio.Host.Hidden, _studio.Host.Closed));
	}

	[AvaloniaFact]
	public void The_program_hides_without_a_server_when_that_is_switched_on()
	{
		_studio.Host.HasTray = true;
		if (_studio.Editor.ShowConfirm)
			_studio.Click("confirm.no");
		PickTheme("Dark", "Solarized Dark");
		_studio.Draw();
		Assert.Equal(_studio.Editor.Theme, _studio.Host.Tray!.Look);
		_studio.Host.Tray.Items.Single(item => item.Text == "Hide").Chosen!();
		Assert.Equal(1, _studio.Host.Hidden);
		OpenSettings("Server");
		_studio.Click("settings.option:closetotrayalone");
		_studio.Click("settingsOK");
		_studio.Click("winClose");
		Assert.Equal((2, false), (_studio.Host.Hidden, _studio.Host.Closed));
	}

	[AvaloniaFact]
	public async Task The_look_for_a_new_version_can_be_switched_off()
	{
		_studio.Host.CanCheckForUpdates = true;
		await ConnectAsync();
		Assert.Contains("Check for Updates", _studio.Host.Tray!.Items.Select(item => item.Text));
		OpenSettings("Server");
		_studio.Wheel("settings.panel", 60);
		_studio.Click("settings.option:checkforupdates");
		_studio.Click("settingsOK");
		Assert.Contains("checkforupdates=false", File.ReadAllText(OptionFile), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public void The_menu_of_the_icon_has_the_look_of_the_program()
	{
		MenuLook.Use(Avalonia.Application.Current!.Resources, Palette.Default);
		var menu = new MenuFlyoutPresenter { ItemsSource = new Control[] { new Entry { Header = "Open" }, new Entry { Header = "-" }, new Entry { Header = "Test_Land", ToggleType = MenuItemToggleType.Radio, IsChecked = true }, new Separator(), new Entry { Header = "Quit" } } };
		var window = new Window { Content = menu, SizeToContent = SizeToContent.WidthAndHeight };
		window.Show();
		using var frame = window.CaptureRenderedFrame()!;
		if (Environment.GetEnvironmentVariable("FORGE_TEST_PICTURES") is { Length: > 0 } folder)
			frame.Save(Path.Combine(folder, "332-tray-menu.png"));
		Assert.True(menu.Bounds.Width >= 180);
		Assert.Equal(5, menu.GetRealizedContainers().Count());
		Assert.All(menu.GetRealizedContainers(), row => Assert.True(row.Bounds.Height > 0));
		Assert.Equal(["Open", "Test_Land", "Quit"], menu.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
		window.Close();
	}

	[AvaloniaFact]
	public void The_icon_with_a_dot_keeps_the_picture()
	{
		var picture = _studio.Assets.Image("favicon.png")!;
		var marked = TrayContent.WithDot(picture);
		Assert.Equal((picture.Width, picture.Height), (marked.Width, marked.Height));
		var corner = ((picture.Height * 3 / 4 * picture.Width) + (picture.Width * 3 / 4)) * 4;
		Assert.Equal([0xe5, 0x39, 0x35, 0xff], marked.Pixels[corner..(corner + 4)]);
		Assert.Equal(picture.Pixels[..(picture.Width * picture.Height)], marked.Pixels[..(picture.Width * picture.Height)]);
		if (Environment.GetEnvironmentVariable("FORGE_TEST_PICTURES") is { Length: > 0 } folder)
			File.WriteAllBytes(Path.Combine(folder, "327-tray-icon.png"), ImageCodec.EncodePng(marked));
	}
}

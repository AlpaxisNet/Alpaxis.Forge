using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Protocol.Testing;
using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	[AvaloniaFact]
	public async Task A_picture_is_shown_while_the_pointer_rests_on_its_file()
	{
		var image = new PixelImage(48, 32);
		for (var at = 0; at < image.Pixels.Length; at += 4)
			(image.Pixels[at], image.Pixels[at + 3]) = (0xff, 0xff);
		_game.Files["levels/red.png"] = ImageCodec.EncodePng(image);
		_game.Files["levels/broken.png"] = "no picture"u8.ToArray();
		await ConnectAsync();
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:red.png");
		_studio.MoveTo("explorer:red.png");
		Assert.DoesNotContain("picture:red.png", _studio.Rects.Keys);
		await _studio.ShownAsync("picture:red.png");
		_studio.Picture("320-file-picture");
		Assert.DoesNotContain(_studio.Editor.Docs, doc => doc.Title == "red.png");
		_studio.MoveTo("explorer:broken.png");
		_studio.Draw();
		Assert.DoesNotContain("picture:red.png", _studio.Rects.Keys);
		_game.Files["levels/red.png"] = ImageCodec.EncodePng(new PixelImage(8, 8));
		_studio.Open("explorer:red.png");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "red.png"), "the picture's tab");
	}

	[AvaloniaFact]
	public async Task A_folder_is_shown_with_a_small_picture_of_each_file()
	{
		for (var number = 0; number < 40; number++)
		{
			var image = new PixelImage(16 + number * 8, 32);
			for (var at = 0; at < image.Pixels.Length; at += 4)
				(image.Pixels[at + number % 3], image.Pixels[at + 3]) = (0xff, 0xff);
			_game.Files[$"levels/pic{number:00}.png"] = ImageCodec.EncodePng(image);
		}
		_game.Files["levels/broken.png"] = "no picture"u8.ToArray();
		var accepted = new TaskCompletionSource<FakeConnection>();
		var welcome = _game.OnLoggedIn!;
		_game.OnLoggedIn = async connection =>
		{
			await welcome(connection);
			accepted.TrySetResult(connection);
		};
		await ConnectAsync();
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels", MouseButton.Right);
		_studio.Click("menu:Show Thumbnails");
		await _studio.ShownAsync("thumbnail.picture:pic00.png");
		await _studio.ShownAsync("thumbnail.picture:pic10.png");
		_studio.Picture("328-thumbnails");
		var client = await accepted.Task;
		Assert.True(client.Received.Count(packet => packet.Id == (int)ClientPacketId.FileBrowserCd) <= 3);
		Assert.DoesNotContain("thumbnail.picture:broken.png", _studio.Rects.Keys);
		Assert.DoesNotContain("thumbnail:pic39.png", _studio.Rects.Keys);
		Assert.DoesNotContain(client.Received, packet => packet.Id == (int)ClientPacketId.FileBrowserDown && packet.Text == "pic39.png");
		_studio.Wheel("thumbnail:pic00.png", 3000);
		await _studio.ShownAsync("thumbnail.picture:pic39.png");
		_studio.Click("thumbnails.search");
		_studio.Type("pic07");
		await _studio.ShownAsync("thumbnail.picture:pic07.png");
		Assert.DoesNotContain("thumbnail:pic08.png", _studio.Rects.Keys);
		_studio.Click("thumbnail:pic07.png", MouseButton.Right);
		Assert.Contains("menu:Copy Name", _studio.Rects.Keys);
		_studio.Picture("329-thumbnail-menu");
		_studio.Click("menu:Copy Name");
		_studio.Open("thumbnail:pic07.png");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "pic07.png"), "the picture's tab");
		_studio.Click("thumbnails.up");
		await _studio.ShownAsync("thumbnail:levels");
		_studio.Open("thumbnail:levels");
		await _studio.ShownAsync("thumbnail.picture:pic00.png");
	}

	[AvaloniaFact]
	public async Task Words_become_pictures_and_emoji_are_put_into_the_line()
	{
		var accepted = new TaskCompletionSource<FakeConnection>();
		var welcome = _game.OnLoggedIn!;
		_game.OnLoggedIn = async connection =>
		{
			await welcome(connection);
			accepted.TrySetResult(connection);
		};
		await ConnectAsync();
		await FakeGameServer.SendRcChatAsync(await accepted.Task, "Bob: hi Kappa and :v or PMNormal but not Kappas");
		await _studio.ShownAsync("emote:Kappa");
		Assert.Contains("emote::v", _studio.Rects.Keys);
		_studio.Click("output.command");
		_studio.Type("ab");
		_studio.Press(PhysicalKey.ArrowLeft);
		_studio.Click("output.emoji");
		_studio.Picture("321-emoji");
		_studio.Click("emoji:👍");
		Assert.Equal("a👍b", _studio.Editor.CommandLine);
		_studio.Type("c");
		Assert.Equal("a👍cb", _studio.Editor.CommandLine);
		_studio.Click("output.emoji");
		_studio.Click("output.lines");
		Assert.DoesNotContain("emoji", _studio.Rects.Keys);
		_studio.Picture("322-emotes");
		var row = _studio.Rects["emote:Kappa"];
		OpenSettings("Server");
		_studio.Wheel("settings.panel", 2000);
		_studio.Picture("323-server-settings");
		Fill("chatfontfamily", "Arial");
		Fill("chatfontsize", "15");
		_studio.Click("settingsOK");
		_studio.Draw();
		Assert.True(_studio.Rects["emote:Kappa"].Dy > row.Dy);
		_studio.Picture("324-chat-font");
	}

	[AvaloniaFact]
	public async Task The_loaded_levels_are_listed()
	{
		_nc.Npcs[10023] = ("Guard", "OBJECT", "start.nw");
		await ConnectAsync();
		_studio.Click("explorer:NPCs");
		await _studio.ShownAsync("explorer:Guard");
		_studio.Click("explorer:NPCs", MouseButton.Right);
		_studio.Click("menu:Loaded Levels");
		await _studio.WaitAsync(() => _studio.Editor.Docs.Any(doc => doc.Title == "Loaded Levels"), "the levels");
		await _studio.WaitAsync(() => Script.Editor.Editor.Text.TrimEnd() == "start.nw\ncave one.nw", "their names");
	}
}

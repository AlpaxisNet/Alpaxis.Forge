using System.Text;
using Alpaxis.Forge.Protocol.Wire;
using Alpaxis.Forge.Protocol.Testing;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private string OptionFile => Path.Combine(_folder, "control2config.txt");

	private void OpenSettings(string tab)
	{
		_studio.Editor.ShowSettings = true;
		_studio.Draw();
		_studio.Click("settings.tab:" + tab);
	}

	private void Fill(string option, string text)
	{
		_studio.Click("settings.option:" + option);
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public async Task The_settings_hold_the_options_of_connections_and_scripts()
	{
		File.WriteAllText(OptionFile, "nick=Someone\r\nnickname=Builder\r\nshowlinenumbers=true\r\n");
		_studio.Editor.Logins!.LoadOptions();
		_studio.Host.McpFolder = Path.Combine(_folder, "mcp");
		Directory.CreateDirectory(_studio.Host.McpFolder);
		_studio.Editor.StartMcp();
		await ConnectAsync();
		var client = _game.Connections[^1];
		await client.WaitForPacketAsync(ClientPacketId.PlayerProps, packet => Encoding.Latin1.GetString(packet.Payload) == " 'Builder");
		foreach (var tab in new[] { "General", "Canvas", "Server", "Script", "Format", "MCP", "Keybinds" })
		{
			OpenSettings(tab);
			_studio.Picture("40-settings-" + tab.ToLowerInvariant());
			_studio.Click("settingsCancel");
		}
		Assert.Equal("nick=Someone\r\nnickname=Builder\r\nshowlinenumbers=true\r\n", File.ReadAllText(OptionFile));
		OpenSettings("Server");
		Fill("nickname", "Painter");
		_studio.Click("settings.option:nomassmessages");
		_studio.Click("settings.tab:Script");
		_studio.Click("settings.option:showlinenumbers");
		Fill("scripttabwidth", "4");
		_studio.Click("settingsOK");
		Assert.False(_studio.Editor.ShowSettings);
		var stored = File.ReadAllLines(OptionFile);
		Assert.Contains("nick=Someone", stored);
		Assert.Contains("nickname=Painter", stored);
		Assert.Contains("nomassmessages=true", stored);
		Assert.Contains("showlinenumbers=false", stored);
		Assert.Contains("scripttabwidth=4", stored);
		await client.WaitForPacketAsync(ClientPacketId.PlayerProps, packet => Encoding.Latin1.GetString(packet.Payload) == " 'Painter");
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Script is not null, "the script");
		_studio.Draw();
		var editor = _studio.Editor.Docs[^1].Script!.Editor;
		Assert.Equal((false, 4), (editor.LineNumbers, editor.Editor.TabWidth));
	}

	[AvaloniaFact]
	public void Defaults_put_back_only_the_page_that_is_shown()
	{
		File.WriteAllText(OptionFile, "nickname=Builder\r\nformatindentwidth=7\r\nlsp=false\r\n");
		_studio.Editor.Logins!.LoadOptions();
		OpenSettings("Format");
		_studio.Click("settingsDefaults");
		_studio.Click("settingsOK");
		var stored = File.ReadAllText(OptionFile);
		Assert.DoesNotContain("formatindentwidth=7", stored, StringComparison.Ordinal);
		Assert.Contains("lsp=false", stored, StringComparison.Ordinal);
		Assert.Contains("nickname=Builder", stored, StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task The_lines_of_the_NPC_server_can_have_their_own_tab()
	{
		await ConnectAsync();
		await _studio.ShownAsync("explorer:Classes");
		await (await _nc.WaitForConnectionAsync()).SendTextAsync(ServerPacketId.RcChat, "Script of -Shop: hello from the NPC server");
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Source == Remote.OutputSource.Nc), "a line of the NPC server");
		Assert.DoesNotContain("output.tab:NC", _studio.Rects.Keys);
		OpenSettings("Server");
		_studio.Click("settings.option:separatenc");
		_studio.Click("settings.option:rctimestamps");
		_studio.Click("settingsOK");
		_studio.Picture("41-output-apart");
		Assert.DoesNotContain("output:NC", _studio.Rects.Keys);
		_studio.Click("output.tab:NC");
		_studio.Picture("42-output-nc");
		Assert.DoesNotContain("commandTarget", _studio.Rects.Keys);
	}

	[AvaloniaFact]
	public async Task Text_of_the_output_is_selected_and_copied()
	{
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text == "Welcome to the staff chat."), "the welcome");
		foreach (var line in new[] { "Ann: is the bridge done?", "Bob: nearly" })
			await FakeGameServer.SendRcChatAsync(_game.Connections[^1], line);
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text == "Bob: nearly"), "the talk");
		_studio.Click("output.lines");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Picture("44-output-selected");
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		var copied = (await _studio.ClipboardAsync())!.Split('\n');
		Assert.Contains(copied, line => line.EndsWith("Ann: is the bridge done?", StringComparison.Ordinal));
		Assert.Contains(copied, line => System.Text.RegularExpressions.Regex.IsMatch(line, "^[0-9:]+ [AP]M Bob: nearly$"));
		_studio.Drag("output.lines", 4, 14);
		_studio.Picture("45-output-part");
		_studio.Click("output.lines", MouseButton.Right);
		Assert.Contains("popupMenu.menu", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
	}

	[AvaloniaFact]
	public async Task Copied_output_keeps_all_its_spaces()
	{
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text.StartsWith("Connected to the NPC server", StringComparison.Ordinal)), "the NPC server");
		_studio.Click("output.clear");
		foreach (var line in new[] { "Ann: list", "Cid: one        two\tthree" })
			await FakeGameServer.SendRcChatAsync(_game.Connections[^1], line);
		await _studio.WaitAsync(() => _studio.Editor.Output.Count == 2, "the talk");
		_studio.Drag("output.lines", 10, 16);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		Assert.EndsWith(" Cid: one        two\tthree", await _studio.ClipboardAsync(), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task File_transfers_have_their_own_tab()
	{
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Source == Remote.OutputSource.Files), "a line about files");
		_studio.Click("output.lines");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		Assert.DoesNotContain("File Browser", await _studio.ClipboardAsync(), StringComparison.Ordinal);
		Assert.DoesNotContain("output.tab:Files", _studio.Rects.Keys);
		_studio.Click("output:Files");
		Assert.Contains("output.tab:Files", _studio.Rects.Keys);
		_studio.Picture("46-output-files");
		_studio.Click("output.lines");
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.C, RawInputModifiers.Control);
		Assert.Contains("File Browser", await _studio.ClipboardAsync(), StringComparison.Ordinal);
		Assert.DoesNotContain("staff chat", await _studio.ClipboardAsync(), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task The_script_window_of_levels_and_animations_has_the_same_help()
	{
		await ConnectAsync();
		var animation = new Alpaxis.Forge.Gani.Animation { Script = "function onPlayerEnters() {\n  temp.speed = 5;\n}\n" };
		_studio.Editor.OpenGaniScript(_studio.Editor.Docs[0], animation);
		_studio.Draw();
		_studio.Click("npcEditor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type("tri");
		await _studio.ShownAsync("scriptComplete");
		_studio.Picture("47-window-help");
		_studio.Press(PhysicalKey.Escape);
		_studio.Type("gger((");
		await _studio.WaitAsync(() => _studio.Rects.ContainsKey("scriptProblems:error"), "the mistake in the script");
		_studio.Picture("48-window-problem");
		Assert.Contains("npcDialog", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Z, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		Assert.NotEqual("function onPlayerEnters() {\n  temp.speed = 5;\n}\n", animation.Script);
	}

	[AvaloniaFact]
	public async Task Scripts_show_what_was_changed_and_are_laid_out_as_set()
	{
		await ConnectAsync();
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Shop");
		_studio.Open("explorer:-Shop");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Script is not null, "the script");
		var editor = _studio.Editor.Docs[^1].Script!.Editor;
		_studio.Draw();
		Assert.Null(editor.ChangedLines);
		editor.Editor.SetCaret(editor.Text.IndexOf("  this.price", StringComparison.Ordinal), false);
		editor.Editor.Replace(editor.Editor.Caret, editor.Editor.Caret + 2, "      ", false);
		await _studio.WaitAsync(() => editor.ChangedLines is { Count: 1 }, "the changed line");
		Assert.Contains(1, editor.ChangedLines!);
		editor.Editor.SetCaret(editor.Text.IndexOf('{'), false);
		_studio.Draw();
		Assert.Equal(editor.Text.IndexOf('{'), editor.Pair!.Value.Open);
		_studio.Picture("43-script-marks");
		_studio.Click("scriptBeautify");
		Assert.DoesNotContain("      this.price", editor.Text, StringComparison.Ordinal);
		editor.Editor.Undo();
		Assert.Contains("      this.price", editor.Text, StringComparison.Ordinal);
	}
}

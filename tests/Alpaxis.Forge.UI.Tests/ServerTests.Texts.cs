using Alpaxis.Forge.Remote;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task OpenTextAsync(string name)
	{
		if (!_studio.Rects.ContainsKey("explorer:" + name))
			_studio.Click("explorer:Configuration");
		_studio.Open("explorer:" + name);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == name && _studio.Rects.ContainsKey("script.editor"), name);
	}

	private string Shown => _studio.Editor.Docs[_studio.Editor.Active].Script!.Editor.Text;

	private void TypeAtTop(string text)
	{
		_studio.Click("script.editor");
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Type(text);
	}

	[AvaloniaFact]
	public async Task Server_options_are_edited_in_a_tab()
	{
		_game.ServerOptions = "# who may join\nmaxplayers=64\nstaff=Staff,Second\nstartlevel=start.nw";
		await ConnectAsync();
		await OpenTextAsync("Server Options");
		Assert.Equal(_game.ServerOptions, Shown);
		_studio.Picture("230-server-options");
		TypeAtTop("name=Test\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _game.ServerOptions.StartsWith("name=Test\n# who may join\nmaxplayers=64\n", StringComparison.Ordinal), "the saved options");
		await _studio.WaitAsync(() => !_studio.Editor.Docs[_studio.Editor.Active].Script!.Dirty, "the end of the saving");
		_game.ServerOptions = "maxplayers=1";
		TypeAtTop("more=1\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		Assert.Equal("maxplayers=1", _game.ServerOptions);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _game.ServerOptions.StartsWith("more=1\nname=Test\n", StringComparison.Ordinal), "the replaced options");
	}

	[AvaloniaFact]
	public async Task Saving_server_flags_leaves_what_scripts_changed_meanwhile()
	{
		_game.ServerFlags = "server.round=1\nserver.winner=none\nserver.open";
		await ConnectAsync();
		await OpenTextAsync("Server Flags");
		_game.ServerFlags = "server.round=2\nserver.winner=none\nserver.open\nserver.started=true";
		TypeAtTop("server.event=fishing\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _game.ServerFlags == "server.round=2\nserver.winner=none\nserver.open\nserver.started=true\nserver.event=fishing", "the merged flags");
		await _studio.WaitAsync(() => !_studio.Editor.Docs[_studio.Editor.Active].Script!.Dirty, "the end of the saving");
		TypeAtTop("server.weather=rain\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _game.ServerFlags == "server.round=2\nserver.winner=none\nserver.open\nserver.started=true\nserver.event=fishing\nserver.weather=rain", "the second save");
		Assert.False(_studio.Rects.ContainsKey("confirm.box"));
		_game.ServerFlags = "server.round=3\nserver.winner=Bob\nserver.event=fishing\nserver.weather=snow";
		_studio.Press(PhysicalKey.Home, RawInputModifiers.Control);
		_studio.Press(PhysicalKey.End, RawInputModifiers.Shift);
		_studio.Type("server.weather=sun");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _game.ServerFlags == "server.round=3\nserver.winner=Bob\nserver.event=fishing\nserver.weather=sun", "the replaced flag");
	}

	[AvaloniaFact]
	public async Task Folder_config_and_the_texts_of_npcs_open_too()
	{
		_game.FolderConfig = "level levels/*.nw\nfile images/*.png";
		_nc.Npcs[10023] = ("Guard", "OBJECT", "start.nw");
		_nc.NpcFlags[10023] = "mood=calm\nposts=3";
		await ConnectAsync();
		await OpenTextAsync("Folder Config");
		_studio.Picture("231-folder-config");
		Assert.Equal(_game.FolderConfig, Shown);
		_studio.Click("explorer:NPCs");
		await _studio.ShownAsync("explorer:Guard");
		_studio.Click("explorer:Guard", MouseButton.Right);
		_studio.Picture("232-npc-menu");
		_studio.ClickMenu(1, 7);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == "Guard (10023) - Flags", "the flags");
		TypeAtTop("post=gate\n");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => _nc.NpcFlags[10023] == "mood=calm\nposts=3\npost=gate", "the saved flags");
		_studio.Click("explorer:Guard", MouseButton.Right);
		_studio.ClickMenu(2, 7);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == "Guard (10023) - Attributes", "the attributes");
		Assert.StartsWith("Variables dump from npc Guard", Shown, StringComparison.Ordinal);
		_studio.MoveTo("explorer:Guard");
		_studio.Draw();
		Assert.Contains("tooltip", _studio.Rects.Keys);
		_studio.Picture("325-npc-tooltip");
		_studio.Click("explorer:NPCs", MouseButton.Right);
		_studio.Click("menu:NPCs of a Level...");
		_studio.Type("start.nw");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _studio.Editor.Docs[_studio.Editor.Active].Title == "start.nw - NPCs", "the list");
		var before = Shown;
		Assert.Contains("Variables dump from level start.nw", before, StringComparison.Ordinal);
		TypeAtTop("x");
		Assert.Equal(before, Shown);
	}

	[AvaloniaFact]
	public async Task A_toall_reaches_the_server()
	{
		await ConnectAsync();
		_studio.Click("explorer:Players", MouseButton.Right);
		_studio.Picture("233-players-menu");
		_studio.ClickMenu(2, 4);
		_studio.Type("The event starts now");
		_studio.Picture("234-toall");
		_studio.Click("form.send:message:Toall");
		await _studio.WaitAsync(() => _game.ToAlls.Contains("The event starts now"), "the message");
	}

	[AvaloniaTheory]
	[InlineData("a=1\nb=2", "a=5\nb=2", "a=1\nb=3\nc=4", "a=5\nb=3\nc=4")]
	[InlineData("a=1\nb=2", "b=2", "a=1\nb=3", "b=3")]
	[InlineData("a=1", "a=1\nd", "a=1\nc", "a=1\nc\nd")]
	[InlineData("a=1", "a=2", "a=3", null)]
	[InlineData("a=1", "a=2", "a=2\nb=1", "a=2\nb=1")]
	[InlineData("a=1\nb=2", "a=1", "a=1\nb=4", null)]
	public void Changed_flags_are_put_into_what_the_server_holds(string opened, string wanted, string current, string? merged)
	{
		Assert.Equal(merged, ServerTexts.Merge(opened, wanted, current, false));
		Assert.NotNull(ServerTexts.Merge(opened, wanted, current, true));
	}
}

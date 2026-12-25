using System.Text;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Protocol.Wire;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace Alpaxis.Forge.UI.Tests;

public sealed partial class ServerTests
{
	private async Task OpenLevelsAsync()
	{
		_game.FolderRights.Add("rw levels/houses/*");
		_game.Files["levels/inn.nw"] = Level();
		await ConnectAsync();
		_studio.Click("explorer:Server Files");
		await _studio.ShownAsync("explorer:levels");
		_studio.Click("explorer:levels");
		await _studio.ShownAsync("explorer:start.nw");
	}

	private string OwnFile(string name, string text)
	{
		_studio.Files["C:/own/" + name] = Encoding.UTF8.GetBytes(text);
		return "C:/own/" + name;
	}

	private void Drop(string over, params string[] files)
	{
		_studio.Draw();
		var place = _studio.Rects[over];
		var at = new PointI(place.Min.X + 60, place.Min.Y + place.Dy / 2);
		_studio.Editor.HoverFiles(at);
		_studio.Picture("50-drop-over");
		_studio.Editor.DropFiles(files, at);
		_studio.Draw();
	}

	private void Pick(string node, string entry)
	{
		_studio.Click("explorer:" + node, MouseButton.Right);
		_studio.Click("menu:" + entry);
	}

	private void Answer(string text)
	{
		_studio.Press(PhysicalKey.A, RawInputModifiers.Control);
		_studio.Type(text);
		_studio.Press(PhysicalKey.Enter);
	}

	[AvaloniaFact]
	public async Task Dropped_files_are_uploaded_into_the_folder_below_them()
	{
		await OpenLevelsAsync();
		Drop("explorer:levels", OwnFile("Plan of the town.md", "a plan"), OwnFile("tree.txt", "a tree"));
		await _studio.WaitAsync(() => _studio.Editor.Status == "Uploaded 2 of 2 files", "the upload");
		Assert.Equal("a plan", Encoding.UTF8.GetString(_game.Files["levels/Plan of the town.md"]));
		await _studio.ShownAsync("explorer:tree.txt");
		Drop("explorer:start.nw", OwnFile("tree.txt", "a bigger tree"), OwnFile("bush.txt", "a bush"));
		await _studio.ShownAsync("confirm.box");
		_studio.Picture("51-drop-replace");
		Assert.False(_game.Files.ContainsKey("levels/bush.txt"));
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/bush.txt"), "the other file");
		Assert.Equal("a bigger tree", Encoding.UTF8.GetString(_game.Files["levels/tree.txt"]));
		await _studio.ShownAsync("explorer:bush.txt");
		_studio.Files["C:/other/bush.txt"] = "another bush"u8.ToArray();
		Drop("explorer:levels", OwnFile("bush.txt", "a new bush"), "C:/other/bush.txt");
		await _studio.WaitAsync(() => _studio.Editor.Status == "2 of the files are named bush.txt; one folder cannot hold them.", "the refusal");
		Assert.Equal("a bush", Encoding.UTF8.GetString(_game.Files["levels/bush.txt"]));
		Drop("explorer:Weapons", OwnFile("lost.txt", "x"));
		Assert.Equal("Drop the files on a folder.", _studio.Editor.Status);
	}

	[AvaloniaFact]
	public async Task A_file_dropped_beside_the_explorer_opens_as_what_it_is()
	{
		await ConnectAsync();
		Drop("output.lines", OwnFile("Notes.md", "# Notes"));
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "Notes.md", "the text");
		Assert.Equal("# Notes", _studio.Editor.Docs[^1].Script!.Editor.Text);
	}

	[AvaloniaFact]
	public async Task An_open_text_notices_that_an_upload_replaced_its_file()
	{
		await OpenLevelsAsync();
		_studio.Open("explorer:notes.txt");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "notes.txt", "the text");
		Drop("explorer:levels", OwnFile("notes.txt", "uploaded"));
		await _studio.ShownAsync("confirm.box");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _studio.Editor.Status == "Uploaded notes.txt", "the upload");
		_studio.Click("script.editor");
		_studio.Type("mine ");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.ShownAsync("confirm.box");
		Assert.Equal("uploaded", Encoding.UTF8.GetString(_game.Files["levels/notes.txt"]));
	}

	[AvaloniaFact]
	public async Task Files_of_the_server_are_renamed_moved_and_deleted()
	{
		await OpenLevelsAsync();
		_studio.Open("explorer:notes.txt");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "notes.txt", "the text");
		_studio.Click("explorer:notes.txt", MouseButton.Right);
		_studio.Picture("52-file-menu");
		_studio.Click("menu:Rename...");
		_studio.Picture("53-rename");
		Assert.True(_studio.Editor.ShowPrompt);
		Answer("start.nw");
		await _studio.WaitAsync(() => _studio.Editor.Status == "levels/start.nw exists already.", "the refusal");
		Pick("notes.txt", "Rename...");
		Answer("plans.txt");
		await _studio.ShownAsync("explorer:plans.txt");
		Assert.Equal("plans.txt", _studio.Editor.Docs[^1].Title);
		_studio.Click("script.editor");
		_studio.Type("more ");
		_studio.Press(PhysicalKey.S, RawInputModifiers.Control);
		await _studio.WaitAsync(() => Encoding.ASCII.GetString(_game.Files["levels/plans.txt"]).Contains("more ", StringComparison.Ordinal), "the saved text");
		Assert.False(_game.Files.ContainsKey("levels/notes.txt"));
		Pick("plans.txt", "Move...");
		Answer("levels/houses");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/houses/plans.txt"), "the moved file");
		await _studio.WaitAsync(() => _studio.Editor.Status == "Moved plans.txt", "the end of the move");
		await _studio.WaitAsync(() => _studio.Rects.TryGetValue("explorer:plans.txt", out var moved) && moved.Min.Y < _studio.Rects["explorer:inn.nw"].Min.Y, "the list with the moved file");
		Pick("inn.nw", "Delete...");
		Assert.True(_studio.Editor.ShowConfirm);
		Assert.True(_game.Files.ContainsKey("levels/inn.nw"));
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_game.Files.ContainsKey("levels/inn.nw"), "the deleted file");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("explorer:inn.nw"), "the shorter list");
	}

	[AvaloniaFact]
	public async Task Several_files_are_marked_and_dragged_to_another_folder()
	{
		await OpenLevelsAsync();
		await _studio.ShownAsync("explorer:houses");
		_studio.Click("explorer:inn.nw");
		_studio.ClickWith("explorer:start.nw", RawInputModifiers.Shift);
		_studio.Click("explorer:notes.txt", MouseButton.Right);
		_studio.Picture("54-files-menu");
		Assert.Contains("menu:Delete 3 Files...", _studio.Rects.Keys);
		_studio.Press(PhysicalKey.Escape);
		Assert.Equal("", _studio.Editor.Menu);
		_studio.ClickWith("explorer:notes.txt", RawInputModifiers.Control);
		_studio.Carry("explorer:inn.nw", "explorer:houses");
		_studio.Picture("55-drag");
		_studio.LetGo("explorer:houses");
		Assert.True(_studio.Editor.ShowConfirm);
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/houses/start.nw") && _game.Files.ContainsKey("levels/houses/inn.nw"), "the moved levels");
		Assert.True(_game.Files.ContainsKey("levels/notes.txt"));
	}

	[AvaloniaFact]
	public async Task Files_are_downloaded_uploaded_and_made_from_the_menu()
	{
		await OpenLevelsAsync();
		_studio.Host.SaveAs = "mine.txt";
		Pick("notes.txt", "Download...");
		await _studio.WaitAsync(() => _studio.Editor.Status == "Saved mine.txt", "the download");
		Assert.Equal(_game.Files["levels/notes.txt"], _studio.Host.Saved);
		_studio.Host.Picked.Add(new App.PickedFile("house.txt", "", "a house"u8.ToArray()));
		_studio.Click("explorer:levels", MouseButton.Right);
		_studio.Picture("56-folder-menu");
		_studio.Click("menu:Upload Files...");
		await _studio.WaitAsync(() => _game.Files.ContainsKey("levels/house.txt"), "the upload");
		Pick("levels", "New File...");
		Answer("inn.nw");
		await _studio.WaitAsync(() => _studio.Editor.Status == "inn.nw exists already.", "the refusal");
		Pick("levels", "New File...");
		Answer("cave.apx");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "cave.apx", "the new level");
		Assert.StartsWith("APXLEVEL 1\n", Encoding.UTF8.GetString(_game.Files["levels/cave.apx"]), StringComparison.Ordinal);
	}

	[AvaloniaFact]
	public async Task Scripts_are_made_and_deleted_and_players_get_messages()
	{
		await ConnectAsync();
		await _studio.WaitAsync(() => _studio.Editor.Output.Any(line => line.Text.StartsWith("Connected to the NPC server", StringComparison.Ordinal)), "the NPC server");
		Pick("Weapons", "New Weapon...");
		_studio.Press(PhysicalKey.End);
		_studio.Type("Bow");
		_studio.Press(PhysicalKey.Enter);
		await _studio.WaitAsync(() => _nc.Weapons.ContainsKey("-Bow"), "the new weapon");
		await _studio.WaitAsync(() => _studio.Editor.Docs[^1].Title == "-Bow", "its tab");
		_studio.Click("explorer:Weapons");
		await _studio.ShownAsync("explorer:-Bow");
		_studio.Click("explorer:-Bow", MouseButton.Right);
		_studio.Picture("57-script-menu");
		_studio.Click("menu:Delete...");
		_studio.Click("confirm.yes");
		await _studio.WaitAsync(() => !_nc.Weapons.ContainsKey("-Bow"), "the deleted weapon");
		await _studio.WaitAsync(() => !_studio.Rects.ContainsKey("explorer:-Bow"), "the shorter list");
		_studio.Click("explorer:Players");
		await _studio.ShownAsync("explorer:Ann");
		_studio.Click("explorer:Ann", MouseButton.Right);
		_studio.Picture("58-player-menu");
		_studio.Click("menu:Admin Message...");
		await _studio.ShownAsync("form:message:Admin Message to Ann.text");
		_studio.Type("Please stop");
		_studio.Click("form.send:message:Admin Message to Ann");
		await _game.Connections[^1].WaitForPacketAsync(ClientPacketId.PrivateAdminMessage);
	}
}
